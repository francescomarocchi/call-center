namespace CallCenter.Api.Features.Prompts.Infrastructure;

public sealed class PromptOptions
{
    public const string SectionName = "Prompt";

    /// <summary>Shared token expected from the PBX in X-Api-Token / Bearer.</summary>
    public string ApiToken { get; set; } = string.Empty;

    public int DefaultTimeoutMs { get; set; } = 30_000;
    public int MaxTimeoutMs { get; set; } = 120_000;
    public int MaxOptions { get; set; } = 50;
}
