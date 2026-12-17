namespace CallCenter.Core.Features.Prompts.Infrastructure;

public sealed class PromptOptions
{
    public const string SectionName = "Prompt";

    /// <summary>Shared token expected from the PBX in X-Api-Token / Bearer.</summary>
    public string ApiToken { get; set; } = string.Empty;

    public int DefaultTimeoutMs { get; set; } = 30_000;
    public int MaxTimeoutMs { get; set; } = 120_000;
    public int MaxOptions { get; set; } = 50;

    /// <summary>
    /// How long the operator has to pick a case when several cases match the
    /// caller. The call is already ringing; timeout only closes the selector.
    /// </summary>
    public int CaseSelectionTimeoutMs { get; set; } = 60_000;

    /// <summary>
    /// Queue DN the PBX script falls back to when the endpoint does not return
    /// a routable extension. It is only used for the "call waiting" notice, so
    /// it must match <c>FallbackQueueDN</c> in the PBX script.
    /// </summary>
    public string FallbackQueueDn { get; set; } = "805";

    /// <summary>
    /// Run the prompt expiry sweep inside this web host. Set false when an
    /// external scheduler calls POST /api/prompts/expire instead.
    /// </summary>
    public bool RunExpirySweepInHost { get; set; } = true;
}
