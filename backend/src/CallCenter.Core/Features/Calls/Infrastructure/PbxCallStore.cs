using CallCenter.Contracts;
using CallCenter.Core.Features.Calls.Domain;
using CallCenter.Core.Features.Cases.Domain;
using CallCenter.Core.Features.Shared.Domain;
using CallCenter.Core.Features.Shared.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Core.Features.Calls.Infrastructure;

/// <summary>
/// Core-side persistence adapter for the PBX edge ports. All database access
/// for live routing/tracking stays in the core behind <see cref="IPbxCallStore"/>.
/// </summary>
public sealed class PbxCallStore(
    IServiceScopeFactory scopes,
    ILogger<PbxCallStore> logger) : IPbxCallStore
{
    public async Task<PbxOperatorTarget?> FindOperatorByExtensionAsync(
        string extension,
        CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CallCenterDbContext>();
        var row = await db.Operators
            .AsNoTracking()
            .Where(o => o.IsActive
                && o.Extensions.Any(e => e.ValidToUtc == null && e.Extension == extension))
            .Select(o => new { o.Id, o.DisplayName, o.InsuranceId })
            .FirstOrDefaultAsync(ct);

        return row is null
            ? null
            : new PbxOperatorTarget(row.Id, row.DisplayName, row.InsuranceId);
    }

    public async Task<PbxCaseDetails?> FindSingleCaseAsync(
        string phone,
        int insuranceId,
        CancellationToken ct)
    {
        var digits = PhoneNumbers.Digits(phone);
        if (digits.Length < AppLimits.PhoneMatchMinimumDigits)
        {
            return null;
        }

        var suffix = digits.Length > AppLimits.PhoneMatchSuffixDigits
            ? digits[^AppLimits.PhoneMatchSuffixDigits..]
            : digits;

        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CallCenterDbContext>();
        var candidates = await db.Cases
            .AsNoTracking()
            .Where(c => c.InsuranceId == insuranceId
                && c.Status != CaseStatus.Closed
                && EF.Functions.Like(c.Phone, $"%{suffix}"))
            .OrderByDescending(c => c.CreatedAtUtc)
            .Select(c => new
            {
                c.Id,
                c.ExternalRef,
                c.FirstName,
                c.LastName,
                c.TaxCode,
                c.Phone
            })
            .ToListAsync(ct);

        var matches = candidates
            .Where(c => PhoneNumbers.Digits(c.Phone)
                .EndsWith(suffix, StringComparison.Ordinal))
            .ToList();

        if (matches.Count != 1)
        {
            return null;
        }

        var match = matches[0];
        return new PbxCaseDetails(
            match.Id,
            match.ExternalRef,
            match.FirstName,
            match.LastName,
            match.TaxCode);
    }

    public async Task<bool> HasTrackedCallAsync(
        int operatorId,
        string phone,
        long? callId,
        int? participantId,
        bool hasWaitingNotice,
        CancellationToken ct)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<CallCenterDbContext>();
            var activeOutbound = await db.CallRecords
                .AsNoTracking()
                .AnyAsync(x => x.OperatorId == operatorId
                    && x.Direction == CallDirection.Outbound
                    && x.EndedAtUtc == null, ct);
            if (activeOutbound)
            {
                // The participant events belong to an outbound makecall, not
                // to a queue-delivered inbound call.
                return true;
            }

            var active = await db.CallRecords
                .AsNoTracking()
                .Where(x => x.OperatorId == operatorId
                    && x.Direction == CallDirection.Inbound
                    && x.EndedAtUtc == null)
                .OrderByDescending(x => x.StartedAtUtc)
                .ToListAsync(ct);

            var match = active.FirstOrDefault(x => SamePhone(x.Phone, phone));
            if (match is null)
            {
                return false;
            }

            if (callId is long trackedCallId && match.ThreeCxCallId == trackedCallId)
            {
                return true;
            }

            if (participantId is int trackedParticipantId
                && match.ThreeCxParticipantId == trackedParticipantId)
            {
                return true;
            }

            // The /api/prompts row has no 3CX ids until its tracker observes
            // the call. With no waiting notice, this participant is that call.
            return match.ThreeCxCallId is null && !hasWaitingNotice;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Prefer missing a live banner over creating a duplicate ledger row.
            logger.LogDebug(ex, "Could not check the active call for {Phone}.", phone);
            return true;
        }
    }

    public async Task<PbxCallRecordRef?> CreateOrReuseQueueRecordAsync(
        PbxQueueRecordDraft draft,
        CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CallCenterDbContext>();
        CallRecord? record = null;

        if (!string.IsNullOrWhiteSpace(draft.HistoryId))
        {
            record = await db.CallRecords
                .FirstOrDefaultAsync(x => x.ThreeCxHistoryId == draft.HistoryId, ct);

            if (record is { EndedAtUtc: not null })
            {
                return null;
            }
        }

        if (record is null && draft.CallId is long callId)
        {
            record = await db.CallRecords
                .Where(x => x.OperatorId == draft.OperatorId
                    && x.Direction == CallDirection.Inbound
                    && x.ThreeCxCallId == callId
                    && x.EndedAtUtc == null)
                .FirstOrDefaultAsync(ct);
        }

        var now = DateTime.UtcNow;
        if (record is null)
        {
            record = new CallRecord
            {
                CaseId = draft.CaseId,
                InsuranceId = draft.InsuranceId,
                OperatorId = draft.OperatorId,
                Direction = CallDirection.Inbound,
                Status = CallLifecycle.Ringing,
                Phone = draft.Phone,
                Extension = draft.Extension,
                ThreeCxHistoryId = draft.HistoryId,
                ThreeCxCallId = draft.CallId,
                ThreeCxParticipantId = draft.ParticipantId,
                StartedAtUtc = now,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };
            db.CallRecords.Add(record);
        }
        else
        {
            record.CaseId = draft.CaseId ?? record.CaseId;
            record.InsuranceId = draft.InsuranceId;
            record.OperatorId = draft.OperatorId;
            record.Direction = CallDirection.Inbound;
            record.Status = CallLifecycle.Ringing;
            record.Phone = draft.Phone;
            record.Extension = draft.Extension;
            record.ThreeCxHistoryId ??= draft.HistoryId;
            record.ThreeCxCallId = draft.CallId;
            record.ThreeCxParticipantId = draft.ParticipantId;
            record.EndedAtUtc = null;
            record.Error = null;
            record.UpdatedAtUtc = now;
            if (record.StartedAtUtc == default)
            {
                record.StartedAtUtc = now;
            }
        }

        await db.SaveChangesAsync(CancellationToken.None);
        return new PbxCallRecordRef(record.Id, record.CaseId);
    }

    public async Task<long> CreateInboundRecordAsync(
        PbxInboundRecordDraft draft,
        CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CallCenterDbContext>();
        var record = new CallRecord
        {
            CaseId = draft.CaseId,
            InsuranceId = draft.InsuranceId,
            OperatorId = draft.OperatorId,
            Direction = CallDirection.Inbound,
            Status = CallLifecycle.Ringing,
            Phone = draft.Phone,
            Extension = draft.Extension,
            StartedAtUtc = draft.StartedAtUtc,
            ThreeCxCallId = draft.CallId,
            ThreeCxParticipantId = draft.ParticipantId,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        };
        db.CallRecords.Add(record);
        await db.SaveChangesAsync(ct);
        return record.Id;
    }

    public async Task<long> CreateOutboundRecordAsync(
        PbxOutboundRecordDraft draft,
        CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CallCenterDbContext>();
        var record = new CallRecord
        {
            CaseId = draft.CaseId,
            InsuranceId = draft.InsuranceId,
            OperatorId = draft.OperatorId,
            Direction = CallDirection.Outbound,
            Status = CallLifecycle.Dialing,
            Phone = draft.Phone,
            Extension = draft.Extension,
            StartedAtUtc = draft.StartedAtUtc,
            CreatedAtUtc = draft.StartedAtUtc,
            UpdatedAtUtc = draft.StartedAtUtc
        };
        db.CallRecords.Add(record);
        await db.SaveChangesAsync(ct);
        return record.Id;
    }

    public async Task UpdateCallRecordAsync(
        long recordId,
        CallRecordUpdate update,
        CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CallCenterDbContext>();
        var record = await db.CallRecords.SingleOrDefaultAsync(x => x.Id == recordId, ct);
        if (record is null)
        {
            return;
        }

        record.Status = update.Status;
        if (update.AnsweredAtUtc is not null)
        {
            record.AnsweredAtUtc ??= update.AnsweredAtUtc;
        }
        if (update.EndedAtUtc is not null)
        {
            record.EndedAtUtc = update.EndedAtUtc;
            record.DurationSeconds = update.DurationSeconds
                ?? (record.AnsweredAtUtc is null
                    ? 0
                    : (int)Math.Max(0, (update.EndedAtUtc.Value - record.AnsweredAtUtc.Value).TotalSeconds));
        }
        else if (update.DurationSeconds is not null)
        {
            record.DurationSeconds = update.DurationSeconds;
        }
        if (update.ThreeCxCallId is not null)
        {
            record.ThreeCxCallId ??= update.ThreeCxCallId;
        }
        if (update.Error is not null)
        {
            record.Error = update.Error.Length > AppLimits.MaxErrorLength
                ? update.Error[..AppLimits.MaxErrorLength]
                : update.Error;
        }
        record.UpdatedAtUtc = DateTime.UtcNow;

        await db.SaveChangesAsync(ct);
    }

    public async Task<PbxOutboundCallRecord?> FindOutboundCallAsync(
        long recordId,
        int operatorId,
        CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CallCenterDbContext>();
        var record = await db.CallRecords
            .AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == recordId && x.OperatorId == operatorId, ct);

        return record is null
            ? null
            : new PbxOutboundCallRecord(
                record.Id,
                record.Extension,
                record.Phone,
                record.ThreeCxCallId,
                record.AnsweredAtUtc,
                record.Status);
    }

    public async Task SaveOutboundHangupAsync(
        long recordId,
        CallLifecycle status,
        DateTime endedAtUtc,
        int durationSeconds,
        string? error,
        CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CallCenterDbContext>();
        var record = await db.CallRecords.SingleOrDefaultAsync(x => x.Id == recordId, ct);
        if (record is null)
        {
            return;
        }

        record.Status = status;
        record.EndedAtUtc = endedAtUtc;
        record.DurationSeconds = durationSeconds;
        record.Error = error;
        record.UpdatedAtUtc = endedAtUtc;
        await db.SaveChangesAsync(ct);
    }

    private static bool SamePhone(string? left, string? right)
    {
        var leftDigits = PhoneNumbers.Digits(left);
        var rightDigits = PhoneNumbers.Digits(right);
        if (leftDigits.Length == 0 || rightDigits.Length == 0)
        {
            return false;
        }

        var length = Math.Min(10, Math.Min(leftDigits.Length, rightDigits.Length));
        return leftDigits.EndsWith(rightDigits[^length..], StringComparison.Ordinal);
    }
}
