using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using CallCenter.Api.Features.Auth.Domain;
using CallCenter.Api.Features.Calls.Domain;
using CallCenter.Api.Features.Cases.Domain;
using CallCenter.Api.Features.Shared.Domain;
using CallCenter.Api.Features.Shared.Infrastructure.Persistence;
using CallCenter.Api.Features.Telephony.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CallCenter.Api.Features.Calls.Infrastructure.Cdr;

/// <summary>
/// Periodic, idempotent CDR ingest. It is the only scheduled poll on the
/// post-call side: no live state, no per-second loops (live state comes from
/// <see cref="ActiveCallsMonitor"/>). Each run re-reads an overlapping window,
/// groups segments by <c>MainCallHistoryId</c> and updates the matching
/// <see cref="CallRecord"/>; it never invents records for arbitrary PBX traffic.
/// </summary>
public sealed class CdrIngestionService(
    ThreeCxTokenProvider tokens,
    IHttpClientFactory httpClientFactory,
    IOptions<TelephonyOptions> telephony,
    IOptions<CdrIngestionOptions> options,
    IServiceScopeFactory scopes,
    ILogger<CdrIngestionService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        if (!settings.Enabled)
        {
            logger.LogInformation("CDR ingestion is disabled.");
            return;
        }

        if (!telephony.Value.IsConfigured)
        {
            logger.LogWarning("CDR ingestion is enabled but telephony is not configured.");
            return;
        }

        var firstRun = true;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var lookback = firstRun
                    ? settings.InitialLookbackMinutes
                    : settings.LookbackMinutes;
                await IngestAsync(lookback, firstRun, stoppingToken);
                firstRun = false;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "CDR ingestion failed; retrying in {Seconds}s.", settings.IntervalSeconds);
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(settings.IntervalSeconds), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task IngestAsync(int lookbackMinutes, bool firstRun, CancellationToken ct)
    {
        var settings = options.Value;
        var to = DateTime.UtcNow;
        var from = to.AddMinutes(-Math.Max(AppLimits.MinimumLookbackMinutes, lookbackMinutes));

        var rows = await FetchAsync(from, to, settings, ct);
        if (rows.Count == 0)
        {
            logger.LogDebug("CDR ingest {From:o}..{To:o}: no rows.", from, to);
            return;
        }

        var groups = rows
            .GroupBy(x => x.MainCallHistoryId ?? x.CallHistoryId ?? x.CdrId)
            .ToList();

        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CallCenterDbContext>();
        var now = DateTime.UtcNow;
        var touchedCalls = 0;
        var skippedCalls = 0;

        foreach (var group in groups)
        {
            var segments = group.ToList();
            var summary = CdrMapping.Summarize(segments);
            var record = await FindRecordAsync(db, summary, ct);

            // Only reconcile calls that the BFF actually ingested. CDR must
            // never invent records for arbitrary PBX traffic.
            if (record is null)
            {
                skippedCalls++;
                continue;
            }

            ApplySummary(record, summary, now);
            await AttachCaseAndOperatorAsync(db, record, ct);

            // Save so a new record has an Id for its segments.
            await db.SaveChangesAsync(ct);

            var cdrIds = segments.Select(x => x.CdrId).ToList();
            var existingSegments = await db.CallSegments
                .Where(x => cdrIds.Contains(x.CdrId))
                .ToDictionaryAsync(x => x.CdrId, ct);

            foreach (var row in segments)
            {
                if (!existingSegments.TryGetValue(row.CdrId, out var segment))
                {
                    segment = new CallSegment
                    {
                        CdrId = row.CdrId,
                        CreatedAtUtc = now
                    };
                    db.CallSegments.Add(segment);
                }

                ApplySegment(segment, row, record.Id, now);
            }

            await db.SaveChangesAsync(ct);
            touchedCalls++;
        }

        logger.LogInformation(
            "CDR ingest {Mode} {From:o}..{To:o}: {Segments} segments, {Calls} matched BFF calls, {Skipped} skipped (not ingested).",
            firstRun ? "backfill" : "incremental",
            from,
            to,
            rows.Count,
            touchedCalls,
            skippedCalls);
    }

    private async Task<List<CdrRow>> FetchAsync(
        DateTime from,
        DateTime to,
        CdrIngestionOptions settings,
        CancellationToken ct)
    {
        var token = await tokens.GetAsync(forceRefresh: false, ct);
        var all = new List<CdrRow>();
        var refreshed = false;
        var pageSize = Math.Clamp(
            settings.PageSize,
            AppLimits.ListPageSizeMinimum,
            AppLimits.CdrPageSizeMaximum);

        for (var page = 0; page < settings.MaxPages; page++)
        {
            var skip = page * pageSize;
            var url =
                $"https://{telephony.Value.NormalizedHost}/xapi/v1/ReportCallLogData/" +
                $"Pbx.GetCallLogData(periodFrom={Utc(from)},periodTo={Utc(to)}," +
                "sourceType=0,sourceFilter='',destinationType=0,destinationFilter=''," +
                "callsType=0,callTimeFilterType=0," +
                "callTimeFilterFrom='00:00:00',callTimeFilterTo='23:59:59',hidePcalls=true)" +
                $"?$top={pageSize}&$skip={skip}";

            using var response = await SendAsync(url, token, ct);
            if (response.StatusCode == HttpStatusCode.Unauthorized && !refreshed)
            {
                logger.LogDebug("CDR report returned 401; refreshing the 3CX token and retrying once.");
                refreshed = true;
                all.Clear();
                token = await tokens.RefreshIfCurrentAsync(token, ct);
                page = -1;
                continue;
            }

            var body = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning(
                    "CDR report returned {Status}: {Body}",
                    (int)response.StatusCode,
                    body.Length > AppLimits.MaxErrorPreviewLength
                        ? body[..AppLimits.MaxErrorPreviewLength]
                        : body);
                return all;
            }

            using var document = JsonDocument.Parse(body);
            if (!document.RootElement.TryGetProperty("value", out var value)
                || value.ValueKind != JsonValueKind.Array)
            {
                return all;
            }

            var pageRows = value.EnumerateArray()
                .Select(ParseRow)
                .OfType<CdrRow>()
                .ToList();

            all.AddRange(pageRows);
            if (pageRows.Count < pageSize)
            {
                break;
            }
        }

        return all;
    }

    private async Task<HttpResponseMessage> SendAsync(
        string url,
        string token,
        CancellationToken ct)
    {
        using var client = httpClientFactory.CreateClient("threecx");
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return await client.SendAsync(request, ct);
    }

    private static CdrRow? ParseRow(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var cdrId = ReadString(item, "CdrId");
        var start = ReadDate(item, "StartTime");
        if (string.IsNullOrWhiteSpace(cdrId) || start is null)
        {
            return null;
        }

        return new CdrRow(
            cdrId,
            ReadString(item, "MainCallHistoryId"),
            ReadString(item, "CallHistoryId"),
            ReadInt(item, "SegmentId"),
            ReadString(item, "CallType"),
            ReadString(item, "Direction"),
            ReadString(item, "Status"),
            ReadBool(item, "Answered"),
            ReadString(item, "SourceDn"),
            ReadString(item, "DestinationDn"),
            ReadString(item, "SourceCallerId"),
            ReadString(item, "DestinationCallerId"),
            start.Value,
            CdrMapping.ParseDurationSeconds(ReadString(item, "RingingDuration")),
            CdrMapping.ParseDurationSeconds(ReadString(item, "TalkingDuration")),
            ReadString(item, "Reason"),
            ReadInt(item, "ActionType"),
            item.GetRawText());
    }

    private static async Task<CallRecord?> FindRecordAsync(
        CallCenterDbContext db,
        CdrCallSummary summary,
        CancellationToken ct)
    {
        var record = await db.CallRecords
            .Include(x => x.Segments)
            .FirstOrDefaultAsync(x => x.ThreeCxHistoryId == summary.HistoryId, ct);

        if (record is not null || summary.ThreeCxCallId is not long callId)
        {
            return record;
        }

        var windowStart = summary.StartedAtUtc.AddHours(-2);
        var windowEnd = summary.StartedAtUtc.AddHours(2);

        record = await db.CallRecords
            .Include(x => x.Segments)
            .Where(x => x.ThreeCxCallId == callId
                && x.ThreeCxHistoryId == null
                && x.StartedAtUtc >= windowStart
                && x.StartedAtUtc <= windowEnd)
            .OrderByDescending(x => x.UpdatedAtUtc)
            .FirstOrDefaultAsync(ct);

        if (record is not null || string.IsNullOrWhiteSpace(summary.Phone))
        {
            return record;
        }

        // Last fallback: a live record created before CDR was available and
        // without a numeric call id. Keep the window tight to avoid merging
        // concurrent calls from the same number.
        var phoneWindowStart = summary.StartedAtUtc.AddMinutes(-3);
        var phoneWindowEnd = summary.StartedAtUtc.AddMinutes(3);

        return await db.CallRecords
            .Include(x => x.Segments)
            .Where(x => x.Phone == summary.Phone
                && x.Direction == summary.Direction
                && x.ThreeCxHistoryId == null
                && x.StartedAtUtc >= phoneWindowStart
                && x.StartedAtUtc <= phoneWindowEnd)
            .OrderByDescending(x => x.UpdatedAtUtc)
            .FirstOrDefaultAsync(ct);
    }

    private static void ApplySummary(CallRecord record, CdrCallSummary summary, DateTime now)
    {
        // A failed makecall can leave only the internal "MakeCall -> agent"
        // leg. That leg must not turn the outbound ledger row into an inbound
        // call with phone "MakeCall".
        var keepOutboundIdentity = record.Direction == CallDirection.Outbound
            && summary.Direction == CallDirection.Inbound;

        if (!keepOutboundIdentity)
        {
            record.Direction = summary.Direction;
            if (!string.IsNullOrWhiteSpace(summary.Phone))
            {
                record.Phone = summary.Phone;
            }
        }

        record.Status = summary.Disposition == CallDisposition.Failed
            ? CallLifecycle.Failed
            : CallLifecycle.Ended;

        if (!string.IsNullOrWhiteSpace(summary.Extension))
        {
            record.Extension = summary.Extension;
        }

        if (record.StartedAtUtc == default || summary.StartedAtUtc < record.StartedAtUtc)
        {
            record.StartedAtUtc = summary.StartedAtUtc;
        }

        if (summary.AnsweredAtUtc is not null
            && (record.AnsweredAtUtc is null || summary.AnsweredAtUtc < record.AnsweredAtUtc))
        {
            record.AnsweredAtUtc = summary.AnsweredAtUtc;
        }

        if (record.EndedAtUtc is null || summary.EndedAtUtc > record.EndedAtUtc)
        {
            record.EndedAtUtc = summary.EndedAtUtc;
        }

        record.DurationSeconds = summary.TalkSeconds;
        record.Disposition = summary.Disposition;
        record.QueueDn = summary.QueueDn;
        record.QueueWaitSeconds = summary.QueueWaitSeconds;
        record.RingSeconds = summary.RingSeconds;
        record.TalkSeconds = summary.TalkSeconds;
        record.TerminationReason = summary.TerminationReason;
        record.ReconciledAtUtc = now;
        record.ThreeCxHistoryId = summary.HistoryId;
        record.ThreeCxCallId ??= summary.ThreeCxCallId;
        record.UpdatedAtUtc = now;
    }

    private static void ApplySegment(CallSegment segment, CdrRow row, long recordId, DateTime now)
    {
        segment.CallRecordId = recordId;
        segment.MainCallHistoryId = row.MainCallHistoryId;
        segment.CallHistoryId = row.CallHistoryId;
        segment.SegmentId = row.SegmentId;
        segment.CallType = row.CallType;
        segment.Direction = row.Direction;
        segment.Status = row.Status;
        segment.Answered = row.Answered;
        segment.SourceDn = row.SourceDn;
        segment.DestinationDn = row.DestinationDn;
        segment.SourceCallerId = row.SourceCallerId;
        segment.DestinationCallerId = row.DestinationCallerId;
        segment.StartedAtUtc = row.StartedAtUtc;
        segment.RingingSeconds = row.RingingSeconds;
        segment.TalkingSeconds = row.TalkingSeconds;
        segment.Reason = row.Reason;
        segment.ActionType = row.ActionType;
        segment.RawJson = row.RawJson;
        segment.UpdatedAtUtc = now;
    }

    private static async Task AttachCaseAndOperatorAsync(
        CallCenterDbContext db,
        CallRecord record,
        CancellationToken ct)
    {
        if (record.CaseId is null)
        {
            var caseRow = await MatchCaseAsync(db, record.Phone, ct);
            if (caseRow is not null)
            {
                record.CaseId = caseRow.Id;
                record.InsuranceId ??= caseRow.InsuranceId;
            }
        }

        if (record.OperatorId is null && !string.IsNullOrWhiteSpace(record.Extension))
        {
            var op = await MatchOperatorAsync(db, record.Extension, ct);
            if (op is not null)
            {
                record.OperatorId = op.Id;
                record.InsuranceId ??= op.InsuranceId;
            }
        }
    }

    private static async Task<CaseFile?> MatchCaseAsync(
        CallCenterDbContext db,
        string? phone,
        CancellationToken ct)
    {
        var digits = Digits(phone);
        if (digits.Length < 6)
        {
            return null;
        }

        var suffix = digits.Length > 10 ? digits[^10..] : digits;
        var candidates = await db.Cases
            .AsNoTracking()
            .Where(c => c.Status != CaseStatus.Closed
                && EF.Functions.Like(c.Phone, $"%{suffix}"))
            .ToListAsync(ct);

        var matches = candidates
            .Where(c => Digits(c.Phone).EndsWith(suffix, StringComparison.Ordinal))
            .ToList();

        // Ambiguous calls stay unlinked for manual attachment.
        return matches.Count == 1 ? matches[0] : null;
    }

    private static async Task<Operator?> MatchOperatorAsync(
        CallCenterDbContext db,
        string extension,
        CancellationToken ct) =>
        await db.OperatorExtensions
            .AsNoTracking()
            .Where(x => x.ValidToUtc == null
                && x.Extension == extension
                && x.Operator != null
                && x.Operator.IsActive)
            .Select(x => x.Operator)
            .FirstOrDefaultAsync(ct);

    private static string Digits(string? value) =>
        new((value ?? string.Empty).Where(char.IsDigit).ToArray());

    private static string Utc(DateTime value) =>
        value.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);

    private static string? ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static int? ReadInt(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.TryGetInt32(out var number)
            ? number
            : null;

    private static bool ReadBool(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.True;

    private static DateTime? ReadDate(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String
        && DateTime.TryParse(
            value.GetString(),
            CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal,
            out var date)
            ? date
            : null;
}
