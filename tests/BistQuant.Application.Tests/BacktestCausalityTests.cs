using BistQuant.Application.DTOs.Backtests;
using BistQuant.Application.Services;
using BistQuant.Domain.Entities;
using BistQuant.Domain.Enums;
using BistQuant.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace BistQuant.Application.Tests;

public class BacktestCausalityTests
{
    [Fact]
    public async Task ChangingTodaysClose_DoesNotChangeOtherSymbolsOpeningAllocation()
    {
        var baseline = await RunAsync(100m);
        var perturbed = await RunAsync(105m);
        Assert.Equal(200m, baseline);
        Assert.Equal(baseline, perturbed);
    }

    private static async Task<decimal> RunAsync(decimal futureClose)
    {
        using var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        using var db = new BistQuantDbContext(new DbContextOptionsBuilder<BistQuantDbContext>().UseSqlite(connection).Options);
        db.Database.EnsureCreated();
        var market = new Market { Code = "BIST", Name = "BIST", Country = "TR", Currency = "TRY", Timezone = "Europe/Istanbul" };
        var a = new Symbol { Ticker = "AAA", Name = "A", Market = market, IsActive = true };
        var b = new Symbol { Ticker = "BBB", Name = "B", Market = market, IsActive = true };
        db.AddRange(a, b);
        await db.SaveChangesAsync();
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        foreach (var symbol in new[] { a, b })
            for (int i = 0; i < 40; i++)
                db.PriceBars.Add(new PriceBar { SymbolId = symbol.Id, Timeframe = Timeframe.Daily, Timestamp = start.AddDays(i), Open = 100, High = 106, Low = 99, Close = symbol == a && i == 22 ? futureClose : 100, Volume = 1000000 });
        await db.SaveChangesAsync();
        var pipeline = new Mock<IStrategyEvaluationPipeline>();
        pipeline.Setup(p => p.Evaluate(It.IsAny<PriceBar>(), It.IsAny<IndicatorSnapshot>(), It.IsAny<IReadOnlyList<PriceBar>>(), It.IsAny<Strategy?>(), It.IsAny<PriceBar?>(), It.IsAny<IndicatorSnapshot?>()))
            .Returns((PriceBar bar, IndicatorSnapshot _, IReadOnlyList<PriceBar> history, Strategy? strategy, PriceBar? prevBar, IndicatorSnapshot? prevSnapshot) =>
                new PipelineEvaluationResult((bar.SymbolId == a.Id && bar.Timestamp == start.AddDays(20)) || (bar.SymbolId == b.Id && bar.Timestamp == start.AddDays(21)), SignalType.Buy, 90, 40, 30, 15, 5, []));
        var engine = new BacktestEngine(db, Mock.Of<IStrategyEngine>(), Mock.Of<ISignalEngine>(), pipeline.Object, NullLogger<BacktestEngine>.Instance);
        var run = await engine.RunBacktestAsync(new BacktestRunRequest(null, "ALL", StartDate: start, EndDate: start.AddDays(39), CommissionRate: 0, SlippageRate: 0));
        Assert.Equal(BacktestStatus.Completed, run.Status);
        var trades = await db.BacktestTrades.ToListAsync();
        Assert.Equal(2, trades.Count);
        Assert.Equal(100000m + trades.Sum(t => t.NetPnL), run.Result!.EquityCurve.Last().Equity);
        return trades.Single(t => t.SymbolId == b.Id).Quantity;
    }
}
