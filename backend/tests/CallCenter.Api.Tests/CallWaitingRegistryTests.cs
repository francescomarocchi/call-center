using CallCenter.Api.Features.Telephony.Infrastructure;

namespace CallCenter.Api.Tests;

public sealed class CallWaitingRegistryTests
{
    [Fact]
    public void Finds_a_notice_by_phone_and_removes_it_only_for_its_operator()
    {
        var registry = new CallWaitingRegistry();
        var notice = Notice("waiting-1", "+393330000002", operatorId: 10);
        registry.Set(notice);

        Assert.Same(notice, registry.FindByPhone("+393330000002"));

        Assert.Null(registry.RemoveByPhone(20, "+393330000002"));
        Assert.NotNull(registry.RemoveByPhone(10, "+393330000002"));
        Assert.Null(registry.FindByPhone("+393330000002"));
    }

    private static CallWaitingView Notice(string id, string phone, int operatorId) =>
        new(
            Id: id,
            Phone: phone,
            CallerName: "Anna Rossi",
            CaseId: 2,
            ExternalRef: "AXA-2026-0102",
            FirstName: "Anna",
            LastName: "Rossi",
            TaxCode: null,
            CaseStatus: "InProgress",
            QueueDn: "805",
            HandledByExtension: null,
            HandledByName: null,
            OperatorId: operatorId,
            AtUtc: DateTime.UtcNow,
            HistoryId: "history-1");
}
