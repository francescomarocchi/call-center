using System.Linq.Expressions;
using CallCenter.Core.Features.Cases.Domain;
using CallCenter.Core.Features.Insurances.Domain;

namespace CallCenter.Core.Features.Cases;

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
    long? CallbackId,
    DateTime? CallbackAtUtc,
    string? CallbackKind,
    string? CallbackNote,
    DateTime? DueAtUtc,
    string? WorkshopName,
    double? WorkshopDistanceKm,
    int? LockedByOperatorId,
    string? LockedByOperatorName,
    DateTime? LockedAtUtc,
    string? Outcome,
    string? OutcomeSubstate,
    DateTime? AppointmentAtUtc,
    string InsuranceCode,
    int? AssignedOperatorId,
    string? AssignedOperatorName,
    DateTime CreatedAtUtc,
    string? AddressStreet = null,
    string? AddressHouseNumber = null,
    string? AddressCity = null,
    string? AddressProvince = null,
    string? AddressPostalCode = null,
    string? AddressCountry = null,
    double? Latitude = null,
    double? Longitude = null,
    string? GeocodingProvider = null,
    string? GeocodingAccuracy = null,
    string? GeocodingStatus = null,
    string? GeocodingError = null,
    DateTime? GeocodedAtUtc = null,
    int? CarbodyshopId = null,
    string? WorkshopAddress = null,
    int? WorkshopDurationMinutes = null,
    bool WorkshopSelectionStale = false,
    DateTime? AppointmentStartUtc = null,
    DateTime? AppointmentEndUtc = null,
    string? AppointmentSlotKey = null);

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
            c.CreatedAtUtc,
            c.AddressStreet,
            c.AddressHouseNumber,
            c.AddressCity,
            c.AddressProvince,
            c.AddressPostalCode,
            c.AddressCountry,
            c.Latitude,
            c.Longitude,
            c.GeocodingProvider,
            c.GeocodingAccuracy,
            c.GeocodingStatus,
            c.GeocodingError,
            c.GeocodedAtUtc,
            c.CarbodyshopId,
            c.WorkshopAddress,
            c.WorkshopDurationMinutes,
            c.WorkshopSelectionStale,
            c.AppointmentStartUtc,
            c.AppointmentEndUtc,
            c.AppointmentSlotKey);
}
