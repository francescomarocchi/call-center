namespace CallCenter.Contracts;

/// <summary>
/// Wire-contract versions for the split between the serverless core, the
/// on-prem PBX edge and the managed realtime notification service.
/// </summary>
public static class ContractVersions
{
    public const int RealtimeEnvelope = 1;
    public const int PbxEventEnvelope = 1;
    public const int PbxCommandEnvelope = 1;
    public const int PbxQueryEnvelope = 1;
}
