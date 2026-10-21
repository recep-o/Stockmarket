using BistQuant.Application.Common.Interfaces;
using BistQuant.Application.DTOs.Backfill;
using BistQuant.Domain.Entities;
using BistQuant.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BistQuant.Infrastructure.Services.MarketData;

public class BistBulletinBackfillService : IBistBulletinBackfillService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IApplicationDbContext _context;
    private readonly IBistDailyBulletinMarketDataProvider _bulletinProvider;
    private readonly IMarketSessionCalendar _sessionCalendar;
    private readonly ILogger<BistBulletinBackfillService> _logger;


    public BistBulletinBackfillService(
        IServiceScopeFactory scopeFactory,
        IApplicationDbContext context,
        IBistDailyBulletinMarketDataProvider bulletinProvider,
        IMarketSessionCalendar sessionCalendar,
        ILogger<BistBulletinBackfillService> logger)
    {
        _scopeFactory = scopeFactory;
        _context = context;
        _bulletinProvider = bulletinProvider;
        _sessionCalendar = sessionCalendar;
        _logger = logger;
    }

    public async Task<BackfillJobDto> StartBackfillAsync(
        DateOnly startDate,
        DateOnly endDate,
        bool forceRevisionCheck = false,
        long? userId = null,
        CancellationToken cancellationToken = default)
    {
        if (startDate > endDate)
        {
            throw new ArgumentException("Start date must be earlier than or equal to end date.");
        }

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        if (endDate > today)
        {
            throw new ArgumentException("End date cannot be in the future.");
        }

        var tradingDays = new List<DateOnly>();
        for (var d = startDate; d <= endDate; d = d.AddDays(1))
        {
            if (_sessionCalendar.IsTradingDay(d))
            {
                tradingDays.Add(d);
            }
        }

        var job = new BackfillJob
        {
            StartDate = startDate,
            EndDate = endDate,
            CurrentDate = tradingDays.Count == 0 ? null : tradingDays[0],
            ForceRevisionCheck = forceRevisionCheck,
            Status = BackfillJobStatus.Pending,
            SessionsTotal = tradingDays.Count,
            SessionsCompleted = 0,
            SessionsSkipped = 0,
            SessionsFailed = 0,
            BarsInserted = 0,
            StartedAt = DateTime.UtcNow,
            CreatedByUserId = userId
        };

        _context.BackfillJobs.Add(job);
        await _context.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Created BackfillJob #{JobId} for range {Start} to {End} ({Total} trading sessions).",
            job.Id, startDate, endDate, job.SessionsTotal);

        return ToDto(job);
    }

    public async Task<BackfillJobDto?> GetBackfillJobAsync(long jobId, CancellationToken cancellationToken = default)
    {
        var job = await _context.BackfillJobs
            .AsNoTracking()
            .FirstOrDefaultAsync(j => j.Id == jobId, cancellationToken);

        return job == null ? null : ToDto(job);
    }

    public async Task<List<BackfillJobDto>> GetBackfillJobsAsync(CancellationToken cancellationToken = default)
    {
        var jobs = await _context.BackfillJobs
            .AsNoTracking()
            .OrderByDescending(j => j.Id)
            .Take(50)
            .ToListAsync(cancellationToken);

        return jobs.Select(ToDto).ToList();
    }

    public async Task<bool> PauseBackfillAsync(long jobId, CancellationToken cancellationToken = default)
    {
        var job = await _context.BackfillJobs.FirstOrDefaultAsync(j => j.Id == jobId, cancellationToken);
        if (job == null || (job.Status != BackfillJobStatus.Running && job.Status != BackfillJobStatus.Pending))
        {
            return false;
        }

        job.Status = BackfillJobStatus.Paused;
        await _context.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("BackfillJob #{JobId} has been requested to pause.", jobId);
        return true;
    }

    public async Task<bool> ResumeBackfillAsync(long jobId, CancellationToken cancellationToken = default)
    {
        var job = await _context.BackfillJobs.FirstOrDefaultAsync(j => j.Id == jobId, cancellationToken);
        if (job == null || job.Status != BackfillJobStatus.Paused)
        {
            return false;
        }

        job.Status = BackfillJobStatus.Pending;
        await _context.SaveChangesAsync(cancellationToken);

        return true;
    }

    public async Task<bool> CancelBackfillAsync(long jobId, CancellationToken cancellationToken = default)
    {
        var job = await _context.BackfillJobs.FirstOrDefaultAsync(j => j.Id == jobId, cancellationToken);
        if (job == null || job.Status == BackfillJobStatus.CompletedWithErrors || job.Status == BackfillJobStatus.Completed || job.Status == BackfillJobStatus.Cancelled || job.Status == BackfillJobStatus.Failed)
        {
            return false;
        }

        job.Status = BackfillJobStatus.Cancelled;
        job.CompletedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("BackfillJob #{JobId} has been cancelled.", jobId);
        return true;
    }

    // Called by the hosted dispatcher while holding the shared backfill lease.
    // Import and checkpoint use separate contexts: importer rollback may clear its tracker.
    public async Task ExecuteJobAsync(long jobId, CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
        var claimed = await context.BackfillJobs
            .Where(j => j.Id == jobId && (j.Status == BackfillJobStatus.Pending || j.Status == BackfillJobStatus.Running))
            .ExecuteUpdateAsync(s => s.SetProperty(j => j.Status, BackfillJobStatus.Running), cancellationToken);
        if (claimed == 0) return;
        var job = await context.BackfillJobs.AsNoTracking().SingleAsync(j => j.Id == jobId, cancellationToken);

        for (var date = job.CurrentDate ?? job.StartDate; date <= job.EndDate; date = date.AddDays(1))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_sessionCalendar.IsTradingDay(date)) continue;
            var status = await context.BackfillJobs.Where(j => j.Id == jobId).Select(j => j.Status)
                .SingleAsync(cancellationToken);
            if (status != BackfillJobStatus.Running) return;
            int completed = 0, skipped = 0, failed = 0, bars = 0;
            string? error = null;
            try
            {
                using var importScope = _scopeFactory.CreateScope();
                var importContext = importScope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
                var provider = importScope.ServiceProvider.GetRequiredService<IBistDailyBulletinMarketDataProvider>();
                var prior = await importContext.MarketDataImports.AsNoTracking()
                    .FirstOrDefaultAsync(i => i.SessionDate == date && i.IsCurrent && i.Status == MarketDataImportStatus.Success, cancellationToken);
                var import = await provider.ImportBulletinForDateAsync(date, job.ForceRevisionCheck, cancellationToken);
                if (import.Status == MarketDataImportStatus.Skipped ||
                    (import.Status == MarketDataImportStatus.Success && prior?.Sha256 == import.Sha256)) skipped = 1;
                else if (import.Status == MarketDataImportStatus.Success) { completed = 1; bars = import.PriceBarsInserted; }
                else { failed = 1; error = import.ErrorMessage; }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                failed = 1; error = ex.Message;
                _logger.LogWarning(ex, "BackfillJob {JobId}: failed session {Date}", jobId, date);
            }
            // Do not overwrite a concurrent pause/cancel. A committed import is checkpointed
            // even if pause arrived during its request. After a crash SHA idempotency handles replay.
            var next = date.AddDays(1);
            await context.BackfillJobs.Where(j => j.Id == jobId).ExecuteUpdateAsync(s => s
                .SetProperty(j => j.CurrentDate, next)
                .SetProperty(j => j.SessionsCompleted, j => j.SessionsCompleted + completed)
                .SetProperty(j => j.SessionsSkipped, j => j.SessionsSkipped + skipped)
                .SetProperty(j => j.SessionsFailed, j => j.SessionsFailed + failed)
                .SetProperty(j => j.BarsInserted, j => j.BarsInserted + bars)
                .SetProperty(j => j.LastError, j => error ?? j.LastError), cancellationToken);
            await Task.Delay(2000, cancellationToken);
        }
        job = await context.BackfillJobs.AsNoTracking().SingleAsync(j => j.Id == jobId, cancellationToken);
        var finalStatus = job.SessionsFailed == 0 ? BackfillJobStatus.Completed
            : job.SessionsCompleted + job.SessionsSkipped > 0 ? BackfillJobStatus.CompletedWithErrors : BackfillJobStatus.Failed;
        await context.BackfillJobs.Where(j => j.Id == jobId && j.Status == BackfillJobStatus.Running)
            .ExecuteUpdateAsync(s => s.SetProperty(j => j.Status, finalStatus)
                .SetProperty(j => j.CompletedAt, DateTime.UtcNow), cancellationToken);
    }

    public async Task<BackfillProgress> BackfillRangeAsync(
        DateOnly startDate,
        DateOnly endDate,
        bool forceRefresh = false,
        IProgress<BackfillProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (startDate > endDate)
        {
            throw new ArgumentException("Start date must be earlier than or equal to end date.");
        }

        var tradingDays = new List<DateOnly>();
        for (var d = startDate; d <= endDate; d = d.AddDays(1))
        {
            if (_sessionCalendar.IsTradingDay(d))
            {
                tradingDays.Add(d);
            }
        }

        int totalDays = tradingDays.Count;
        int processedDays = 0;
        int successCount = 0;
        int skippedCount = 0;
        int failedCount = 0;

        _logger.LogInformation("Starting synchronous BIST Daily Bulletin backfill from {Start} to {End}. Total trading sessions: {Total}", startDate, endDate, totalDays);

        foreach (var sessionDate in tradingDays)
        {
            cancellationToken.ThrowIfCancellationRequested();

            processedDays++;
            var stage = $"Processing {sessionDate} ({processedDays}/{totalDays})";
            progress?.Report(new BackfillProgress(startDate, endDate, totalDays, processedDays, successCount, skippedCount, failedCount, stage));

            try
            {
                var import = await _bulletinProvider.ImportBulletinForDateAsync(sessionDate, forceRefresh, cancellationToken);
                if (import.Status == MarketDataImportStatus.Success)
                {
                    successCount++;
                }
                else if (import.Status == MarketDataImportStatus.Skipped)
                {
                    skippedCount++;
                }
                else
                {
                    failedCount++;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                failedCount++;
                _logger.LogWarning(ex, "Failed to backfill session {Date}", sessionDate);
            }

            // Politeness delay
            try
            {
                await Task.Delay(2000, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        var finalProgress = new BackfillProgress(
            startDate,
            endDate,
            totalDays,
            processedDays,
            successCount,
            skippedCount,
            failedCount,
            "Completed"
        );

        _logger.LogInformation(
            "Backfill completed. Processed: {Processed}/{Total}, Success: {Success}, Skipped: {Skipped}, Failed: {Failed}",
            processedDays, totalDays, successCount, skippedCount, failedCount);

        return finalProgress;
    }

    private static BackfillJobDto ToDto(BackfillJob job) => new(
        job.Id,
        job.StartDate,
        job.EndDate,
        job.CurrentDate,
        job.Status,
        job.SessionsTotal,
        job.SessionsCompleted,
        job.SessionsSkipped,
        job.SessionsFailed,
        job.BarsInserted,
        job.StartedAt,
        job.CompletedAt,
        job.LastError,
        job.CreatedByUserId
    );
}
