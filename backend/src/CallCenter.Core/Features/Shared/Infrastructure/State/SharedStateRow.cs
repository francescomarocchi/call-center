namespace CallCenter.Core.Features.Shared.Infrastructure.State;

public sealed class SharedStateRow
{
    public string Key { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public DateTime? ExpiresAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}
