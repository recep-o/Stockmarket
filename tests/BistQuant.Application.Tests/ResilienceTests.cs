using BistQuant.Application.Common.Interfaces;
using BistQuant.Application.Services;
using BistQuant.Domain.Entities;
using BistQuant.Domain.Enums;
using BistQuant.Infrastructure.Persistence;
using BistQuant.Infrastructure.Services.Coordination;
using BistQuant.Infrastructure.Services.MarketData;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BistQuant.Application.Tests;

public sealed class ResilienceTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"bist-resilience-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _services;
    private readonly Mock<IBistDailyBulletinMarketDataProvider> _provider = new();

    public ResilienceTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<BistQuantDbContext>(o => o.UseSqlite($"Data Source={_file};Pooling=False"));
        services.AddScoped<IApplicationDbContext>(sp => sp.GetRequiredService<BistQuantDbContext>());
        services.AddSingleton(_provider.Object);
        var calendar = new Mock<IMarketSessionCalendar>();
        calendar.Setup(c => c.IsTradingDay(It.IsAny<DateOnly>())).Returns(true);
        services.AddSingleton(calendar.Object);
        services.AddScoped<BistBulletinBackfillService>();
        services.AddSingleton<DatabaseLeaseProvider>();
        _services = services.BuildServiceProvider();
        using var scope = _services.CreateScope();
        scope.ServiceProvider.GetRequiredService<BistQuantDbContext>().Database.EnsureCreated();
    }

    [Fact]
    public async Task Lease_ExcludesCompetingOwners_AndRenewsUntilReleased()
    {
        var leases = _services.GetRequiredService<DatabaseLeaseProvider>();
        var first = await leases.TryAcquireAsync("scan", CancellationToken.None, TimeSpan.FromMilliseconds(900));
        Assert.NotNull(first);
        try
        {
            var attempts = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => leases.TryAcquireAsync("scan", CancellationToken.None)));
            Assert.All(attempts, Assert.Null);
            await Task.Delay(1400);
            Assert.False(first.Token.IsCancellationRequested);
            Assert.Null(await leases.TryAcquireAsync("scan", CancellationToken.None));
        }
        finally { await first.DisposeAsync(); }
        await using var second = await leases.TryAcquireAsync("scan", CancellationToken.None);
        Assert.NotNull(second);
    }

    [Fact]
    public async Task ExpiredLease_IsRecovered_AndStaleOwnerCannotReleaseSuccessor()
    {
        var leases = _services.GetRequiredService<DatabaseLeaseProvider>();
        var stale = await leases.TryAcquireAsync("backfill", CancellationToken.None);
        Assert.NotNull(stale);
        using (var scope = _services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<BistQuantDbContext>().ExecutionLeases
                .Where(l => l.Name == "backfill").ExecuteUpdateAsync(s => s.SetProperty(l => l.ExpiresAtTicks, 0L));
        await using var successor = await leases.TryAcquireAsync("backfill", CancellationToken.None);
        Assert.NotNull(successor);
        await stale.DisposeAsync();
        Assert.Null(await leases.TryAcquireAsync("backfill", CancellationToken.None));
    }

    [Fact]
    public async Task Backfill_RestartsAtCheckpoint_WithPersistedRevisionOption()
    {
        var firstDate = new DateOnly(2026, 1, 5);
        using var interrupted = new CancellationTokenSource();
        _provider.Setup(p => p.ImportBulletinForDateAsync(firstDate, true, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MarketDataImport { Status = MarketDataImportStatus.Success, PriceBarsInserted = 10, Sha256 = "first" });
        _provider.Setup(p => p.ImportBulletinForDateAsync(firstDate.AddDays(1), true, It.IsAny<CancellationToken>()))
            .Returns(() => { interrupted.Cancel(); throw new OperationCanceledException(interrupted.Token); });
        long id;
        using (var scope = _services.CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<BistBulletinBackfillService>();
            id = (await service.StartBackfillAsync(firstDate, firstDate.AddDays(1), true)).Id;
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.ExecuteJobAsync(id, interrupted.Token));
        }
        _provider.Setup(p => p.ImportBulletinForDateAsync(firstDate.AddDays(1), true, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MarketDataImport { Status = MarketDataImportStatus.Success, PriceBarsInserted = 20, Sha256 = "second" });
        using (var scope = _services.CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<BistBulletinBackfillService>();
            var checkpoint = await service.GetBackfillJobAsync(id);
            Assert.Equal(firstDate.AddDays(1), checkpoint!.CurrentDate);
            Assert.Equal(1, checkpoint.SessionsCompleted);
            await service.ExecuteJobAsync(id, CancellationToken.None);
            var done = await service.GetBackfillJobAsync(id);
            Assert.Equal(BackfillJobStatus.Completed, done!.Status);
            Assert.Equal(2, done.SessionsCompleted);
            Assert.Equal(30, done.BarsInserted);
        }
        _provider.Verify(p => p.ImportBulletinForDateAsync(firstDate, true, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task PauseDuringImport_IsNotOverwrittenByCheckpointOrCompletion()
    {
        using var scope = _services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<BistBulletinBackfillService>();
        var date = new DateOnly(2026, 1, 5);
        var job = await service.StartBackfillAsync(date, date);
        _provider.Setup(p => p.ImportBulletinForDateAsync(date, false, It.IsAny<CancellationToken>()))
            .Returns(async () =>
            {
                using var other = _services.CreateScope();
                Assert.True(await other.ServiceProvider.GetRequiredService<BistBulletinBackfillService>().PauseBackfillAsync(job.Id));
                return new MarketDataImport { Status = MarketDataImportStatus.Success, PriceBarsInserted = 10 };
            });
        await service.ExecuteJobAsync(job.Id, CancellationToken.None);
        var paused = await service.GetBackfillJobAsync(job.Id);
        Assert.Equal(BackfillJobStatus.Paused, paused!.Status);
        Assert.Equal(1, paused.SessionsCompleted);
        Assert.Equal(date.AddDays(1), paused.CurrentDate);
    }

    [Theory]
    [InlineData(100, 0, 1, -100)]
    [InlineData(100, 110, 365, 10)]
    [InlineData(100, 50, 365, -50)]
    public void AnnualizedReturn_HandlesValidValues(decimal initial, decimal final, double days, decimal expected) =>
        Assert.Equal(expected, PerformanceMath.AnnualizedReturn(initial, final, days));

    [Fact]
    public void AnnualizedReturn_ExtremeShortRunAndInvalidInputs_AreUndefined()
    {
        Assert.Null(PerformanceMath.AnnualizedReturn(100, 1000, 1));
        Assert.Null(PerformanceMath.AnnualizedReturn(0, 100, 10));
        Assert.Null(PerformanceMath.AnnualizedReturn(100, -1, 10));
    }

    public void Dispose() { _services.Dispose(); File.Delete(_file); }
}
