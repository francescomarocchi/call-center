namespace CallCenter.PbxEdge;

/// <summary>Read-only telephony status snapshot; can later be backed by edge-published state.</summary>
public interface ITelephonyStatusSource
{
    TelephonyStatusSnapshot Status { get; }
}
