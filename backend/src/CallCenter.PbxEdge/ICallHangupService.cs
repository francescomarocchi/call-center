namespace CallCenter.PbxEdge;

/// <summary>Command port for hanging up/dropping an active call.</summary>
public interface ICallHangupService
{
    Task<HangupResult> HangupAsync(
        int operatorId,
        string kind,
        string id,
        string? mode,
        CancellationToken ct);
}
