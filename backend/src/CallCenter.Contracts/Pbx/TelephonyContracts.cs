namespace CallCenter.Contracts.Pbx;

/// <summary>
/// 3CX connection and routing settings shared by the on-prem PBX edge and the
/// core routing configuration. Kept transport-neutral in contracts so both
/// sides bind the same options without referencing each other's projects.
/// </summary>
public sealed class TelephonyOptions
{
    public const string SectionName = "Telephony";

    public bool Enabled { get; set; }
    public string Host { get; set; } = string.Empty;
    public string ClientId { get; set; } = string.Empty;
    public string ClientSecret { get; set; } = string.Empty;
    public string Scope { get; set; } = "xapi";

    /// <summary>Extension the service uses for outbound calls (not used yet).</summary>
    public string Extension { get; set; } = string.Empty;

    /// <summary>DN that receives incoming calls; defaults to the OAuth client id.</summary>
    public string AppDn { get; set; } = string.Empty;

    /// <summary>Only calls to this DID are routed. Empty = every incoming call.</summary>
    public string IncomingDid { get; set; } = string.Empty;

    /// <summary>Optional extension used when no operator can be resolved.</summary>
    public string FallbackExtension { get; set; } = string.Empty;

    /// <summary>
    /// Optional case-insensitive substring matched against a registered device's
    /// id or user agent to prioritize it (for example "Mobile"). Empty keeps the
    /// default desktop-first order followed by the remaining devices.
    /// </summary>
    public string OutboundDevice { get; set; } = string.Empty;

    /// <summary>
    /// Per-device grace before falling back to the next registered device when
    /// makecall was accepted but no call leg appears in ActiveCalls. Clamped to
    /// 0.5–15 seconds; defaults to 3 seconds.
    /// </summary>
    public int OutboundDeviceFallbackMs { get; set; } = 3_000;

    public TimeSpan OutboundDeviceFallbackGrace =>
        TimeSpan.FromMilliseconds(Math.Clamp(OutboundDeviceFallbackMs, 500, 15_000));

    public int RequestTimeoutMs { get; set; } = 15_000;
    public int TokenTimeoutMs { get; set; } = 10_000;
    public int ConnectTimeoutMs { get; set; } = 15_000;
    public int CloseTimeoutMs { get; set; } = 2_000;

    /// <summary>Reconnect backoff starts at 2^0 seconds and is capped here.</summary>
    public int ReconnectMaxDelaySeconds { get; set; } = 30;
    public int ReconnectMaxExponent { get; set; } = 5;

    /// <summary>
    /// When false, the Call Control listener does not auto-route incoming
    /// calls; the PBX queue/script owns routing and uses POST /api/prompts.
    /// </summary>
    public bool AutoRouteIncoming { get; set; } = true;

    public string ResolvedAppDn => string.IsNullOrWhiteSpace(AppDn) ? ClientId.Trim() : AppDn.Trim();

    public string NormalizedHost =>
        Host.Trim()
            .Replace("https://", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("http://", string.Empty, StringComparison.OrdinalIgnoreCase)
            .TrimEnd('/');

    public string NormalizedDid => new(IncomingDid.Where(char.IsDigit).ToArray());

    public bool IsConfigured =>
        Enabled
        && !string.IsNullOrWhiteSpace(NormalizedHost)
        && !string.IsNullOrWhiteSpace(ClientId)
        && !string.IsNullOrWhiteSpace(ClientSecret);
}

public sealed record TelephonyStatusSnapshot(
    bool Enabled,
    bool Connected,
    string AppDn,
    string Extension,
    string? LastError,
    DateTime UpdatedAtUtc);

public sealed class ThreeCxException(string message, int? statusCode = null, object? payload = null)
    : Exception(message)
{
    public int? StatusCode { get; } = statusCode;
    public object? Payload { get; } = payload;
}
