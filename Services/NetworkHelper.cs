using System.Net;
using System.Net.Sockets;

namespace NetSpez.Services;

// Small helper functions for working with IP addresses and endpoints.
// These are pure functions: same input always gives the same output, and no UI is involved.
public static class NetworkHelper
{
    // Splits a text endpoint into its address and port.
    // Examples:
    //   "192.168.1.5:443"  -> address "192.168.1.5", port 443
    //   "[::1]:443"        -> address "::1",         port 443 (IPv6 brackets are removed)
    // The split uses the LAST colon, because IPv6 addresses contain colons too.
    // Parameters:
    //   endpoint - the raw text from netstat or ss.
    //   address  - receives the IP part (empty on failure).
    //   port     - receives the port number (0 on failure).
    // Returns true when the text was a valid endpoint.
    public static bool TrySplitEndpoint(string endpoint, out string address, out int port)
    {
        address = string.Empty;
        port = 0;

        var index = endpoint.LastIndexOf(':');
        if (index <= 0 || index == endpoint.Length - 1)
            return false;

        address = endpoint[..index].Trim('[', ']');
        return int.TryParse(endpoint[(index + 1)..], out port);
    }

    // Decides whether an IP address is private, local, or unknown (not public Internet).
    // Private ranges covered:
    //   IPv4: 10.x.x.x, 172.16-31.x.x, 192.168.x.x, 169.254.x.x (link-local), 0.x.x.x
    //   IPv6: ::1 (loopback), fe80::/10 (link-local), fc00::/7 (unique local)
    // If the text is not a valid IP address, we treat it as private so that it
    // never gets sent to the external geolocation service by mistake.
    public static bool IsPrivate(string ip)
    {
        if (!IPAddress.TryParse(ip, out var address))
            return true;

        if (IPAddress.IsLoopback(address))
            return true;

        // Some IPv6 sockets represent IPv4 addresses as ::ffff:a.b.c.d.
        // Convert them back to plain IPv4 so the rules below work.
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();

        var bytes = address.GetAddressBytes();

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            return bytes[0] == 10
                || bytes[0] == 0
                || (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31)
                || (bytes[0] == 192 && bytes[1] == 168)
                || (bytes[0] == 169 && bytes[1] == 254);
        }

        // IPv6 checks: link-local (fe80::/10) and unique local (fc00::/7).
        return (bytes[0] == 0xFE && (bytes[1] & 0xC0) == 0x80)
            || (bytes[0] & 0xFE) == 0xFC;
    }
}

// ============================================================
// MIT License | NetSpez
// Development: Speeziq & neyvex
// ============================================================
