using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using BetterRDP.Core.Connector;

namespace BetterRDP.WindowsHost.Connector;

public sealed record BetterRdpPairRequest(
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("device_id")] string DeviceId,
    [property: JsonPropertyName("device_name")] string DeviceName,
    [property: JsonPropertyName("hostname")] string Hostname,
    [property: JsonPropertyName("platform")] string Platform,
    [property: JsonPropertyName("version")] string Version,
    [property: JsonPropertyName("identity_key")] string IdentityKey);

public sealed record BetterRdpPairResponse(
    [property: JsonPropertyName("success")] bool Success,
    [property: JsonPropertyName("device_id")] string? DeviceId,
    [property: JsonPropertyName("fingerprint")] string? Fingerprint,
    [property: JsonPropertyName("error")] string? Error);

public sealed class BetterDeskPairingClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly HttpClient _http;

    public BetterDeskPairingClient()
    {
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
    }

    public async Task<BetterRdpPairResponse> PairAsync(
        string serverUrl,
        string code,
        string deviceId,
        string deviceName,
        HostIdentity identity,
        CancellationToken cancellationToken)
    {
        var uri = new Uri(ConnectorEndpoints.ResolveHttp(serverUrl, "/api/betterrdp/pair"));
        var request = new BetterRdpPairRequest(
            code.Trim(),
            deviceId,
            deviceName,
            Environment.MachineName,
            "windows",
            typeof(BetterDeskPairingClient).Assembly.GetName().Version?.ToString() ?? "0.0.0",
            Convert.ToBase64String(identity.ExportPublicKeyDer()));

        using var response = await _http.PostAsJsonAsync(uri, request, JsonOptions, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        BetterRdpPairResponse? parsed = null;
        try
        {
            parsed = JsonSerializer.Deserialize<BetterRdpPairResponse>(body, JsonOptions);
        }
        catch (JsonException)
        {
        }
        if (!response.IsSuccessStatusCode)
        {
            return parsed ?? new BetterRdpPairResponse(false, null, null,
                $"HTTP {(int)response.StatusCode}: {body}");
        }
        return parsed ?? new BetterRdpPairResponse(false, null, null, "Empty pairing response");
    }
}

public static class ConnectorEndpoints
{
    public static string ResolveHttp(string serverUrl, string path)
    {
        var root = NormalizeServerRoot(serverUrl);
        return root.TrimEnd('/') + path;
    }

    public static Uri ResolveWebSocket(string serverUrl, string path)
    {
        var root = NormalizeServerRoot(serverUrl);
        var uri = new Uri(root);
        var builder = new UriBuilder(uri)
        {
            Scheme = uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase) ? "wss" : "ws",
            Path = path,
            Query = string.Empty
        };
        return builder.Uri;
    }

    private static string NormalizeServerRoot(string serverUrl)
    {
        var trimmed = (serverUrl ?? string.Empty).Trim().TrimEnd('/');
        if (trimmed.EndsWith("/api", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[..^4].TrimEnd('/');
        }
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException("BetterDesk server URL must be an absolute http(s) URL.");
        }
        return trimmed;
    }
}
