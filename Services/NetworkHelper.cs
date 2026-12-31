using System.Net;
using System.Net.Sockets;

namespace NetSpez.Services;

// Pure helpers for endpoints and address scope. No UI and no network calls.
public static class NetworkHelper
{
    // Splits an endpoint and checks that the address and port are real.
    // Examples:
    //   "192.168.1.5:443"   -> "192.168.1.5", 443
    //   "[fe80::1%12]:5353" -> "fe80::1", 5353 (zone id removed, brackets removed)
    // A hostname, "*", or a port outside 0..65535 returns false.
    public static bool TryParseEndpoint(string endpoint, out string address, out int port)
    {
        address = string.Empty;
        port = 0;

        if (string.IsNullOrWhiteSpace(endpoint) || !TrySplitEndpoint(endpoint.Trim(), out var raw, out port))
            return false;

        if (port is < 0 or > 65535)
            return false;

        var zone = raw.IndexOf('%');
        if (zone >= 0)
            raw = raw[..zone];

        if (!IPAddress.TryParse(raw, out var ip))
            return false;

        if (ip.IsIPv4MappedToIPv6)
            ip = ip.MapToIPv4();

        address = ip.ToString();
        return true;
    }

    // Splits on the last colon so IPv6 addresses survive. Does not validate the address.
    public static bool TrySplitEndpoint(string endpoint, out string address, out int port)
    {
        address = string.Empty;
        port = 0;

        var index = endpoint.LastIndexOf(':');
        if (index <= 0 || index == endpoint.Length - 1)
            return false;

        address = endpoint[..index].Trim().Trim('[', ']');
        return int.TryParse(endpoint[(index + 1)..], out port);
    }

    // True when the text must not be sent to a public GeoIP service.
    // Invalid text is treated as non-public so it never leaves the machine.
    public static bool IsPrivate(string ip)
    {
        if (string.IsNullOrWhiteSpace(ip) || !IPAddress.TryParse(ip.Trim(), out var address))
            return true;

        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();

        if (IPAddress.IsLoopback(address))
            return true;

        var bytes = address.GetAddressBytes();
        return address.AddressFamily switch
        {
            AddressFamily.InterNetwork => !IsPublicIpv4(bytes),
            AddressFamily.InterNetworkV6 => !IsPublicIpv6(bytes),
            _ => true
        };
    }

    // Global IPv4 unicast only. Everything else (private, link-local, multicast,
    // broadcast, documentation, benchmarking, and the reserved block) is excluded.
    private static bool IsPublicIpv4(byte[] b)
    {
        if (b[0] == 0 || b[0] == 10 || b[0] == 127)
            return false;
        if (b[0] == 100 && b[1] is >= 64 and <= 127)
            return false; // 100.64.0.0/10 CGNAT
        if (b[0] == 169 && b[1] == 254)
            return false; // link-local
        if (b[0] == 172 && b[1] is >= 16 and <= 31)
            return false;
        if (b[0] == 192 && b[1] == 0 && b[2] == 0)
            return false; // 192.0.0.0/24
        if (b[0] == 192 && b[1] == 0 && b[2] == 2)
            return false; // TEST-NET-1
        if (b[0] == 192 && b[1] == 88 && b[2] == 99)
            return false; // 6to4 anycast relay
        if (b[0] == 192 && b[1] == 168)
            return false;
        if (b[0] == 198 && b[1] is 18 or 19)
            return false; // benchmarking
        if (b[0] == 198 && b[1] == 51 && b[2] == 100)
            return false; // TEST-NET-2
        if (b[0] == 203 && b[1] == 0 && b[2] == 113)
            return false; // TEST-NET-3
        if (b[0] >= 224)
            return false; // multicast, reserved, broadcast

        return true;
    }

    // Public IPv6 is the global unicast block 2000::/3, minus documentation and special ranges.
    // Unspecified (::), loopback, link-local, unique-local, site-local, and multicast fall outside it.
    private static bool IsPublicIpv6(byte[] b)
    {
        if ((b[0] & 0xE0) != 0x20)
            return false;

        if (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x0D && b[3] == 0xB8)
            return false; // 2001:db8::/32 documentation

        if (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x00 && b[3] == 0x02 && b[4] == 0 && b[5] == 0)
            return false; // 2001:2::/48 benchmarking

        // ORCHIDv1 2001:10::/28 and ORCHIDv2 2001:20::/28.
        if (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x00 && b[3] is >= 0x10 and <= 0x2F)
            return false;

        return true;
    }
}

// ============================================================
// MIT License | NetSpez
// Development: Speeziq & neyvex
// ============================================================
