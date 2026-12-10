using System.Net;
using System.Net.Http.Json;
using BistQuant.Application.Common.Models;
using BistQuant.Application.DTOs.MarketData;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BistQuant.IntegrationTests;

public class MarketDataApiTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client;

    public MarketDataApiTests(WebApplicationFactory<Program> factory)
    {
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task Get_Symbols_ShouldReturnSeededBistSymbols()
    {
        // Act
        var response = await _client.GetAsync("/api/symbols");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<ApiResponse<List<SymbolDto>>>();
        Assert.NotNull(result);
        Assert.True(result.Success);
        Assert.NotEmpty(result.Data!);
        Assert.Contains(result.Data!, s => s.Ticker == "THYAO");
        Assert.Contains(result.Data!, s => s.Ticker == "ASELS");
    }

    [Fact]
    public async Task Get_Availability_ReportsRangeAndThresholds()
    {
        var response = await _client.GetAsync("/api/market-data/THYAO/availability?timeframe=Daily");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var a = (await response.Content.ReadFromJsonAsync<ApiResponse<MarketDataAvailabilityDto>>())!.Data!;
        Assert.Equal("THYAO", a.Symbol);
        Assert.True(a.BarCount > 0);
        Assert.NotNull(a.FirstBarDate);
        Assert.True(a.FirstBarDate <= a.LastBarDate);
        Assert.Equal(25, a.MinimumBarsForBacktest);
        Assert.Equal(220, a.RecommendedBarsForAnalysis);
        Assert.Equal(a.BarCount >= 220, a.IsAnalysisReady);

        var missing = await _client.GetAsync("/api/market-data/NOPE_XYZ/availability");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task Get_Symbol_ByTicker_ShouldReturnDetails()
    {
        // Act
        var response = await _client.GetAsync("/api/symbols/THYAO");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<ApiResponse<SymbolDto>>();
        Assert.NotNull(result);
        Assert.True(result.Success);
        Assert.Equal("THYAO", result.Data!.Ticker);
        Assert.Equal("Turk Hava Yollari", result.Data.Name);
    }

    [Fact]
    public async Task Get_HistoricalBars_ShouldReturnPriceSeries()
    {
        // Act
        var response = await _client.GetAsync("/api/market-data/THYAO/history?timeframe=Daily");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<ApiResponse<List<PriceBarDto>>>();
        Assert.NotNull(result);
        Assert.True(result.Success);
        Assert.NotEmpty(result.Data!);
        Assert.All(result.Data!, bar =>
        {
            Assert.True(bar.High >= bar.Low);
            Assert.True(bar.Open > 0);
            Assert.True(bar.Close > 0);
            Assert.True(bar.Volume >= 0);
        });
    }

    [Fact]
    public async Task ChartIndicators_HaveWarmupNulls_AndMatchClosingPriceCalculation()
    {
        var response = await _client.GetAsync("/api/market-data/THYAO/history?timeframe=Daily&includeIndicators=true");
        response.EnsureSuccessStatusCode();
        var bars = (await response.Content.ReadFromJsonAsync<ApiResponse<List<PriceBarDto>>>())!.Data!;
        Assert.Null(bars[0].Ema20);
        Assert.Null(bars[0].Rsi);
        var expected = BistQuant.Application.Services.Indicators.IndicatorCalculators.CalculateEma(bars.Select(b => b.Close).ToArray(), 20);
        Assert.Equal(expected.Last(), bars.Last().Ema20);
        Assert.InRange(bars.Last().Rsi!.Value, 0m, 100m);
    }
}
