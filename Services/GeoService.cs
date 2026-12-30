using System.Collections.Concurrent;
using System.Text.Json;

namespace NetSpez.Services;

// The result of a location lookup: the country, the city, and the owner (ISP/organization).
public sealed record GeoInfo(string Country, string City, string Organization);

// Finds where a remote IP address is located and who owns it.
// It uses the public ipwho.is service. Results are cached in memory, so each
// address is requested at most once per run. This also keeps us under the
// free-tier rate limit of the service.
public static class GeoService
{
    // One shared HttpClient for the whole app. Creating a new one per request
    // can exhaust sockets. The timeout prevents a slow service from hanging the lookup.
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(6) };

    // Thread-safe cache: IP address -> result. Several background lookups can run at the same time.
    private static readonly ConcurrentDictionary<string, Lazy<Task<GeoInfo>>> Cache = new();

    // Returned when a lookup fails, so the caller always gets a valid object.
    private static readonly GeoInfo Unknown = new("Unknown", string.Empty, "Unknown");

    // Looks up the location and owner of an IP address.
    // Private addresses are answered locally without any network request,
    // because they are not public and the external service would have no data.
    // Parameters:
    //   ip - the IP address to look up.
    //   ct - cancellation token, used when the app is closing.
    // Returns a GeoInfo object. Failures return the "Unknown" value instead of throwing.
    public static Task<GeoInfo> LookupAsync(string ip, CancellationToken ct)
    {
        if (NetworkHelper.IsPrivate(ip))
            return Task.FromResult(new GeoInfo("Local network", string.Empty, "Private address"));

        // One request per address: callers that arrive while it is running share it.
        // Failures are cached too, so a rate-limited service is not called again and again.
        return Cache.GetOrAdd(ip, key => new Lazy<Task<GeoInfo>>(() => FetchAsync(key, ct))).Value;
    }

    // Sends the actual request to ipwho.is. Returns "Unknown" when it fails.
    // Parameters:
    //   ip - a public IP address.
    //   ct - cancellation token for app shutdown.
    private static async Task<GeoInfo> FetchAsync(string ip, CancellationToken ct)
    {
        try
        {
            using var response = await Http.GetAsync($"https://ipwho.is/{ip}", ct);
            if (!response.IsSuccessStatusCode)
                return Unknown;

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            var root = doc.RootElement;

            // ipwho.is reports failures with "success": false.
            if (!root.TryGetProperty("success", out var ok) || ok.ValueKind != JsonValueKind.True)
                return Unknown;

            var owner = string.Empty;
            if (root.TryGetProperty("connection", out var connection) && connection.ValueKind == JsonValueKind.Object)
            {
                owner = ReadString(connection, "org");
                if (string.IsNullOrEmpty(owner))
                    owner = ReadString(connection, "isp");
            }

            var country = ReadString(root, "country");
            if (string.IsNullOrEmpty(country))
                return Unknown;

            return new GeoInfo(
                country,
                ReadString(root, "city"),
                string.IsNullOrEmpty(owner) ? "Unknown" : owner);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Network errors, bad JSON, or a timeout all end here.
            return Unknown;
        }
    }

    // Reads a string property from the JSON response.
    // Returns an empty string when the property is missing, null, or not a string.
    // Parameters:
    //   root - the top-level JSON object.
    //   name - the property name to read, for example "city".
    private static string ReadString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;
}

// ============================================================
// MIT License | NetSpez
// Development: Speeziq & neyvex
// ============================================================
