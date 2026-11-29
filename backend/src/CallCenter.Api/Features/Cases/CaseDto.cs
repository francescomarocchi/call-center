using System.Linq.Expressions;
using CallCenter.Api.Features.Cases.Domain;
using CallCenter.Api.Features.Insurances.Domain;

namespace CallCenter.Api.Features.Cases;

public sealed record CaseDto(
    int Id,
    string? ExternalRef,
    string FirstName,
    string LastName,
    string? TaxCode,
    DateOnly? BirthDate,
    string Phone,
    string? Email,
    string? Address,
    string Status,
    string Priority,
    string State,
    string ClaimStatus,
    string? ClaimNumber,
    int ClaimLevel,
    string? ClaimType,
    string? Plate,
    int AttemptCount,
    int MaxAttempts,
    long? CallbackId,
    DateTime? CallbackAtUtc,
    string? CallbackKind,
    string? CallbackNote,
    DateTime? DueAtUtc,
    string? WorkshopName,
    int? WorkshopDistanceKm,
    int? LockedByOperatorId,
    string? LockedByOperatorName,
    DateTime? LockedAtUtc,
    string? Outcome,
    string? OutcomeSubstate,
    DateTime? AppointmentAtUtc,
    string InsuranceCode,
    int? AssignedOperatorId,
    string? AssignedOperatorName,
    DateTime CreatedAtUtc);

public static class CaseProjection
{
    public static readonly Expression<Func<CaseFile, CaseDto>> Value =
        c => new CaseDto(
            c.Id,
            c.ExternalRef,
            c.FirstName,
            c.LastName,
            c.TaxCode,
            c.BirthDate,
            c.Phone,
            c.Email,
            c.Address,
            c.Status.ToString(),
            c.Priority.ToString(),
            c.State.ToString(),
            c.ClaimStatus.ToString(),
            c.ClaimNumber,
            c.ClaimLevel,
            c.ClaimType,
            c.Plate,
            c.AttemptCount,
            c.MaxAttempts,
            c.Callbacks
                .Where(x => x.SupersededAtUtc == null && x.DeletedAtUtc == null)
                .OrderByDescending(x => x.CreatedAtUtc)
                .ThenByDescending(x => x.Id)
                .Select(x => (long?)x.Id)
                .FirstOrDefault(),
            c.Callbacks
                .Where(x => x.SupersededAtUtc == null && x.DeletedAtUtc == null)
                .OrderByDescending(x => x.CreatedAtUtc)
                .ThenByDescending(x => x.Id)
                .Select(x => (DateTime?)x.CallbackAtUtc)
                .FirstOrDefault(),
            c.Callbacks
                .Where(x => x.SupersededAtUtc == null && x.DeletedAtUtc == null)
                .OrderByDescending(x => x.CreatedAtUtc)
                .ThenByDescending(x => x.Id)
                .Select(x => x.Kind.ToString())
                .FirstOrDefault(),
            c.Callbacks
                .Where(x => x.SupersededAtUtc == null && x.DeletedAtUtc == null)
                .OrderByDescending(x => x.CreatedAtUtc)
                .ThenByDescending(x => x.Id)
                .Select(x => x.Note)
                .FirstOrDefault(),
            c.DueAtUtc,
            c.WorkshopName,
            c.WorkshopDistanceKm,
            c.LockedByOperatorId,
            c.LockedByOperator != null ? c.LockedByOperator.DisplayName : null,
            c.LockedAtUtc,
            c.Outcome != null ? c.Outcome.ToString() : null,
            c.OutcomeSubstate,
            c.AppointmentAtUtc,
            c.Insurance.Code,
            c.AssignedOperatorId,
            c.AssignedOperator != null ? c.AssignedOperator.DisplayName : null,
            c.CreatedAtUtc);
}
