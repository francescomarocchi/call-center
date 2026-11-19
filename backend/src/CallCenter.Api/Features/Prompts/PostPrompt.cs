using System.Text.Json;
using CallCenter.Api.Features.Auth.Domain;
using CallCenter.Api.Features.Calls.Domain;
using CallCenter.Api.Features.Cases.Domain;
using CallCenter.Api.Features.Shared.Infrastructure.Persistence;
using CallCenter.Api.Features.Prompts.Domain;
using CallCenter.Api.Features.Prompts.Infrastructure;
using CallCenter.Api.Features.Shared.Infrastructure.Realtime;
using CallCenter.Api.Features.Shared.Infrastructure.Serialization;
using CallCenter.Api.Features.Telephony.Infrastructure;
using CallCenter.Api.Features.Calls.Infrastructure;
using Microsoft.EntityFrameworkCore;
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
/// POST /api/prompts — PBX-facing consent request.
///
/// The caller from meta.caller is resolved to the open case and its owner (or
/// pool). The prompt is sent only to that operator and asks Accept/Decline.
/// Accept returns the operator's extension to the script; Decline/unknown
/// returns a non-2xx so the script falls back to its queue.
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
        InboundCallTracker inboundTracker,
        CallCenterDbContext db,
        RoutingResolver resolver,
        IOptions<PromptOptions> options,
        ILogger<PostPrompt> logger,
        CancellationToken ct)
    {
        if (!IsAuthorized(context, options.Value))
        {
            return Results.Json(
                new { ok = false, error = "Token della richiesta non valido." },
                statusCode: StatusCodes.Status401Unauthorized);
        }

        var caller = ReadCaller(request.Meta);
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
        var resolution = await resolver.ResolveAsync(caller, ct, allowedExtensions);
        var caseRow = resolution.Case;
        var operatorTarget = resolution.Operator;
        var extension = operatorTarget?.Extension;

        if (caseRow is null || operatorTarget is null || string.IsNullOrWhiteSpace(extension))
        {
            logger.LogWarning(
                "Consent for {Caller} refused: {Reason}.",
                caller,
                resolution.Reason);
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
                "Consent for {Caller}: operator {OperatorId} has no WebSocket connection.",
                caller,
                operatorTarget.Id);
            return Results.Json(
                new
                {
                    ok = false,
                    error = "L'operatore assegnato non è connesso alla postazione."
                },
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        var consentOptions = new[]
        {
            new PromptOption(extension, $"Ricevi chiamata — interno {extension}"),
            new PromptOption("__decline__", "Rifiuta")
        };

        var cases = await LoadCasesAsync(db, caller, operatorTarget.InsuranceId, ct);
        var promptMeta = BuildMeta(request.Meta, cases, extension, caller);

        OperatorPrompt prompt;
        Task<PromptResolution> result;
        try
        {
            (prompt, result) = await prompts.RequestAsync(
                new PromptInput(
                    Title: "Chiamata in ingresso",
                    Question: $"{caller}. Seleziona una pratica o ricevi la chiamata senza pratica.",
                    Options: consentOptions,
                    AllowCustom: false,
                    AllowDecline: true,
                    TimeoutMs: request.TimeoutMs,
                    Meta: promptMeta),
                operatorTarget.Id,
                ct);
        }
        catch (PromptValidationException ex)
        {
            return Results.Json(
                new { ok = false, error = ex.Message },
                statusCode: StatusCodes.Status400BadRequest);
        }

        using var registration = ct.Register(() =>
        {
            _ = prompts.CancelAsync(prompt.RequestId, "caller-disconnected");
        });

        var resolutionResult = await result;

        logger.LogInformation(
            "Consent {RequestId} for {Caller}: {Status} (operator {OperatorId}, extension {Extension}).",
            prompt.RequestId,
            caller,
            resolutionResult.Status,
            operatorTarget.Id,
            extension);

        if (resolutionResult.Status == "answered")
        {
            var selectedCase = resolutionResult.CaseId is int selectedCaseId
                ? cases.FirstOrDefault(x => x.Id == selectedCaseId)
                : null;

            if (resolutionResult.CaseId is not null && selectedCase is null)
            {
                logger.LogWarning(
                    "Consent {RequestId}: case {CaseId} was not offered to {Caller}; continuing without a case.",
                    prompt.RequestId,
                    resolutionResult.CaseId,
                    caller);
            }

            if (selectedCase is { AssignedOperatorId: null })
            {
                try
                {
                    var caseEntity = await db.Cases.SingleAsync(x => x.Id == selectedCase.Id, ct);
                    caseEntity.AssignedOperatorId = operatorTarget.Id;
                    if (caseEntity.Status == CaseStatus.New)
                    {
                        caseEntity.Status = CaseStatus.Assigned;
                    }
                    caseEntity.UpdatedAtUtc = DateTime.UtcNow;
                    await db.SaveChangesAsync(ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Could not assign case {CaseId} to operator {OperatorId}.",
                        selectedCase.Id, operatorTarget.Id);
                }
            }

            // The script is about to route the call. Record it locally and
            // track the operator's extension until it ends.
            var interactionId = Guid.NewGuid();
            var startedAt = DateTime.UtcNow;
            long? recordId = null;

            try
            {
                var record = new CallRecord
                {
                    CaseId = selectedCase?.Id,
                    InsuranceId = selectedCase?.InsuranceId ?? operatorTarget.InsuranceId,
                    OperatorId = operatorTarget.Id,
                    Direction = CallDirection.Inbound,
                    Status = CallLifecycle.Dialing,
                    Phone = caller,
                    Extension = extension,
                    StartedAtUtc = startedAt,
                    CreatedAtUtc = startedAt,
                    UpdatedAtUtc = startedAt
                };
                db.CallRecords.Add(record);
                await db.SaveChangesAsync(ct);
                recordId = record.Id;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Could not create the inbound call record.");
            }

            if (recordId is long savedRecordId)
            {
                inboundTracker.Start(
                    interactionId,
                    savedRecordId,
                    operatorTarget.Id,
                    extension,
                    caller,
                    selectedCase?.Id);
            }
            var view = new IncomingCallView(
                ParticipantId: 0,
                CallId: 0,
                Phone: caller,
                CallerName: selectedCase is null
                    ? caller
                    : $"{selectedCase.FirstName} {selectedCase.LastName}".Trim(),
                Did: ReadMetaString(request.Meta, "dn") ?? string.Empty,
                Status: "Ringing",
                AtUtc: DateTime.UtcNow,
                CaseId: selectedCase?.Id,
                ExternalRef: selectedCase?.ExternalRef,
                FirstName: selectedCase?.FirstName,
                LastName: selectedCase?.LastName,
                TaxCode: selectedCase?.TaxCode,
                OperatorId: operatorTarget.Id,
                OperatorName: operatorTarget.DisplayName,
                Extension: extension,
                Reason: "CONSENT",
                InteractionId: interactionId,
                RecordId: recordId);

            registry.Set(view);
            await realtime.SendToOperatorAsync(
                operatorTarget.Id,
                new { type = "incoming-call", call = view },
                ct);
        }

        return resolutionResult.Status switch
        {
            "answered" => Results.Json(new
            {
                ok = true,
                requestId = resolutionResult.RequestId,
                answer = resolutionResult.Answer,
                caseId = resolutionResult.CaseId,
                status = resolutionResult.Status,
                at = resolutionResult.At,
                latencyMs = resolutionResult.LatencyMs
            }),
            "declined" => Results.Json(
                new
                {
                    ok = false,
                    requestId = resolutionResult.RequestId,
                    status = resolutionResult.Status,
                    error = "L'operatore ha rifiutato la chiamata."
                },
                statusCode: StatusCodes.Status409Conflict),
            "timeout" => Results.Json(
                new
                {
                    ok = false,
                    requestId = resolutionResult.RequestId,
                    status = resolutionResult.Status,
                    error = "Nessuna risposta dall'operatore entro il tempo previsto."
                },
                statusCode: StatusCodes.Status408RequestTimeout),
            _ => Results.Json(
                new
                {
                    ok = false,
                    requestId = resolutionResult.RequestId,
                    status = resolutionResult.Status,
                    reason = resolutionResult.Reason,
                    error = "Richiesta annullata dal server."
                },
                statusCode: StatusCodes.Status503ServiceUnavailable)
        };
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
        var suffix = digits.Length > 10 ? digits[^10..] : digits;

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
        string caller)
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
        return authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
            && string.Equals(authorization[7..].Trim(), expected, StringComparison.Ordinal);
    }
}
