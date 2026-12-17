namespace CallCenter.Core.Features.Prompts.Infrastructure;

/// <summary>
/// In-process sweep that closes expired prompts. In a serverless deployment
/// the same logic is invoked by POST /api/prompts/expire from a scheduler;
/// the shared-store removal is atomic so both can run concurrently.
/// </summary>
public sealed class PromptExpiryService(
    PromptManager prompts,
    ILogger<PromptExpiryService> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(Interval, stoppingToken);
                await prompts.ExpireOverdueAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Prompt expiry sweep failed.");
            }
        }
    }
}
