using System.Text.Json;
using CallCenter.Api.Features.Prompts.Domain;
using CallCenter.Api.Features.Prompts.Infrastructure;
using CallCenter.Api.Features.Shared.Infrastructure.Realtime;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CallCenter.Api.Tests;

public sealed class PromptManagerTests
{
    [Fact]
    public async Task A_prompt_is_resolved_by_the_first_answer()
    {
        var manager = CreateManager();
        var (prompt, result) = await manager.RequestAsync(
            Input(options: [new PromptOption("201", "201"), new PromptOption("202", "202")]),
            targetOperatorId: null,
            CancellationToken.None);

        Assert.Equal(new[] { "201", "202" }, prompt.Options.Select(x => x.Value));
        Assert.Single(manager.GetPending());

        var answer = await manager.AnswerAsync(prompt.RequestId, "201");

        Assert.True(answer.Ok);
        Assert.Equal("201", answer.Answer);
        Assert.Empty(manager.GetPending());

        var resolution = await result.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal("answered", resolution.Status);
        Assert.Equal("201", resolution.Answer);
    }

    [Fact]
    public async Task A_selected_case_id_is_propagated_with_the_answer()
    {
        var manager = CreateManager();
        var (prompt, result) = await manager.RequestAsync(
            Input(options: [new PromptOption("201", "201")]),
            targetOperatorId: null,
            CancellationToken.None);

        Assert.True((await manager.AnswerAsync(prompt.RequestId, "201", caseId: 42)).Ok);

        var resolution = await result.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(42, resolution.CaseId);
    }

    [Fact]
    public async Task An_option_outside_the_list_is_rejected_without_closing_the_prompt()
    {
        var manager = CreateManager();
        var (prompt, result) = await manager.RequestAsync(
            Input(options: [new PromptOption("201", "201")]),
            targetOperatorId: null,
            CancellationToken.None);

        var invalid = await manager.AnswerAsync(prompt.RequestId, "999");

        Assert.False(invalid.Ok);
        Assert.Single(manager.GetPending());

        Assert.True((await manager.AnswerAsync(prompt.RequestId, "201")).Ok);
        await result.WaitAsync(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task A_custom_answer_is_accepted_only_when_allowCustom_is_true()
    {
        var manager = CreateManager();

        var (rejected, rejectedResult) = await manager.RequestAsync(
            Input(options: [new PromptOption("201", "201")]),
            targetOperatorId: null,
            CancellationToken.None);

        Assert.False((await manager.AnswerAsync(rejected.RequestId, "Qualsiasi")).Ok);
        await manager.CancelAsync(rejected.RequestId, "test-cleanup");
        await rejectedResult.WaitAsync(TimeSpan.FromSeconds(2));

        var (accepted, acceptedResult) = await manager.RequestAsync(
            Input(options: [], allowCustom: true),
            targetOperatorId: null,
            CancellationToken.None);

        Assert.True((await manager.AnswerAsync(accepted.RequestId, "Interno 201")).Ok);
        await acceptedResult.WaitAsync(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task The_request_times_out_when_nobody_answers()
    {
        var manager = CreateManager(defaultTimeoutMs: 15);
        var (prompt, result) = await manager.RequestAsync(
            Input(options: [new PromptOption("201", "201")], timeoutMs: 10),
            targetOperatorId: null,
            CancellationToken.None);

        var resolution = await result.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal("timeout", resolution.Status);
        Assert.Equal(prompt.RequestId, resolution.RequestId);
        Assert.Empty(manager.GetPending());
    }

    [Fact]
    public async Task Only_the_first_answer_wins()
    {
        var manager = CreateManager();
        var (prompt, result) = await manager.RequestAsync(
            Input(options: [new PromptOption("201", "201"), new PromptOption("202", "202")]),
            targetOperatorId: null,
            CancellationToken.None);

        Assert.True((await manager.AnswerAsync(prompt.RequestId, "201")).Ok);
        Assert.False((await manager.AnswerAsync(prompt.RequestId, "202")).Ok);

        var resolution = await result.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal("201", resolution.Answer);
    }

    [Fact]
    public async Task A_single_request_can_be_cancelled_by_id()
    {
        var manager = CreateManager();
        var (prompt, result) = await manager.RequestAsync(
            Input(options: [new PromptOption("201", "201")]),
            targetOperatorId: null,
            CancellationToken.None);

        Assert.True(await manager.CancelAsync(prompt.RequestId, "caller-disconnected"));
        Assert.False(await manager.CancelAsync(prompt.RequestId, "again"));

        var resolution = await result.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal("cancelled", resolution.Status);
        Assert.Equal("caller-disconnected", resolution.Reason);
    }

    [Fact]
    public async Task A_decline_is_rejected_unless_the_prompt_allows_it()
    {
        var manager = CreateManager();

        var (notAllowed, notAllowedResult) = await manager.RequestAsync(
            Input(options: [new PromptOption("201", "201")]),
            targetOperatorId: null,
            CancellationToken.None);

        Assert.False((await manager.AnswerAsync(notAllowed.RequestId, "__decline__")).Ok);
        await manager.CancelAsync(notAllowed.RequestId, "test-cleanup");
        await notAllowedResult.WaitAsync(TimeSpan.FromSeconds(2));

        var (allowed, allowedResult) = await manager.RequestAsync(
            Input(options: [new PromptOption("201", "201")], allowDecline: true),
            targetOperatorId: null,
            CancellationToken.None);

        Assert.True((await manager.AnswerAsync(allowed.RequestId, "__decline__")).Ok);

        var resolution = await allowedResult.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal("declined", resolution.Status);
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

    private static PromptManager CreateManager(int defaultTimeoutMs = 200) =>
        new(
            new RealtimeConnections(),
            Options.Create(new PromptOptions
            {
                DefaultTimeoutMs = defaultTimeoutMs,
                MaxTimeoutMs = 1_000,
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
