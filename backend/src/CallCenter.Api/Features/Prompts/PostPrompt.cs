using System.Text.Json;
using CallCenter.Api.Features.Calls;
using CallCenter.Api.Features.Calls.Domain;
using CallCenter.Api.Features.Calls.Infrastructure;
using CallCenter.Api.Features.Cases.Domain;
using CallCenter.Api.Features.Prompts.Domain;
using CallCenter.Api.Features.Prompts.Infrastructure;
using CallCenter.Api.Features.Shared.Domain;
using CallCenter.Api.Features.Shared.Infrastructure.Persistence;
using CallCenter.Api.Features.Shared.Infrastructure.Realtime;
using CallCenter.Api.Features.Shared.Infrastructure.Serialization;
using CallCenter.Api.Features.Telephony.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace CallCenter.Api.Features.Prompts;

public sealed record PromptRequestDto(
    string? Title,
    string? Question,
    JsonElement? Options,
    bool? AllowCustom,
    int? TimeoutMs,
    JsonElement? Meta);

public sealed record PromptCaseInfo(
    int Id,
    int InsuranceId,
    string? ExternalRef,
    string FirstName,
    string LastName,
    string? TaxCode,
    string Phone,
    string Status,
    int? AssignedOperatorId,
    string? AssignedOperatorName,
    DateTime CreatedAtUtc);

/// <summary>
/// POST /api/prompts — PBX-facing routing request.
///
/// The endpoint no longer waits for an operator to accept the call. It resolves
/// the caller to an available operator and returns that operator's extension
/// immediately, so the PBX can route the call and the extension starts ringing.
///
/// The case is attached automatically when the caller has exactly one open
/// matching case. When several cases match, the call is still routed
/// immediately and the operator receives the existing prompt to choose which
/// case the call belongs to; the HTTP response does not wait for that choice.
/// </summary>
public sealed class PostPrompt
{
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new UtcDateTimeJsonConverter());
        return options;
    }

    public static async Task<IResult> Handle(
        PromptRequestDto request,
        HttpContext context,
        PromptManager prompts,
        RealtimeConnections realtime,
        IncomingCallRegistry registry,
        CallWaitingRegistry callWaiting,
        InboundCallTracker inboundTracker,
        CallCenterDbContext db,
        RoutingResolver resolver,
        IServiceScopeFactory scopes,
        IOptions<PromptOptions> options,
        ILogger<PostPrompt> logger,
        CancellationToken ct)
    {
        var startedAt = DateTime.UtcNow;

        if (!IsAuthorized(context, options.Value))
        {
            return Results.Json(
                new { ok = false, error = "Token della richiesta non valido." },
                statusCode: StatusCodes.Status401Unauthorized);
        }

        var caller = ReadCaller(request.Meta);

        // Temporary diagnostic: verify which history id the PBX script sends.
        var chid = ReadMetaString(request.Meta, "chid");
        var historyId = ReadMetaString(request.Meta, "historyId");
        var historyProperties = request.Meta is { ValueKind: JsonValueKind.Object } metaObject
            && metaObject.TryGetProperty("historyProperties", out var propertiesElement)
                ? propertiesElement.GetRawText()
                : "<missing>";
        Console.WriteLine(
            $"[prompts] chid={chid ?? "<null>"} historyId={historyId ?? "<null>"} " +
            $"historyProperties={historyProperties} meta={(request.Meta is { } raw ? raw.GetRawText() : "<null>")}");

        if (string.IsNullOrWhiteSpace(caller))
        {
            return Results.Json(
                new
                {
                    ok = false,
                    error = "meta.caller mancante: impossibile identificare la pratica."
                },
                statusCode: StatusCodes.Status409Conflict);
        }

        IReadOnlyList<PromptOption> offered = [];
        if (request.Options is { ValueKind: JsonValueKind.Array } rawOptions)
        {
            offered = PromptManager.NormalizeOptions(rawOptions, options.Value.MaxOptions);
        }

        var allowedExtensions = offered.Count > 0
            ? offered.Select(x => x.Value).ToArray()
            : null;
        var resolution = await resolver.ResolveAsync(
            caller,
            ct,
            allowedExtensions,
            allowUnassignedCases: true);
        var operatorTarget = resolution.Operator;
        var extension = operatorTarget?.Extension;

        // Notification-only: if the case owner is busy and the call is going
        // somewhere else, tell the owner. The call itself is not held and its
        // routing is not changed.
        if (ShouldNotifyBusyOwner(resolution))
        {
            await NotifyBusyOwnerAsync(
                db,
                realtime,
                callWaiting,
                options.Value,
                resolution,
                caller,
                chid ?? historyId,
                logger);
        }

        if (operatorTarget is null || string.IsNullOrWhiteSpace(extension))
        {
            logger.LogWarning(
                "Routing for {Caller} refused: {Reason}.",
                caller,
                resolution.Reason);
            await RecordUnroutedAttemptAsync(
                db,
                caller,
                null,
                null,
                chid ?? historyId,
                resolution.Reason,
                logger,
                ct);
            return Results.Json(
                new
                {
                    ok = false,
                    status = resolution.Reason,
                    error = resolution.Reason == "NO_CASE"
                        ? "Nessuna pratica aperta per il chiamante."
                        : "Nessun operatore disponibile per la pratica."
                },
                statusCode: StatusCodes.Status409Conflict);
        }

        if (!realtime.HasOperator(operatorTarget.Id))
        {
            logger.LogWarning(
                "Routing for {Caller}: operator {OperatorId} has no WebSocket connection.",
                caller,
                operatorTarget.Id);
            await RecordUnroutedAttemptAsync(
                db,
                caller,
                operatorTarget.Id,
                extension,
                chid ?? historyId,
                "OPERATOR_OFFLINE",
                logger,
                ct);
            return Results.Json(
                new
                {
                    ok = false,
                    error = "L'operatore assegnato non è connesso alla postazione."
                },
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        var cases = await LoadCasesAsync(db, caller, operatorTarget.InsuranceId, ct);
        var autoCase = AutoSelectedCase(cases);
        var needsCaseSelection = NeedsCaseSelection(cases);

        var interactionId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        long? recordId = null;

        // Create the ledger row and start tracking before answering the PBX:
        // the extension is about to ring, whether or not the operator ever
        // touches the UI.
        try
        {
            var record = new CallRecord
            {
                CaseId = autoCase?.Id,
                InsuranceId = autoCase?.InsuranceId ?? operatorTarget.InsuranceId,
                OperatorId = operatorTarget.Id,
                Direction = CallDirection.Inbound,
                Status = CallLifecycle.Ringing,
                Phone = caller,
                Extension = extension,
                ThreeCxHistoryId = chid ?? historyId,
                StartedAtUtc = now,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };
            db.CallRecords.Add(record);
            // The PBX may disconnect as soon as it has the answer; routing must
            // not be lost with the HTTP request token.
            await db.SaveChangesAsync(CancellationToken.None);
            recordId = record.Id;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not create the inbound call record for {Caller}.", caller);
        }

        if (autoCase is { AssignedOperatorId: null })
        {
            await AssignCaseIfUnassignedAsync(
                db,
                autoCase.Id,
                operatorTarget.Id,
                logger,
                CancellationToken.None);
        }

        if (recordId is long savedRecordId)
        {
            inboundTracker.Start(
                interactionId,
                savedRecordId,
                operatorTarget.Id,
                extension,
                caller,
                autoCase?.Id);
        }

        var view = new IncomingCallView(
            ParticipantId: 0,
            CallId: 0,
            Phone: caller,
            CallerName: autoCase is null
                ? caller
                : $"{autoCase.FirstName} {autoCase.LastName}".Trim(),
            Did: ReadMetaString(request.Meta, "dn") ?? string.Empty,
            Status: "Ringing",
            AtUtc: now,
            CaseId: autoCase?.Id,
            ExternalRef: autoCase?.ExternalRef,
            FirstName: autoCase?.FirstName,
            LastName: autoCase?.LastName,
            TaxCode: autoCase?.TaxCode,
            OperatorId: operatorTarget.Id,
            OperatorName: operatorTarget.DisplayName,
            Extension: extension,
            Reason: autoCase is null ? "AUTO_ROUTE" : "AUTO_ROUTE_CASE",
            InteractionId: interactionId,
            RecordId: recordId);

        registry.Set(view);
        await realtime.SendToOperatorAsync(
            operatorTarget.Id,
            new { type = "incoming-call", call = view },
            CancellationToken.None);

        // Multi-case calls are already routed. The prompt is only a case
        // selector and must not hold the PBX response.
        OperatorPrompt? selectionPrompt = null;
        if (needsCaseSelection)
        {
            try
            {
                var (prompt, result) = await prompts.RequestAsync(
                    new PromptInput(
                        Title: "Seleziona pratica",
                        Question: $"{caller} sta chiamando sull'interno {extension}. Seleziona la pratica da collegare alla chiamata.",
                        Options: new[] { new PromptOption(extension, "Nessuna pratica") },
                        AllowCustom: false,
                        AllowDecline: true,
                        TimeoutMs: options.Value.CaseSelectionTimeoutMs,
                        Meta: BuildMeta(
                            request.Meta,
                            cases,
                            extension,
                            caller,
                            "select-case",
                            recordId,
                            interactionId)),
                    operatorTarget.Id,
                    CancellationToken.None);

                selectionPrompt = prompt;
                _ = CompleteCaseSelectionAsync(
                    scopes,
                    realtime,
                    registry,
                    inboundTracker,
                    logger,
                    view,
                    operatorTarget,
                    cases,
                    result);
            }
            catch (PromptValidationException ex)
            {
                logger.LogWarning(ex, "Could not show the case selector for {Caller}.", caller);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Could not show the case selector for {Caller}.", caller);
            }
        }

        logger.LogInformation(
            "Inbound call from {Caller} routed to operator {OperatorId} on {Extension} ({CaseCount} matching cases, selection pending: {Pending}).",
            caller,
            operatorTarget.Id,
            extension,
            cases.Count,
            needsCaseSelection);

        return Results.Json(new
        {
            ok = true,
            requestId = selectionPrompt?.RequestId ?? $"route-{interactionId:N}",
            answer = extension,
            caseId = autoCase?.Id,
            status = "answered",
            selectionPending = needsCaseSelection,
            at = now,
            latencyMs = (long)(DateTime.UtcNow - startedAt).TotalMilliseconds
        });
    }

    /// <summary>One case is attached without asking; several require a choice.</summary>
    internal static PromptCaseInfo? AutoSelectedCase(IReadOnlyList<PromptCaseInfo> cases) =>
        cases.Count == 1 ? cases[0] : null;

    internal static bool NeedsCaseSelection(IReadOnlyList<PromptCaseInfo> cases) =>
        cases.Count > 1;

    /// <summary>
    /// True when the selected case owner is busy and the call is being handled
    /// by someone else or by the fallback queue.
    /// </summary>
    internal static bool ShouldNotifyBusyOwner(RoutingResolution resolution) =>
        resolution.PreferredOwner is { IsBusy: true } owner
        && (resolution.Operator is null || resolution.Operator.Id != owner.Id);

    private static async Task NotifyBusyOwnerAsync(
        CallCenterDbContext db,
        RealtimeConnections realtime,
        CallWaitingRegistry callWaiting,
        PromptOptions options,
        RoutingResolution resolution,
        string caller,
        string? historyId,
        ILogger logger)
    {
        var owner = resolution.PreferredOwner;
        if (owner is null)
        {
            return;
        }

        var cases = await LoadCasesAsync(db, caller, owner.InsuranceId, CancellationToken.None);
        var selected = resolution.Case is null
            ? null
            : cases.FirstOrDefault(x => x.Id == resolution.Case.Id);

        var firstName = selected?.FirstName ?? resolution.Case?.FirstName;
        var lastName = selected?.LastName ?? resolution.Case?.LastName;
        var callerName = $"{firstName} {lastName}".Trim();
        if (string.IsNullOrWhiteSpace(callerName))
        {
            callerName = caller;
        }

        var notice = new CallWaitingView(
            Id: historyId ?? $"waiting-{Guid.NewGuid():N}",
            Phone: caller,
            CallerName: callerName,
            CaseId: selected?.Id ?? resolution.Case?.Id,
            ExternalRef: selected?.ExternalRef ?? resolution.Case?.ExternalRef,
            FirstName: firstName,
            LastName: lastName,
            TaxCode: selected?.TaxCode ?? resolution.Case?.TaxCode,
            CaseStatus: selected?.Status,
            QueueDn: resolution.Operator is null ? options.FallbackQueueDn : null,
            HandledByExtension: resolution.Operator?.Extension,
            HandledByName: resolution.Operator?.DisplayName,
            OperatorId: owner.Id,
            AtUtc: DateTime.UtcNow,
            HistoryId: historyId);

        callWaiting.Set(notice);

        // The owner may be temporarily disconnected; the registry replays the
        // notice when the browser reconnects.
        await realtime.SendToOperatorAsync(
            owner.Id,
            new { type = "call-waiting", call = notice },
            CancellationToken.None);

        logger.LogInformation(
            "Busy owner {OperatorId} notified of call from {Caller} (queue: {Queue}, handled by: {HandledBy}).",
            owner.Id,
            caller,
            notice.QueueDn ?? "-",
            notice.HandledByExtension ?? "-");
    }

    /// <summary>
    /// Waits for the operator's case choice (the call is already ringing) and
    /// attaches the selected case to the live ledger row. It intentionally uses
    /// its own DI scope and a non-request token: the HTTP request has already
    /// completed by the time the operator answers.
    /// </summary>
    private static async Task CompleteCaseSelectionAsync(
        IServiceScopeFactory scopes,
        RealtimeConnections realtime,
        IncomingCallRegistry registry,
        InboundCallTracker inboundTracker,
        ILogger logger,
        IncomingCallView view,
        RoutingOperator operatorTarget,
        IReadOnlyList<PromptCaseInfo> cases,
        Task<PromptResolution> result)
    {
        PromptResolution resolution;
        try
        {
            resolution = await result;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Case selection failed for {Caller}.", view.Phone);
            return;
        }

        if (resolution.Status != "answered" || resolution.CaseId is not int caseId)
        {
            logger.LogInformation(
                "Case selection for {Caller}: {Status}. The call stays without a case.",
                view.Phone,
                resolution.Status);
            return;
        }

        var selected = cases.FirstOrDefault(x => x.Id == caseId);
        if (selected is null)
        {
            logger.LogWarning(
                "Case selection for {Caller}: case {CaseId} was not offered.",
                view.Phone,
                caseId);
            return;
        }

        if (view.RecordId is not long recordId)
        {
            logger.LogWarning(
                "Case selection for {Caller}: no ledger row to attach case {CaseId}.",
                view.Phone,
                caseId);
            return;
        }

        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<CallCenterDbContext>();

            var record = await db.CallRecords.SingleOrDefaultAsync(
                x => x.Id == recordId && x.OperatorId == operatorTarget.Id,
                CancellationToken.None);

            if (record is null
                || record.EndedAtUtc is not null
                || record.Status is CallLifecycle.Ended or CallLifecycle.Failed)
            {
                logger.LogInformation(
                    "Case selection for {Caller}: call {RecordId} is no longer active.",
                    view.Phone,
                    recordId);
                return;
            }

            var caseRow = await db.Cases.SingleOrDefaultAsync(
                x => x.Id == caseId && x.InsuranceId == operatorTarget.InsuranceId,
                CancellationToken.None);

            if (caseRow is null || caseRow.Status == CaseStatus.Closed)
            {
                logger.LogWarning(
                    "Case selection for {Caller}: case {CaseId} is not available.",
                    view.Phone,
                    caseId);
                return;
            }

            if (!LinkCallCase.SamePhoneNumber(record.Phone, caseRow.Phone))
            {
                logger.LogWarning(
                    "Case selection for {Caller}: case {CaseId} phone does not match.",
                    view.Phone,
                    caseId);
                return;
            }

            record.CaseId = caseRow.Id;
            record.UpdatedAtUtc = DateTime.UtcNow;

            if (caseRow.AssignedOperatorId is null)
            {
                caseRow.AssignedOperatorId = operatorTarget.Id;
                if (caseRow.Status == CaseStatus.New)
                {
                    caseRow.Status = CaseStatus.Assigned;
                }
                caseRow.UpdatedAtUtc = DateTime.UtcNow;
            }

            await db.SaveChangesAsync(CancellationToken.None);

            inboundTracker.SetCase(recordId, caseRow.Id);

            registry.Set(view with
            {
                CaseId = caseRow.Id,
                ExternalRef = caseRow.ExternalRef,
                FirstName = caseRow.FirstName,
                LastName = caseRow.LastName,
                TaxCode = caseRow.TaxCode
            });

            await realtime.SendToOperatorAsync(
                operatorTarget.Id,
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
                CancellationToken.None);

            logger.LogInformation(
                "Case {CaseId} linked to live call {RecordId} for {Caller}.",
                caseRow.Id,
                recordId,
                view.Phone);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not link the selected case to call {RecordId}.", recordId);
        }
    }

    /// <summary>
    /// Records a call that the PBX script offered but the BFF could not route
    /// (no operator, operator offline, no case). It has the chid, so the CDR
    /// ingest can later fill disposition, timings and the final case match.
    /// It is intentionally not created if the same chid is already present.
    /// </summary>
    private static async Task RecordUnroutedAttemptAsync(
        CallCenterDbContext db,
        string caller,
        int? operatorId,
        string? extension,
        string? historyId,
        string reason,
        ILogger logger,
        CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(historyId))
        {
            var exists = await db.CallRecords
                .AnyAsync(x => x.ThreeCxHistoryId == historyId, ct);
            if (exists)
            {
                return;
            }
        }

        var (caseId, insuranceId) = await FindSingleOpenCaseAsync(db, caller, ct);
        var now = DateTime.UtcNow;
        var record = new CallRecord
        {
            CaseId = caseId,
            InsuranceId = insuranceId,
            OperatorId = operatorId,
            Direction = CallDirection.Inbound,
            Status = CallLifecycle.Failed,
            Phone = caller,
            Extension = extension ?? string.Empty,
            StartedAtUtc = now,
            ThreeCxHistoryId = historyId,
            Error = reason.Length > AppLimits.MaxErrorLength
                ? reason[..AppLimits.MaxErrorLength]
                : reason,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
        db.CallRecords.Add(record);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not record the unrouted call attempt for {Caller}.", caller);
        }
    }

    private static async Task<(int? CaseId, int? InsuranceId)> FindSingleOpenCaseAsync(
        CallCenterDbContext db,
        string caller,
        CancellationToken ct)
    {
        var digits = RoutingResolver.Digits(caller);
        if (digits.Length < AppLimits.PhoneMatchMinimumDigits)
        {
            return (null, null);
        }

        var suffix = digits.Length > AppLimits.PhoneMatchSuffixDigits
            ? digits[^AppLimits.PhoneMatchSuffixDigits..]
            : digits;
        var candidates = await db.Cases
            .AsNoTracking()
            .Where(c => c.Status != CaseStatus.Closed
                && EF.Functions.Like(c.Phone, $"%{suffix}"))
            .OrderByDescending(c => c.CreatedAtUtc)
            .ToListAsync(ct);

        var matches = candidates
            .Where(c => RoutingResolver.Digits(c.Phone).EndsWith(suffix, StringComparison.Ordinal))
            .ToList();

        if (matches.Count == 1)
        {
            return (matches[0].Id, matches[0].InsuranceId);
        }

        // Multiple cases: leave it unassigned, but keep the insurance so the
        // call remains visible in the operator's call list until it is linked.
        return (null, matches.FirstOrDefault()?.InsuranceId);
    }

    private static async Task AssignCaseIfUnassignedAsync(
        CallCenterDbContext db,
        int caseId,
        int operatorId,
        ILogger logger,
        CancellationToken ct)
    {
        try
        {
            var caseRow = await db.Cases.SingleOrDefaultAsync(x => x.Id == caseId, ct);
            if (caseRow is null || caseRow.AssignedOperatorId is not null)
            {
                return;
            }

            caseRow.AssignedOperatorId = operatorId;
            if (caseRow.Status == CaseStatus.New)
            {
                caseRow.Status = CaseStatus.Assigned;
            }
            caseRow.UpdatedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not assign case {CaseId} to operator {OperatorId}.",
                caseId, operatorId);
        }
    }

    private static string? ReadMetaString(JsonElement? meta, string name)
    {
        if (meta is not { ValueKind: JsonValueKind.Object } obj
            || !obj.TryGetProperty(name, out var value)
            || value.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        return value.GetString();
    }

    private static string? ReadCaller(JsonElement? meta)
    {
        if (meta is not { ValueKind: JsonValueKind.Object } obj
            || !obj.TryGetProperty("caller", out var caller)
            || caller.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        return caller.GetString()?.Trim();
    }

    private static async Task<IReadOnlyList<PromptCaseInfo>> LoadCasesAsync(
        CallCenterDbContext db,
        string caller,
        int insuranceId,
        CancellationToken ct)
    {
        var digits = RoutingResolver.Digits(caller);
        var suffix = digits.Length > AppLimits.PhoneMatchSuffixDigits
            ? digits[^AppLimits.PhoneMatchSuffixDigits..]
            : digits;

        var rows = await db.Cases
            .AsNoTracking()
            .Where(c => c.InsuranceId == insuranceId
                && c.Status != CaseStatus.Closed
                && EF.Functions.Like(c.Phone, $"%{suffix}"))
            .OrderByDescending(c => c.CreatedAtUtc)
            .Select(c => new
            {
                c.Id,
                c.InsuranceId,
                c.ExternalRef,
                c.FirstName,
                c.LastName,
                c.TaxCode,
                c.Phone,
                c.Status,
                c.AssignedOperatorId,
                AssignedOperatorName = c.AssignedOperator != null
                    ? c.AssignedOperator.DisplayName
                    : null,
                c.CreatedAtUtc
            })
            .ToListAsync(ct);

        return rows
            .Where(c => RoutingResolver.Digits(c.Phone)
                .EndsWith(suffix, StringComparison.Ordinal))
            .Select(c => new PromptCaseInfo(
                c.Id,
                c.InsuranceId,
                c.ExternalRef,
                c.FirstName,
                c.LastName,
                c.TaxCode,
                c.Phone,
                c.Status.ToString(),
                c.AssignedOperatorId,
                c.AssignedOperatorName,
                c.CreatedAtUtc))
            .ToList();
    }

    private static JsonElement BuildMeta(
        JsonElement? original,
        IReadOnlyList<PromptCaseInfo> cases,
        string extension,
        string caller,
        string purpose,
        long? recordId,
        Guid interactionId)
    {
        var meta = new Dictionary<string, object?>();

        if (original is { ValueKind: JsonValueKind.Object } obj)
        {
            foreach (var property in obj.EnumerateObject())
            {
                meta[property.Name] = property.Value;
            }
        }

        meta["caller"] = caller;
        meta["extension"] = extension;
        meta["cases"] = cases;
        meta["purpose"] = purpose;
        meta["recordId"] = recordId;
        meta["interactionId"] = interactionId.ToString();

        return JsonSerializer.SerializeToElement(meta, JsonOptions);
    }

    private static bool IsAuthorized(HttpContext context, PromptOptions options)
    {
        var expected = options.ApiToken;
        if (string.IsNullOrWhiteSpace(expected))
        {
            return true;
        }

        var direct = context.Request.Headers["X-Api-Token"].FirstOrDefault()?.Trim();
        if (string.Equals(direct, expected, StringComparison.Ordinal))
        {
            return true;
        }

        var authorization = context.Request.Headers.Authorization.FirstOrDefault()?.Trim() ?? string.Empty;
        const string bearerPrefix = "Bearer ";
        return authorization.StartsWith(bearerPrefix, StringComparison.OrdinalIgnoreCase)
            && string.Equals(
                authorization[bearerPrefix.Length..].Trim(),
                expected,
                StringComparison.Ordinal);
    }
}
