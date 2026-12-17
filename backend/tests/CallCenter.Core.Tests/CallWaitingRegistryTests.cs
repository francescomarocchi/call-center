using CallCenter.Core.Features.Shared.Infrastructure.State;
using CallCenter.Core.Features.Telephony.Infrastructure;

namespace CallCenter.Core.Tests;

public sealed class CallWaitingRegistryTests
{
    [Fact]
    public async Task Finds_a_notice_by_phone_and_removes_it_only_for_its_operator()
    {
        var registry = new CallWaitingRegistry(new InMemorySharedStateStore());
        var notice = Notice("waiting-1", "+393330000002", operatorId: 10);
        await registry.SetAsync(notice);

        Assert.Equal("waiting-1", (await registry.FindByPhoneAsync("+393330000002"))?.Id);

        Assert.Null(await registry.RemoveByPhoneAsync(20, "+393330000002"));
        Assert.Equal("waiting-1", (await registry.RemoveByPhoneAsync(10, "+393330000002"))?.Id);
        Assert.Null(await registry.FindByPhoneAsync("+393330000002"));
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
