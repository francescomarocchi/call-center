using System.Text.Json;
using CallCenter.Contracts.Realtime;
using CallCenter.Core.Features.Prompts;
using CallCenter.Core.Features.Prompts.Domain;
using CallCenter.Core.Features.Prompts.Infrastructure;
using CallCenter.Core.Features.Shared.Infrastructure.Realtime;
using CallCenter.Core.Features.Shared.Infrastructure.State;
using CallCenter.Core.Features.Telephony.Infrastructure;
using CallCenter.Realtime;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CallCenter.Core.Tests;

public sealed class RealtimeSplitTests
{
    private sealed class RecordingPublisher : IRealtimePublisher
    {
        public List<(int OperatorId, object Payload)> ToOperator { get; } = [];
        public List<object> Broadcasts { get; } = [];

        public Task SendToOperatorAsync(int operatorId, object payload, CancellationToken ct)
        {
            ToOperator.Add((operatorId, payload));
            return Task.CompletedTask;
        }

        public Task BroadcastAsync(object payload, CancellationToken ct)
        {
            Broadcasts.Add(payload);
            return Task.CompletedTask;
        }
    }

    private static readonly PromptOptions PromptOptions = new()
    {
        DefaultTimeoutMs = 2_000,
        MaxTimeoutMs = 5_000,
        MaxOptions = 50
    };

    [Fact]
    public async Task Dismiss_call_waiting_command_removes_notice_and_publishes_event()
    {
        var store = new InMemorySharedStateStore();
        var callWaiting = new CallWaitingRegistry(store);
        await callWaiting.SetAsync(new CallWaitingView(
            "notice-1",
            "+393331112222",
            "Mario Rossi",
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            "202",
            "Domenico",
            7,
            DateTime.UtcNow,
            null));
        var publisher = new RecordingPublisher();
        var commands = new OperatorRealtimeCommands(
            new IncomingCallRegistry(store),
            callWaiting,
            publisher);
        var handler = new RealtimeCommandHandler(
            commands,
            new PromptManager(
                store,
                publisher,
                Array.Empty<IPromptCompletionHandler>(),
                Options.Create(PromptOptions),
                NullLogger<PromptManager>.Instance));

        using var document = JsonDocument.Parse("""{"type":"dismiss-call-waiting","id":"notice-1"}""");
        var result = await handler.HandleAsync(7, document.RootElement, CancellationToken.None);

        Assert.Null(result.DirectResponse);
        Assert.Empty(await callWaiting.ForAsync(7));
        var sent = Assert.Single(publisher.ToOperator);
        Assert.Equal(7, sent.OperatorId);
        var payload = JsonSerializer.Serialize(sent.Payload, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        using var payloadDocument = JsonDocument.Parse(payload);
        Assert.Equal(RealtimeMessageTypes.CallWaitingClosed, payloadDocument.RootElement.GetProperty("type").GetString());
        Assert.Equal("notice-1", payloadDocument.RootElement.GetProperty("id").GetString());
    }

    [Fact]
    public async Task Answer_prompt_endpoint_and_legacy_socket_command_both_resolve_the_prompt()
    {
        var publisher = new RecordingPublisher();
        var store = new InMemorySharedStateStore();
        var prompts = new PromptManager(
            store,
            publisher,
            Array.Empty<IPromptCompletionHandler>(),
            Options.Create(PromptOptions),
            NullLogger<PromptManager>.Instance);
        var first = await prompts.RequestAsync(
            new PromptInput(
                Title: "Select case",
                Question: "Which case?",
                Options: [new PromptOption("201", "201"), new PromptOption("202", "202")],
                AllowCustom: false,
                AllowDecline: true,
                TimeoutMs: 200,
                Meta: null),
            targetOperatorId: 7,
            CancellationToken.None);

        var restResult = await AnswerPrompt.Handle(
            first.RequestId,
            new AnswerPromptRequest("201", 42),
            prompts,
            CancellationToken.None);

        var ok = Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.Ok<AnswerPromptResponse>>(restResult);
        var response = Assert.IsType<AnswerPromptResponse>(ok.Value);
        Assert.True(response.Ok);
        Assert.Equal("201", response.Answer);
        Assert.Empty(await prompts.GetPendingAsync());

        var second = await prompts.RequestAsync(
            new PromptInput(
                Title: "Select case",
                Question: "Which case?",
                Options: [new PromptOption("201", "201")],
                AllowCustom: false,
                AllowDecline: true,
                TimeoutMs: 200,
                Meta: null),
            targetOperatorId: 7,
            CancellationToken.None);

        var commands = new OperatorRealtimeCommands(
            new IncomingCallRegistry(store),
            new CallWaitingRegistry(store),
            publisher);
        var handler = new RealtimeCommandHandler(commands, prompts);
        using var document = JsonDocument.Parse(
            $$"""{"type":"operator-prompt-answer","requestId":"{{second.RequestId}}","value":"201"}""");
        var legacy = await handler.HandleAsync(7, document.RootElement, CancellationToken.None);

        Assert.NotNull(legacy.DirectResponse);
        Assert.Empty(await prompts.GetPendingAsync());
        var direct = JsonSerializer.Serialize(legacy.DirectResponse, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        using var directDocument = JsonDocument.Parse(direct);
        Assert.Equal(RealtimeMessageTypes.OperatorPromptResult, directDocument.RootElement.GetProperty("type").GetString());
        Assert.True(directDocument.RootElement.GetProperty("ok").GetBoolean());
    }
}
