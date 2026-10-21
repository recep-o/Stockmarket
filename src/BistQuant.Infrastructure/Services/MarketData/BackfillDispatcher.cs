using BistQuant.Domain.Enums;
using BistQuant.Infrastructure.Persistence;
using BistQuant.Infrastructure.Services.Coordination;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BistQuant.Infrastructure.Services.MarketData;

public sealed class BackfillDispatcher(IServiceScopeFactory scopes, DatabaseLeaseProvider leases,
    ILogger<BackfillDispatcher> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                // One global queue consumer limits remote traffic and serializes overlapping jobs.
                await using var lease = await leases.TryAcquireAsync("market-backfill", stoppingToken);
                if (lease != null)
                {
                    using var scope = scopes.CreateScope();
                    var db = scope.ServiceProvider.GetRequiredService<BistQuantDbContext>();
                    var id = await db.BackfillJobs.AsNoTracking()
                        .Where(j => j.Status == BackfillJobStatus.Pending || j.Status == BackfillJobStatus.Running)
                        .OrderBy(j => j.Id).Select(j => (long?)j.Id).FirstOrDefaultAsync(lease.Token);
                    if (id.HasValue)
                        await scope.ServiceProvider.GetRequiredService<BistBulletinBackfillService>()
                            .ExecuteJobAsync(id.Value, lease.Token);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogWarning(ex, "Backfill dispatcher interrupted; persisted checkpoint will be retried"); }
            try { await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
        }
    }
}
