using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace StudentEscrow.Infrastructure.Kyc;

// Deletes CCCD images of attempts left without a face for over a day.
public sealed class KycDraftPurger(IServiceScopeFactory scopes, ILogger<KycDraftPurger> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var removed = await scope.ServiceProvider.GetRequiredService<EkycService>().PurgeDraftsAsync(stoppingToken);
                if (removed > 0) logger.LogInformation("Deleted {Count} unfinished eKYC drafts.", removed);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "Unfinished eKYC drafts will be deleted on the next run.");
            }
            try { await Task.Delay(Interval, stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }
}
