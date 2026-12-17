using CallCenter.Core.Features.Calls.Domain;
using CallCenter.Core.Features.Calls.Infrastructure.Cdr;

namespace CallCenter.Core.Tests;

public sealed class CdrMappingTests
{
    private const string Chid = "00000000-01dd-78f5-0d94-172000000001";

    [Fact]
    public void Parses_the_numeric_call_id_from_the_history_uuid()
    {
        Assert.Equal(1, CdrMapping.ParseHistoryTail(Chid));
        Assert.Null(CdrMapping.ParseHistoryTail("a11daa6b00010000_12"));
        Assert.Null(CdrMapping.ParseHistoryTail(null));
    }

    [Theory]
    [InlineData("PT6.969045S", 7)]
    [InlineData("PT0.062841S", 0)]
    [InlineData("PT1M", 60)]
    [InlineData("", 0)]
    public void Parses_iso_durations(string value, int expected)
    {
        Assert.Equal(expected, CdrMapping.ParseDurationSeconds(value));
    }

    [Fact]
    public void Busy_operator_forwarded_to_voicemail_is_voicemail()
    {
        var rows = new[]
        {
            Row("a", "System", "Inbound", "Answered", answered: true, ringing: 0, talking: 7,
                reason: "Inbound: +393466932939:a21routing → Call Script was replaced by Voicemail Box (201)"),
            Row("b", "Extension", "Inbound", "Unanswered", answered: false, ringing: 6, talking: 0,
                reason: "Francesco Marocchi (201) → Busy, call forwarded to Voicemail Box (201)"),
            Row("c", "System", "Inbound", "Answered", answered: true, ringing: 0, talking: 7,
                reason: "Ended by +393466932939:a21routing")
        };

        var summary = CdrMapping.Summarize(rows);

        Assert.Equal(Chid, summary.HistoryId);
        Assert.Equal(1, summary.ThreeCxCallId);
        Assert.Equal(CallDisposition.Voicemail, summary.Disposition);
        Assert.Equal(0, summary.TalkSeconds);
        Assert.Equal(6, summary.RingSeconds);
        Assert.Equal("+393466932939", summary.Phone);
        Assert.Equal("201", summary.Extension);
    }

    [Fact]
    public void Answered_extension_produces_talk_time_and_answered_disposition()
    {
        var rows = new[]
        {
            Row("a", "Extension", "Inbound", "Answered", answered: true, ringing: 4, talking: 31,
                reason: "Ended by Francesco Marocchi (201)")
        };

        var summary = CdrMapping.Summarize(rows);

        Assert.Equal(CallDisposition.Answered, summary.Disposition);
        Assert.Equal(4, summary.RingSeconds);
        Assert.Equal(31, summary.TalkSeconds);
        Assert.NotNull(summary.AnsweredAtUtc);
    }

    [Fact]
    public void Queue_call_abandoned_by_the_caller_is_abandoned()
    {
        var rows = new[]
        {
            Row("a", "Queue", "Inbound Queue", "Unanswered", answered: true, ringing: 0, talking: 42,
                reason: "Ended by +393466932939:a21routing")
        };

        var summary = CdrMapping.Summarize(rows);

        Assert.Equal(CallDisposition.Abandoned, summary.Disposition);
        Assert.Equal(42, summary.QueueWaitSeconds);
        Assert.Equal(0, summary.TalkSeconds);
    }

    [Fact]
    public void Voice_agent_is_treated_as_answered()
    {
        var rows = new[]
        {
            Row("a", "System", "Inbound", "Answered", answered: true, ringing: 0, talking: 4,
                reason: "Call Script (a21routing) was replaced by Voice Agent")
        };

        Assert.Equal(CallDisposition.Answered, CdrMapping.Summarize(rows).Disposition);
    }

    [Fact]
    public void Caller_ending_on_the_route_point_is_abandoned()
    {
        var rows = new[]
        {
            Row("a", "System", "Inbound", "Answered", answered: true, ringing: 0, talking: 0,
                reason: "Ended by +393466932939:a21routing")
        };

        Assert.Equal(CallDisposition.Abandoned, CdrMapping.Summarize(rows).Disposition);
    }

    [Fact]
    public void External_leg_reported_as_internal_is_still_outbound()
    {
        var rows = new[]
        {
            new CdrRow(
                "a",
                Chid,
                Chid,
                SegmentId: 1,
                CallType: "External",
                Direction: "Internal",
                Status: "Unanswered",
                Answered: false,
                SourceDn: "201",
                DestinationDn: "+393466932939",
                SourceCallerId: "201",
                DestinationCallerId: "+393466932939",
                StartedAtUtc: new DateTime(2026, 11, 20, 14, 49, 52, DateTimeKind.Utc),
                RingingSeconds: 8,
                TalkingSeconds: 0,
                Reason: "Francesco Marocchi (201) → Declined",
                ActionType: 1,
                RawJson: "{}")
        };

        var summary = CdrMapping.Summarize(rows);

        Assert.Equal(CallDirection.Outbound, summary.Direction);
        Assert.Equal("+393466932939", summary.Phone);
        Assert.Equal("201", summary.Extension);
        Assert.Equal(8, summary.RingSeconds);
        Assert.Equal(CallDisposition.Rejected, summary.Disposition);
    }

    [Fact]
    public void Unanswered_outbound_call_is_missed_not_abandoned()
    {
        var rows = new[]
        {
            new CdrRow(
                "a",
                Chid,
                Chid,
                SegmentId: 1,
                CallType: "External",
                Direction: "Outbound",
                Status: "Unanswered",
                Answered: false,
                SourceDn: "201",
                DestinationDn: "10000",
                SourceCallerId: "201",
                DestinationCallerId: "3466932939",
                StartedAtUtc: new DateTime(2026, 11, 20, 14, 50, 29, DateTimeKind.Utc),
                RingingSeconds: 7,
                TalkingSeconds: 0,
                Reason: "Dialed: (3466932939) → Ended by Francesco Marocchi (201)",
                ActionType: 1,
                RawJson: "{}")
        };

        var summary = CdrMapping.Summarize(rows);

        Assert.Equal(CallDirection.Outbound, summary.Direction);
        Assert.Equal("3466932939", summary.Phone);
        Assert.Equal(7, summary.RingSeconds);
        Assert.Equal(CallDisposition.Missed, summary.Disposition);
    }

    [Fact]
    public void Declined_outbound_call_is_rejected()
    {
        var rows = new[]
        {
            Row("a", "External", "Outbound", "Unanswered", answered: false, ringing: 7, talking: 0,
                reason: "Dialed: (3466932939) → Declined")
        };

        var summary = CdrMapping.Summarize(rows);

        Assert.Equal(CallDirection.Outbound, summary.Direction);
        Assert.Equal(CallDisposition.Rejected, summary.Disposition);
        Assert.Equal("3466932939", summary.Phone);
    }

    private static CdrRow Row(
        string cdrId,
        string callType,
        string direction,
        string status,
        bool answered,
        int ringing,
        int talking,
        string reason) =>
        new(
            cdrId,
            Chid,
            Chid,
            SegmentId: 1,
            CallType: callType,
            Direction: direction,
            Status: status,
            Answered: answered,
            SourceDn: "10000",
            DestinationDn: callType == "Extension" ? "201" : "805",
            SourceCallerId: "+393466932939",
            DestinationCallerId: direction == "Outbound" ? "3466932939" : null,
            StartedAtUtc: new DateTime(2026, 11, 20, 13, 42, 58, DateTimeKind.Utc),
            RingingSeconds: ringing,
            TalkingSeconds: talking,
            Reason: reason,
            ActionType: 1,
            RawJson: "{}");
}
