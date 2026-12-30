using System.Diagnostics;
using System.Text.RegularExpressions;
using NetSpez.Models;

namespace NetSpez.Services;

// Reads the operating system's list of active connections and converts it into
// ConnectionInfo objects. Windows uses "netstat -ano", Linux uses "ss -tunap".
// macOS is not supported yet, so it returns an empty list.
public static class ConnectionService
{
    // Finds "pid=1234" inside the Linux ss output.
    private static readonly Regex PidRegex = new(@"pid=(\d+)", RegexOptions.Compiled);

    // Finds the quoted process name, for example "firefox", inside the Linux ss output.
    private static readonly Regex NameRegex = new("\"([^\"]+)\"", RegexOptions.Compiled);

    // Gets the current connections for the running operating system.
    // The method picks the right command based on the platform, runs it,
    // and parses the text output into a list.
    // Parameters:
    //   ct - cancellation token, used to stop the command if the app is closing.
    // Returns a new list every time, so the caller can safely compare snapshots.
    public static async Task<List<ConnectionInfo>> GetConnectionsAsync(CancellationToken ct)
    {
        var result = new List<ConnectionInfo>();

        if (OperatingSystem.IsWindows())
        {
            var output = await RunAsync("netstat", "-ano", ct);
            ParseWindows(output, result);
        }
        else if (OperatingSystem.IsLinux())
        {
            var output = await RunAsync("ss", "-tunap", ct);
            ParseLinux(output, result);
        }

        return result;
    }

    // Parses the output of "netstat -ano" on Windows.
    // Example lines:
    //   TCP    192.168.1.5:50123   142.250.1.1:443   ESTABLISHED   1234
    //   UDP    0.0.0.0:5353        *:*                             4321
    // TCP lines have a state column, UDP lines do not, so the PID is always the last column.
    // Lines with listening sockets, wildcard remotes (*:*), or port 0 are skipped,
    // because they are not real conversations with another machine.
    // Parameters:
    //   output - the full text printed by netstat.
    //   result - the list that receives the parsed connections.
    private static void ParseWindows(string output, List<ConnectionInfo> result)
    {
        // Cache of PID -> process name, so each process is looked up only once per refresh.
        var names = new Dictionary<int, string>();

        foreach (var raw in output.Split('\n'))
        {
            var parts = raw.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 4)
                continue;

            var protocol = parts[0].ToUpperInvariant();
            if (protocol != "TCP" && protocol != "UDP")
                continue;

            if (!NetworkHelper.TrySplitEndpoint(parts[1], out var localAddress, out var localPort))
                continue;

            if (!NetworkHelper.TrySplitEndpoint(parts[2], out var remoteAddress, out var remotePort))
                continue;

            if (remotePort == 0)
                continue;

            // UDP has no state column in netstat, so we label it STATELESS.
            var state = protocol == "TCP" ? parts[3] : "STATELESS";
            if (state == "LISTENING")
                continue;

            if (!int.TryParse(parts[^1], out var pid))
                continue;

            result.Add(new ConnectionInfo
            {
                Protocol = protocol,
                LocalAddress = localAddress,
                LocalPort = localPort,
                RemoteAddress = remoteAddress,
                RemotePort = remotePort,
                State = state,
                ProcessId = pid,
                ProcessName = ResolveWindowsName(pid, names)
            });
        }
    }

    // Parses the output of "ss -tunap" on Linux.
    // Example line:
    //   tcp  ESTAB  0  0  192.168.1.5:50123  142.250.1.1:443  users:(("firefox",pid=1234,fd=50))
    // Columns: protocol, state, recv-queue, send-queue, local, peer, process info.
    // The process name and PID are pulled out of the last column with regular expressions.
    // Parameters:
    //   output - the full text printed by ss.
    //   result - the list that receives the parsed connections.
    private static void ParseLinux(string output, List<ConnectionInfo> result)
    {
        foreach (var raw in output.Split('\n'))
        {
            var line = raw.Trim();
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 6)
                continue;

            var protocol = parts[0].ToUpperInvariant();
            if (protocol != "TCP" && protocol != "UDP")
                continue;

            var state = parts[1];
            if (state == "LISTEN")
                continue;

            if (!NetworkHelper.TrySplitEndpoint(parts[4], out var localAddress, out var localPort))
                continue;

            if (!NetworkHelper.TrySplitEndpoint(parts[5], out var remoteAddress, out var remotePort))
                continue;

            if (remotePort == 0)
                continue;

            // Process info is optional: without root, ss may not show it.
            var pidMatch = PidRegex.Match(line);
            var nameMatch = NameRegex.Match(line);

            result.Add(new ConnectionInfo
            {
                Protocol = protocol,
                LocalAddress = localAddress,
                LocalPort = localPort,
                RemoteAddress = remoteAddress,
                RemotePort = remotePort,
                State = state,
                ProcessId = pidMatch.Success ? int.Parse(pidMatch.Groups[1].Value) : 0,
                ProcessName = nameMatch.Success ? nameMatch.Groups[1].Value : "Unknown"
            });
        }
    }

    // Converts a Windows PID into a readable process name such as "chrome".
    // Special PIDs are handled first: 0 is the Idle process and 4 is the System process.
    // Results are stored in the cache so repeated connections from the same app
    // do not call Process.GetProcessById again.
    // If Windows denies access (common for protected system processes),
    // the name is shown as "Access denied".
    // Parameters:
    //   pid   - the process ID from netstat.
    //   cache - the per-refresh cache of already resolved names.
    // Returns the process name.
    private static string ResolveWindowsName(int pid, Dictionary<int, string> cache)
    {
        if (pid == 0) return "System Idle";
        if (pid == 4) return "System";

        if (cache.TryGetValue(pid, out var cached))
            return cached;

        string name;
        try
        {
            // "using" disposes the Process handle as soon as we are done with it.
            using var process = Process.GetProcessById(pid);
            name = process.ProcessName;
        }
        catch
        {
            // The process may have closed already, or we have no permission to read it.
            name = "Access denied";
        }

        cache[pid] = name;
        return name;
    }

    // Starts an external command and returns everything it printed to standard output.
    // The output is read completely before the process is awaited, which prevents a
    // deadlock when the command prints more text than the pipe buffer can hold.
    // Parameters:
    //   fileName  - the program to run, for example "netstat".
    //   arguments - the command-line arguments, for example "-ano".
    //   ct        - cancellation token for stopping the wait.
    // Returns the text output of the command.
    // Throws InvalidOperationException if the program cannot be started.
    private static async Task<string> RunAsync(string fileName, string arguments, CancellationToken ct)
    {
        var startInfo = new ProcessStartInfo(fileName, arguments)
        {
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Cannot start {fileName}.");

        var text = await process.StandardOutput.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct);
        return text;
    }
}

// ============================================================
// MIT License | NetSpez
// Development: Speeziq & neyvex
// ============================================================
