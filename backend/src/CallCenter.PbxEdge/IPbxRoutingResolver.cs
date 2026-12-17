namespace CallCenter.PbxEdge;

public sealed record RoutingCase(
    int Id,
    int InsuranceId,
    int? AssignedOperatorId,
    string Phone,
    string? ExternalRef,
    string FirstName,
    string LastName,
    string? TaxCode,
    DateTime CreatedAtUtc);

public sealed record RoutingOperator(
    int Id,
    string DisplayName,
    string? Extension,
    int InsuranceId,
    bool IsOnline,
    bool IsBusy,
    DateTime? LastCallAtUtc);

public sealed record RoutingResolution(
    RoutingCase? Case,
    RoutingOperator? Operator,
    string Reason,
    RoutingOperator? PreferredOwner = null);

/// <summary>
/// Routing-decision port used by the PBX edge. The business policy and data
/// access remain in the core; the edge only asks where an inbound call should
/// be routed.
/// </summary>
public interface IPbxRoutingResolver
{
    Task<RoutingResolution> ResolveAsync(
        string phone,
        CancellationToken ct,
        IReadOnlyCollection<string>? allowedExtensions = null,
        bool allowUnassignedCases = false);
}
