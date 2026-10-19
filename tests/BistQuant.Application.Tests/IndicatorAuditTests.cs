using BistQuant.Application.Services.Indicators;
using BistQuant.Domain.Entities;

namespace BistQuant.Application.Tests;

public class IndicatorAuditTests
{
    [Fact]
    public void FlatRsi_IsNeutral_AfterWarmup()
    {
        var values = IndicatorCalculators.CalculateRsi(Enumerable.Repeat(100m, 40).ToArray());
        Assert.All(values.Take(14), x => Assert.Null(x));
        Assert.All(values.Skip(14), x => Assert.Equal(50m, x));
    }

    [Fact]
    public void Rsi_MatchesWilderReferenceSeed()
    {
        decimal[] prices = [44.34m,44.09m,44.15m,43.61m,44.33m,44.83m,45.10m,45.42m,45.84m,46.08m,45.89m,46.03m,45.61m,46.28m,46.28m];
        Assert.Equal(70.46m, IndicatorCalculators.CalculateRsi(prices)[14]);
    }

    [Fact]
    public void Adx_IsAlignedToBars_AndDoesNotUseFuturePrices()
    {
        var bars = Enumerable.Range(0, 60).Select(i => new PriceBar { Open = 100 + i, High = 102 + i, Low = 99 + i, Close = 101 + i }).ToArray();
        var values = IndicatorCalculators.CalculateAdx(bars);
        Assert.Equal(bars.Length, values.Count);
        Assert.All(values.Take(27), x => Assert.Null(x));
        Assert.All(values.Skip(27), x => Assert.Equal(100m, x));
        Assert.Equal(values.Take(40), IndicatorCalculators.CalculateAdx(bars.Take(40).ToArray()));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void InvalidPeriods_AreRejected(int period)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => IndicatorCalculators.CalculateEma([1m], period));
        Assert.Throws<ArgumentOutOfRangeException>(() => IndicatorCalculators.CalculateRsi([1m], period));
        Assert.Throws<ArgumentOutOfRangeException>(() => IndicatorCalculators.CalculateAdx([], period));
    }
}
