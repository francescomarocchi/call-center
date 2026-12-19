namespace CallCenter.Core.Features.Telephony.Infrastructure;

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
