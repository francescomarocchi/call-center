using System.Text.Json;
using CallCenter.Core.Features.Prompts.Domain;
using CallCenter.Core.Features.Prompts.Infrastructure;
using CallCenter.Core.Features.Shared.Infrastructure.Realtime;
using CallCenter.Core.Features.Shared.Infrastructure.State;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CallCenter.Core.Tests;

public sealed class PromptManagerTests
{
    private sealed class RecordingHandler : IPromptCompletionHandler
    {
        public List<PromptCompletionContext> Contexts { get; } = [];

        public bool CanHandle(OperatorPrompt prompt) => true;

        public Task CompleteAsync(PromptCompletionContext context, CancellationToken ct)
        {
            Contexts.Add(context);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task A_prompt_is_resolved_by_the_first_answer()
    {
        var handler = new RecordingHandler();
        var manager = CreateManager(handler);
        var prompt = await manager.RequestAsync(
            Input(options: [new PromptOption("201", "201"), new PromptOption("202", "202")]),
            targetOperatorId: null,
            CancellationToken.None);

        Assert.Equal(new[] { "201", "202" }, prompt.Options.Select(x => x.Value));
        Assert.Single(await manager.GetPendingAsync());

        var answer = await manager.AnswerAsync(prompt.RequestId, "201");

        Assert.True(answer.Ok);
        Assert.Equal("201", answer.Answer);
        Assert.Empty(await manager.GetPendingAsync());
        var context = Assert.Single(handler.Contexts);
        Assert.Equal("answered", context.Resolution.Status);
        Assert.Equal("201", context.Resolution.Answer);
    }

    [Fact]
    public async Task A_selected_case_id_is_propagated_with_the_answer()
    {
        var handler = new RecordingHandler();
        var manager = CreateManager(handler);
        var prompt = await manager.RequestAsync(
            Input(options: [new PromptOption("201", "201")]),
            targetOperatorId: null,
            CancellationToken.None);

        Assert.True((await manager.AnswerAsync(prompt.RequestId, "201", caseId: 42)).Ok);
        Assert.Equal(42, Assert.Single(handler.Contexts).Resolution.CaseId);
    }

    [Fact]
    public async Task An_option_outside_the_list_is_rejected_without_closing_the_prompt()
    {
        var manager = CreateManager();
        var prompt = await manager.RequestAsync(
            Input(options: [new PromptOption("201", "201")]),
            targetOperatorId: null,
            CancellationToken.None);

        var invalid = await manager.AnswerAsync(prompt.RequestId, "999");

        Assert.False(invalid.Ok);
        Assert.Single(await manager.GetPendingAsync());

        Assert.True((await manager.AnswerAsync(prompt.RequestId, "201")).Ok);
        Assert.Empty(await manager.GetPendingAsync());
    }

    [Fact]
    public async Task A_custom_answer_is_accepted_only_when_allowCustom_is_true()
    {
        var manager = CreateManager();

        var rejected = await manager.RequestAsync(
            Input(options: [new PromptOption("201", "201")]),
            targetOperatorId: null,
            CancellationToken.None);

        Assert.False((await manager.AnswerAsync(rejected.RequestId, "Qualsiasi")).Ok);
        Assert.True(await manager.CancelAsync(rejected.RequestId, "test-cleanup"));

        var accepted = await manager.RequestAsync(
            Input(options: [], allowCustom: true),
            targetOperatorId: null,
            CancellationToken.None);

        Assert.True((await manager.AnswerAsync(accepted.RequestId, "Interno 201")).Ok);
    }

    [Fact]
    public async Task The_request_times_out_when_nobody_answers()
    {
        var manager = CreateManager(defaultTimeoutMs: 15);
        var prompt = await manager.RequestAsync(
            Input(options: [new PromptOption("201", "201")], timeoutMs: 10),
            targetOperatorId: null,
            CancellationToken.None);

        await Task.Delay(40);

        Assert.Empty(await manager.GetPendingAsync());
        Assert.Equal(1, await manager.ExpireOverdueAsync());
        Assert.Equal(0, await manager.ExpireOverdueAsync());
        Assert.False((await manager.AnswerAsync(prompt.RequestId, "201")).Ok);
    }

    [Fact]
    public async Task Only_the_first_answer_wins()
    {
        var manager = CreateManager();
        var prompt = await manager.RequestAsync(
            Input(options: [new PromptOption("201", "201"), new PromptOption("202", "202")]),
            targetOperatorId: null,
            CancellationToken.None);

        Assert.True((await manager.AnswerAsync(prompt.RequestId, "201")).Ok);
        Assert.False((await manager.AnswerAsync(prompt.RequestId, "202")).Ok);
        Assert.Empty(await manager.GetPendingAsync());
    }

    [Fact]
    public async Task A_single_request_can_be_cancelled_by_id()
    {
        var manager = CreateManager();
        var prompt = await manager.RequestAsync(
            Input(options: [new PromptOption("201", "201")]),
            targetOperatorId: null,
            CancellationToken.None);

        Assert.True(await manager.CancelAsync(prompt.RequestId, "caller-disconnected"));
        Assert.False(await manager.CancelAsync(prompt.RequestId, "again"));
        Assert.Empty(await manager.GetPendingAsync());
    }

    [Fact]
    public async Task A_decline_is_rejected_unless_the_prompt_allows_it()
    {
        var manager = CreateManager();

        var notAllowed = await manager.RequestAsync(
            Input(options: [new PromptOption("201", "201")]),
            targetOperatorId: null,
            CancellationToken.None);

        Assert.False((await manager.AnswerAsync(notAllowed.RequestId, "__decline__")).Ok);
        await manager.CancelAsync(notAllowed.RequestId, "test-cleanup");

        var allowed = await manager.RequestAsync(
            Input(options: [new PromptOption("201", "201")], allowDecline: true),
            targetOperatorId: null,
            CancellationToken.None);

        Assert.True((await manager.AnswerAsync(allowed.RequestId, "__decline__")).Ok);
        Assert.Empty(await manager.GetPendingAsync());
    }

    [Fact]
    public async Task A_prompt_without_options_requires_allowCustom()
    {
        var manager = CreateManager();

        await Assert.ThrowsAsync<PromptValidationException>(() =>
            manager.RequestAsync(Input(options: []), targetOperatorId: null, CancellationToken.None));
    }

    [Fact]
    public void Option_normalization_accepts_strings_and_objects_and_drops_duplicates()
    {
        using var document = JsonDocument.Parse("""
            [
              "201",
              { "value": "202", "label": "Ufficio" },
              { "value": "201", "label": "Duplicate" },
              "",
              null,
              { "label": "senza valore" }
            ]
            """);

        var options = PromptManager.NormalizeOptions(document.RootElement, maxOptions: 50);

        Assert.Equal(
            new[]
            {
                new PromptOption("201", "201"),
                new PromptOption("202", "Ufficio")
            },
            options);
    }

    private static PromptManager CreateManager(
        RecordingHandler? handler = null,
        int defaultTimeoutMs = 5_000) =>
        new(
            new InMemorySharedStateStore(),
            new RealtimeConnections(),
            handler is null ? [] : [handler],
            Options.Create(new PromptOptions
            {
                DefaultTimeoutMs = defaultTimeoutMs,
                MaxTimeoutMs = 10_000,
                MaxOptions = 50
            }),
            NullLogger<PromptManager>.Instance);

    private static PromptInput Input(
        IReadOnlyList<PromptOption> options,
        bool allowCustom = false,
        bool allowDecline = false,
        int? timeoutMs = null) =>
        new(
            Title: "Chiamata in ingresso",
            Question: "A quale interno?",
            Options: options,
            AllowCustom: allowCustom,
            AllowDecline: allowDecline,
            TimeoutMs: timeoutMs,
            Meta: null);
}
