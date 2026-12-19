using System.Text.Json;
using CallCenter.Contracts;
using CallCenter.Core.Features.Calls;
using CallCenter.Core.Features.Calls.Domain;
using CallCenter.Core.Features.Calls.Infrastructure;
using CallCenter.Core.Features.Cases.Domain;
using CallCenter.Core.Features.Prompts.Domain;
using CallCenter.Core.Features.Shared.Infrastructure.Persistence;
using CallCenter.Core.Features.Telephony.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Core.Features.Prompts.Infrastructure;

/// <summary>
/// Answer-time side effect for the multi-case selector prompt: attaches the
/// selected case to the live call ledger row. Runs on the instance that handled
/// the answer, reading everything it needs from the shared prompt metadata.
/// </summary>
public sealed class CaseSelectionPromptHandler(
    IServiceScopeFactory scopes,
    IRealtimePublisher realtime,
    IncomingCallRegistry registry,
    IInboundCallTracker inboundTracker,
    ILogger<CaseSelectionPromptHandler> logger) : IPromptCompletionHandler
{
    public bool CanHandle(OperatorPrompt prompt) =>
        TryReadMeta(prompt.Meta, out var meta)
        && string.Equals(ReadString(meta, "purpose"), "select-case", StringComparison.Ordinal);

    public async Task CompleteAsync(PromptCompletionContext context, CancellationToken ct)
    {
        var resolution = context.Resolution;
        if (resolution.Status != "answered" || resolution.CaseId is not int caseId)
        {
            logger.LogInformation(
                "Case selection: {Status}. The call stays without a selected case.",
                resolution.Status);
            return;
        }

        if (!TryReadMeta(context.Prompt.Meta, out var meta))
        {
            return;
        }

        if (!TryReadLong(meta, "recordId", out var recordId)
            || context.TargetOperatorId is not int operatorId)
        {
            logger.LogWarning(
                "Case selection: prompt metadata has no live record or operator.");
            return;
        }

        var insuranceId = ReadInt(meta, "operatorInsuranceId")
            ?? FindOfferedCaseInsurance(meta, caseId);
        if (insuranceId is null)
        {
            logger.LogWarning(
                "Case selection: case {CaseId} has no known insurance.",
                caseId);
            return;
        }

        var offered = ReadOfferedCaseIds(meta);
        if (offered is not null && !offered.Contains(caseId))
        {
            logger.LogWarning(
                "Case selection: case {CaseId} was not offered.",
                caseId);
            return;
        }

        var caller = ReadString(meta, "caller") ?? string.Empty;

        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<CallCenterDbContext>();

            var record = await db.CallRecords.SingleOrDefaultAsync(
                x => x.Id == recordId && x.OperatorId == operatorId,
                ct);

            if (record is null
                || record.EndedAtUtc is not null
                || record.Status is CallLifecycle.Ended or CallLifecycle.Failed)
            {
                logger.LogInformation(
                    "Case selection for {Caller}: call {RecordId} is no longer active.",
                    caller,
                    recordId);
                return;
            }

            var caseRow = await db.Cases.SingleOrDefaultAsync(
                x => x.Id == caseId && x.InsuranceId == insuranceId.Value,
                ct);

            if (caseRow is null || caseRow.Status == CaseStatus.Closed)
            {
                logger.LogWarning(
                    "Case selection for {Caller}: case {CaseId} is not available.",
                    caller,
                    caseId);
                return;
            }

            if (!LinkCallCase.SamePhoneNumber(record.Phone, caseRow.Phone))
            {
                logger.LogWarning(
                    "Case selection for {Caller}: case {CaseId} phone does not match.",
                    caller,
                    caseId);
                return;
            }

            record.CaseId = caseRow.Id;
            record.UpdatedAtUtc = DateTime.UtcNow;

            if (caseRow.AssignedOperatorId is null)
            {
                caseRow.AssignedOperatorId = operatorId;
                if (caseRow.Status == CaseStatus.New)
                {
                    caseRow.Status = CaseStatus.Assigned;
                }
                caseRow.UpdatedAtUtc = DateTime.UtcNow;
            }

            await db.SaveChangesAsync(ct);

            await inboundTracker.SetCaseAsync(recordId, caseRow.Id, ct);

            var views = await registry.ForAsync(operatorId, ct);
            var view = views.FirstOrDefault(x => x.RecordId == recordId);
            if (view is not null)
            {
                await registry.SetAsync(view with
                {
                    CaseId = caseRow.Id,
                    ExternalRef = caseRow.ExternalRef,
                    FirstName = caseRow.FirstName,
                    LastName = caseRow.LastName,
                    TaxCode = caseRow.TaxCode
                }, ct);
            }

            await realtime.SendToOperatorAsync(
                operatorId,
                new
                {
                    type = "call-case-linked",
                    recordId,
                    caseId = caseRow.Id,
                    externalRef = caseRow.ExternalRef,
                    firstName = caseRow.FirstName,
                    lastName = caseRow.LastName,
                    taxCode = caseRow.TaxCode
                },
                ct);

            logger.LogInformation(
                "Case {CaseId} linked to live call {RecordId} for {Caller}.",
                caseRow.Id,
                recordId,
                caller);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not link the selected case to call {RecordId}.", recordId);
        }
    }

    private static bool TryReadMeta(JsonElement? raw, out JsonElement meta)
    {
        if (raw is { ValueKind: JsonValueKind.Object } element)
        {
            meta = element;
            return true;
        }

        meta = default;
        return false;
    }

    private static string? ReadString(JsonElement meta, string name) =>
        meta.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static int? ReadInt(JsonElement meta, string name) =>
        meta.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.Number
        && value.TryGetInt32(out var result)
            ? result
            : null;

    private static bool TryReadLong(JsonElement meta, string name, out long result)
    {
        result = 0;
        return meta.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt64(out result);
    }

    private static HashSet<int>? ReadOfferedCaseIds(JsonElement meta)
    {
        if (!meta.TryGetProperty("cases", out var cases)
            || cases.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var ids = new HashSet<int>();
        foreach (var item in cases.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Object && ReadInt(item, "id") is int id)
            {
                ids.Add(id);
            }
        }

        return ids;
    }

    private static int? FindOfferedCaseInsurance(JsonElement meta, int caseId)
    {
        if (!meta.TryGetProperty("cases", out var cases)
            || cases.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (var item in cases.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Object
                && ReadInt(item, "id") == caseId)
            {
                return ReadInt(item, "insuranceId");
            }
        }

        return null;
    }
}
