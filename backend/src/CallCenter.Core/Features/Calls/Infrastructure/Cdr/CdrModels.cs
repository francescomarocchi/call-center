using System.Globalization;
using System.Xml;
using CallCenter.Core.Features.Calls.Domain;

namespace CallCenter.Core.Features.Calls.Infrastructure.Cdr;

/// <summary>One row from <c>ReportCallLogData</c> / <c>cdr_output</c>.</summary>
public sealed record CdrRow(
    string CdrId,
    string? MainCallHistoryId,
    string? CallHistoryId,
    int? SegmentId,
    string? CallType,
    string? Direction,
    string? Status,
    bool Answered,
    string? SourceDn,
    string? DestinationDn,
    string? SourceCallerId,
    string? DestinationCallerId,
    DateTime StartedAtUtc,
    int RingingSeconds,
    int TalkingSeconds,
    string? Reason,
    int? ActionType,
    string RawJson)
{
    public DateTime EndedAtUtc => StartedAtUtc.AddSeconds(RingingSeconds + TalkingSeconds);
}

/// <summary>Aggregated, UI-ready summary of all CDR segments of one logical call.</summary>
public sealed record CdrCallSummary(
    string HistoryId,
    long? ThreeCxCallId,
    CallDirection Direction,
    string Phone,
    string Extension,
    string? QueueDn,
    int QueueWaitSeconds,
    int RingSeconds,
    int TalkSeconds,
    DateTime StartedAtUtc,
    DateTime? AnsweredAtUtc,
    DateTime EndedAtUtc,
    CallDisposition Disposition,
    string? TerminationReason);

public static class CdrMapping
{
    /// <summary>
    /// Last 8 hex digits of the history UUID. This is the numeric call id used
    /// by ActiveCalls/Call Control (verified against real CDR rows).
    /// </summary>
    public static long? ParseHistoryTail(string? historyId)
    {
        if (string.IsNullOrWhiteSpace(historyId))
        {
            return null;
        }

        var value = historyId.Trim();
        if (value.Length < 8)
        {
            return null;
        }

        var tail = value[^8..];
        return long.TryParse(tail, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var id)
            ? id
            : null;
    }

    /// <summary>Parses an ISO-8601 duration such as <c>PT6.969045S</c>.</summary>
    public static int ParseDurationSeconds(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return 0;
        }

        try
        {
            return (int)Math.Round(XmlConvert.ToTimeSpan(value).TotalSeconds);
        }
        catch (FormatException)
        {
            return 0;
        }
    }

    public static CdrCallSummary Summarize(IReadOnlyList<CdrRow> rows)
    {
        if (rows.Count == 0)
        {
            throw new ArgumentException("At least one CDR row is required.", nameof(rows));
        }

        var historyId =
            rows.Select(x => x.MainCallHistoryId).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x))
            ?? rows.Select(x => x.CallHistoryId).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x))
            ?? rows[0].CdrId;

        // ReportCallLogData sometimes reports an extension-to-external call as
        // Direction=Internal. The External call type is the reliable marker.
        var outbound = rows.Any(x =>
                x.Direction?.StartsWith("Outbound", StringComparison.OrdinalIgnoreCase) == true)
            || rows.Any(x =>
                string.Equals(x.CallType, "External", StringComparison.OrdinalIgnoreCase));
        var direction = outbound ? CallDirection.Outbound : CallDirection.Inbound;

        var phone = outbound
            ? FirstNonEmpty(rows.Select(x => x.DestinationCallerId))
                ?? FirstNonEmpty(rows.Select(x => x.DestinationDn))
                ?? string.Empty
            : FirstNonEmpty(rows.Select(x => x.SourceCallerId))
                ?? FirstNonEmpty(rows.Select(x => x.SourceDn))
                ?? string.Empty;

        var extensionRows = rows
            .Where(x => string.Equals(x.CallType, "Extension", StringComparison.OrdinalIgnoreCase))
            .ToList();

        var answeredExtension = extensionRows
            .FirstOrDefault(x => x.Answered && x.TalkingSeconds > 0);
        var extensionRow = answeredExtension ?? extensionRows.FirstOrDefault();

        var extension = extensionRow is null
            ? string.Empty
            : outbound
                ? extensionRow.SourceDn ?? string.Empty
                : extensionRow.DestinationDn ?? string.Empty;

        if (string.IsNullOrWhiteSpace(extension) && outbound)
        {
            // Outbound external legs carry the agent extension on SourceDn.
            extension = rows
                .Where(x => string.Equals(x.CallType, "External", StringComparison.OrdinalIgnoreCase))
                .Select(x => x.SourceDn)
                .FirstOrDefault(x => !string.IsNullOrWhiteSpace(x))
                ?? string.Empty;
        }

        var queueRows = rows
            .Where(x => string.Equals(x.CallType, "Queue", StringComparison.OrdinalIgnoreCase)
                || x.Direction?.StartsWith("Inbound Queue", StringComparison.OrdinalIgnoreCase) == true)
            .ToList();

        var queueDn = queueRows
            .Select(x => x.DestinationDn)
            .FirstOrDefault(x => !string.IsNullOrWhiteSpace(x));

        var queueWait = queueRows.Sum(x => x.RingingSeconds + x.TalkingSeconds);
        var ringRows = outbound
            ? rows.Where(x =>
                string.Equals(x.CallType, "External", StringComparison.OrdinalIgnoreCase)
                || string.Equals(x.CallType, "Extension", StringComparison.OrdinalIgnoreCase))
            : extensionRows;
        var ring = ringRows.Any()
            ? ringRows.Max(x => x.RingingSeconds)
            : 0;

        var agentTalk = extensionRows
            .Where(x => x.Answered)
            .Sum(x => x.TalkingSeconds);
        var externalTalk = rows
            .Where(x => string.Equals(x.CallType, "External", StringComparison.OrdinalIgnoreCase)
                && x.Answered)
            .Sum(x => x.TalkingSeconds);
        var talk = agentTalk > 0 ? agentTalk : externalTalk;

        var startedAt = rows.Min(x => x.StartedAtUtc);
        var endedAt = rows.Max(x => x.EndedAtUtc);
        var answeredRow = rows
            .Where(x => x.Answered
                && x.TalkingSeconds > 0
                && (string.Equals(x.CallType, "Extension", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(x.CallType, "External", StringComparison.OrdinalIgnoreCase)))
            .OrderBy(x => x.StartedAtUtc)
            .FirstOrDefault();
        var answeredAt = answeredRow?.StartedAtUtc.AddSeconds(answeredRow.RingingSeconds);

        var reasons = rows
            .Select(x => x.Reason)
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x!.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var reasonText = string.Join(" | ", reasons);
        var disposition = Classify(rows, outbound, extensionRows, queueRows, reasonText);

        if (reasonText.Length > 500)
        {
            reasonText = reasonText[..500];
        }

        return new CdrCallSummary(
            historyId,
            ParseHistoryTail(historyId),
            direction,
            phone,
            extension,
            queueDn,
            Math.Max(0, queueWait),
            Math.Max(0, ring),
            Math.Max(0, talk),
            startedAt,
            answeredAt,
            endedAt,
            disposition,
            string.IsNullOrWhiteSpace(reasonText) ? null : reasonText);
    }

    private static CallDisposition Classify(
        IReadOnlyList<CdrRow> rows,
        bool outbound,
        IReadOnlyList<CdrRow> extensionRows,
        IReadOnlyList<CdrRow> queueRows,
        string reasonText)
    {
        if (Contains(reasonText, "voice agent"))
        {
            return CallDisposition.Answered;
        }

        var answered = extensionRows.Any(x => x.Answered && x.TalkingSeconds > 0)
            || rows.Any(x => string.Equals(x.CallType, "External", StringComparison.OrdinalIgnoreCase)
                && x.Answered
                && x.TalkingSeconds > 0);
        if (answered)
        {
            return CallDisposition.Answered;
        }

        if (Contains(reasonText, "declined"))
        {
            return CallDisposition.Rejected;
        }

        // A busy/redirected agent leg that is then forwarded to voicemail is
        // a voicemail outcome, not a plain busy call. The termination reason
        // still keeps the full "busy -> voicemail" chain.
        if (Contains(reasonText, "voicemail"))
        {
            return CallDisposition.Voicemail;
        }

        if (Contains(reasonText, "busy"))
        {
            return CallDisposition.Busy;
        }

        if (Contains(reasonText, "no answer") || Contains(reasonText, "timeout"))
        {
            return CallDisposition.Missed;
        }

        // Caller hung up before any extension answered, either in a queue or
        // still on the script/route point. Outbound calls are never
        // "abandoned"; an unanswered outbound call is a missed attempt.
        if (!outbound
            && extensionRows.Count == 0
            && Contains(reasonText, "ended by"))
        {
            return CallDisposition.Abandoned;
        }

        if (Contains(reasonText, "failed")
            || Contains(reasonText, "no route")
            || Contains(reasonText, "not found"))
        {
            return CallDisposition.Failed;
        }

        return outbound ? CallDisposition.Missed : CallDisposition.Unknown;
    }

    private static bool Contains(string value, string needle) =>
        value.Contains(needle, StringComparison.OrdinalIgnoreCase);

    private static string? FirstNonEmpty(IEnumerable<string?> values) =>
        values.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x))?.Trim();
}
