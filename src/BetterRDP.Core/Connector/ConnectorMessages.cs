using System.Text.Json.Serialization;

namespace BetterRDP.Core.Connector;

public sealed record ConnectorLoginRequest(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("username")] string Username,
    [property: JsonPropertyName("password")] string Password,
    [property: JsonPropertyName("width")] int Width,
    [property: JsonPropertyName("height")] int Height)
{
    public static ConnectorLoginRequest Create(string username, string password, int width, int height) =>
        new("login", username, password, width, height);
}

public sealed record ConnectorStatusMessage(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("state")] string State,
    [property: JsonPropertyName("code")] string? Code = null,
    [property: JsonPropertyName("message")] string? Message = null,
    [property: JsonPropertyName("width")] int? Width = null,
    [property: JsonPropertyName("height")] int? Height = null)
{
    public static ConnectorStatusMessage Starting() => new("status", "starting");

    public static ConnectorStatusMessage Ready(int width, int height) => new("status", "ready", Width: width, Height: height);

    public static ConnectorStatusMessage Error(string code, string? message = null) =>
        new("status", "error", code, message);
}

public static class ConnectorErrorCodes
{
    public const string InvalidCredentials = "invalid_credentials";
    public const string AccountUnavailable = "account_unavailable";
    public const string EngineNotReady = "engine_not_ready";
    public const string SessionLimit = "session_limit";
    public const string RdpUnavailable = "rdp_unavailable";
    public const string RateLimited = "rate_limited";
    public const string SessionFailed = "session_failed";

    public static string GenericMessage(string? code) => code switch
    {
        InvalidCredentials => "The Windows user name or password is incorrect.",
        AccountUnavailable => "This Windows account is unavailable for remote sign-in.",
        EngineNotReady => "The BetterRDP session engine is not ready on this host.",
        SessionLimit => "The host has reached its remote session limit.",
        RdpUnavailable => "Remote Desktop is not available on this host.",
        RateLimited => "Too many failed sign-in attempts. Try again later.",
        _ => "Could not open the Remote Desktop session."
    };
}
