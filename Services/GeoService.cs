using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;

namespace NetSpez.Services;

// Country, city, and network owner for one address.
public sealed record GeoInfo(string Country, string City, string Organization);

// Looks up public addresses at ipwho.is.
// One in-flight request is shared by every caller of the same address.
// A caller that cancels only stops waiting; it does not cancel or poison that shared request.
public static class GeoService
{
    private static readonly TimeSpan CacheTtl = TimeSpan.FromHours(1);
    private const int MaxResponseBytes = 65_536;
    private const int MaxTextLength = 128;

    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(10)
    })
    {
        Timeout = TimeSpan.FromSeconds(6)
    };

    private static readonly ConcurrentDictionary<string, CacheEntry> Cache = new();
    private static readonly GeoInfo Unknown = new("Unknown", string.Empty, "Unknown");
    private static readonly GeoInfo Local = new("Local network", string.Empty, "Private address");

    private readonly record struct CacheEntry(Task<GeoInfo> Task, long ExpiresAt);

    // Invalid and non-public addresses are answered locally.
    // Cancellation applies to this wait only.
    public static async Task<GeoInfo> LookupAsync(string ip, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        if (!TryGetPublicKey(ip, out var key, out var immediate))
            return immediate;

        var lookup = GetSharedLookup(key);

        try
        {
            var result = await lookup.WaitAsync(ct).ConfigureAwait(false);

            // A cancelled or failed shared task must not stay in the cache.
            if (result == Unknown || lookup.IsCanceled || lookup.IsFaulted)
                Drop(key, lookup);

            return result;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // This caller stopped waiting. Other callers still share the request.
            throw;
        }
        catch
        {
            Drop(key, lookup);
            return Unknown;
        }
    }

    // FetchAsync owns its lifetime. It deliberately does not take the caller's token:
    // one cancelled window must not mark the shared task as cancelled for everyone else.
    private static async Task<GeoInfo> FetchAsync(string ip)
    {
        try
        {
            if (NetworkHelper.IsPrivate(ip))
                return Local;

            using var response = await Http.GetAsync(
                $"https://ipwho.is/{Uri.EscapeDataString(ip)}",
                HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
                return Unknown;

            if (response.Content.Headers.ContentLength is long length && length > MaxResponseBytes)
                return Unknown;

            var body = await ReadLimitedAsync(response).ConfigureAwait(false);
            if (body == null)
                return Unknown;

            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return Unknown;

            if (!root.TryGetProperty("success", out var success) || success.ValueKind != JsonValueKind.True)
                return Unknown;

            var country = Clamp(ReadString(root, "country"));
            if (string.IsNullOrEmpty(country))
                return Unknown;

            var organization = string.Empty;
            if (root.TryGetProperty("connection", out var connection) &&
                connection.ValueKind == JsonValueKind.Object)
            {
                organization = Clamp(ReadString(connection, "org"));
                if (string.IsNullOrEmpty(organization))
                    organization = Clamp(ReadString(connection, "isp"));
            }

            return new GeoInfo(
                country,
                Clamp(ReadString(root, "city")),
                string.IsNullOrEmpty(organization) ? "Unknown" : organization);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or OperationCanceledException or InvalidOperationException)
        {
            // Timeout, DNS failure, or a body that is not JSON.
            return Unknown;
        }
    }

    private static async Task<byte[]?> ReadLimitedAsync(HttpResponseMessage response)
    {
        await using var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];

        while (true)
        {
            var read = await stream.ReadAsync(chunk).ConfigureAwait(false);
            if (read == 0)
                return buffer.ToArray();

            if (buffer.Length + read > MaxResponseBytes)
                return null;

            buffer.Write(chunk, 0, read);
        }
    }

    private static bool TryGetPublicKey(string ip, out string key, out GeoInfo immediate)
    {
        key = string.Empty;
        immediate = Unknown;

        if (string.IsNullOrWhiteSpace(ip) || !IPAddress.TryParse(ip.Trim(), out var address))
            return false;

        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();

        key = address.ToString();
        if (!NetworkHelper.IsPrivate(key))
            return true;

        immediate = Local;
        return false;
    }

    private static Task<GeoInfo> GetSharedLookup(string key)
    {
        while (true)
        {
            if (Cache.TryGetValue(key, out var existing))
            {
                var inFlight = !existing.Task.IsCompleted;
                var fresh = existing.Task.IsCompletedSuccessfully
                    && existing.Task.Result != Unknown
                    && Environment.TickCount64 < existing.ExpiresAt;

                if (inFlight || fresh)
                    return existing.Task;

                Drop(key, existing.Task);
            }

            var created = FetchAsync(key);
            var entry = new CacheEntry(created, Environment.TickCount64 + (long)CacheTtl.TotalMilliseconds);
            if (Cache.TryAdd(key, entry))
                return created;
        }
    }

    // Removes the entry only when it still points at this exact task.
    private static void Drop(string key, Task<GeoInfo> task)
    {
        if (!Cache.TryGetValue(key, out var entry) || !ReferenceEquals(entry.Task, task))
            return;

        ((ICollection<KeyValuePair<string, CacheEntry>>)Cache)
            .Remove(new KeyValuePair<string, CacheEntry>(key, entry));
    }

    private static string ReadString(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;

    private static string Clamp(string value)
    {
        value = value.Trim();
        return value.Length <= MaxTextLength ? value : value[..MaxTextLength];
    }
}

// ============================================================
// MIT License | NetSpez
// Development: Speeziq & neyvex
// ============================================================
