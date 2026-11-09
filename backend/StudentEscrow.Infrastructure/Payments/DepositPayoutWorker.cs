using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using StudentEscrow.Domain.Ledger;
using StudentEscrow.Infrastructure.Persistence;

namespace StudentEscrow.Infrastructure.Payments;

// Sends the ETH for bank deposits after the webhook has answered. Only Queued rows are picked up: a send whose outcome is
// unknown stays Sending for a person to check, exactly as with the simulated gateway.
public sealed class DepositPayoutWorker(IServiceScopeFactory scopes, SepaySettings settings, ILogger<DepositPayoutWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(3);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!settings.Enabled) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<StudentEscrowDbContext>();
                var queued = await db.DepositRequests.AsNoTracking()
                    .Where(item => item.PayoutStatus == DepositPayoutStatus.Queued && (item.Gateway == SepayService.Gateway || item.Gateway == SepayService.ManualGateway))
                    .OrderBy(item => item.CompletedAt).Select(item => item.Id).Take(10).ToListAsync(stoppingToken);
                var deposits = scope.ServiceProvider.GetRequiredService<DepositService>();
                foreach (var id in queued) await deposits.SendPayoutAsync(id);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "Bank deposit payouts will be retried.");
            }
            try { await Task.Delay(Interval, stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }
}
