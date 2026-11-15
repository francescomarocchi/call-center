namespace CallCenter.Api.Infrastructure.Callflow;

public sealed class CallflowOptions
{
    public const string SectionName = "Callflow";

    /// <summary>
    /// Shared secret sent by the 3CX Call Script in X-Callflow-Key. Empty means
    /// the endpoints are open (acceptable only for local experiments).
    /// </summary>
    public string ApiKey { get; set; } = string.Empty;

    public int TargetTimeoutSec { get; set; } = 15;
    public int DecisionTtlSec { get; set; } = 60;
}
