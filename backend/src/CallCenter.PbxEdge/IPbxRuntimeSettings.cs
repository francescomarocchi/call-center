namespace CallCenter.PbxEdge;

/// <summary>Runtime policy values the PBX edge needs while tracking calls.</summary>
public interface IPbxRuntimeSettings
{
    Task<int> GetWrapUpSecondsAsync(CancellationToken ct = default);
}
