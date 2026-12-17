namespace CallCenter.PbxEdge;

/// <summary>Command port for starting and updating live inbound call tracking.</summary>
public interface IInboundCallTracker
{
    void Start(
        Guid interactionId,
        long recordId,
        int operatorId,
        string extension,
        string phone,
        int? caseId);

    void SetCase(long recordId, int caseId);
}
