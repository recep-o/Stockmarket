using BistQuant.Application.Common.Models;
using BistQuant.Application.DTOs.MarketData;
using BistQuant.Application.Interfaces;
using BistQuant.Domain.Enums;
using Microsoft.AspNetCore.Mvc;

namespace BistQuant.API.Controllers;

[ApiController]
[Route("api/market-data")]
public class MarketDataController : ControllerBase
{
    private readonly IMarketDataProvider _provider;

    public MarketDataController(IMarketDataProvider provider)
    {
        _provider = provider;
    }

    [HttpGet("{symbol}/history")]
    public async Task<ActionResult<ApiResponse<IEnumerable<PriceBarDto>>>> GetHistoricalBars(
        string symbol,
        [FromQuery] Timeframe timeframe = Timeframe.Daily,
        [FromQuery] DateTime? start = null,
        [FromQuery] DateTime? end = null,
        [FromQuery] bool includeIndicators = false,
        CancellationToken cancellationToken = default)
    {
        var startDate = start ?? DateTime.UtcNow.AddMonths(-6);
        var endDate = end ?? DateTime.UtcNow;

        if (startDate > endDate) return BadRequest(ApiResponse<IEnumerable<PriceBarDto>>.Fail("Start must precede end."));
        var bars = (await _provider.GetHistoricalBarsAsync(symbol, includeIndicators ? startDate.AddYears(-2) : startDate, endDate, timeframe, cancellationToken)).OrderBy(b => b.Timestamp).ToList();
        if (includeIndicators && bars.Count > 0)
        {
            bars = bars.Where(b => b.Timestamp < startDate).TakeLast(220).Concat(bars.Where(b => b.Timestamp >= startDate)).ToList();
            var inputs = bars.Select(b => new BistQuant.Domain.Entities.PriceBar { Timestamp = b.Timestamp, Open = b.Open, High = b.High, Low = b.Low, Close = b.Close, Volume = b.Volume }).ToList();
            var snapshots = BistQuant.Application.Services.Indicators.IndicatorCalculators.CalculateSnapshots(inputs, 0, timeframe);
            bars = bars.Select((b, i) => b with { Ema20 = snapshots[i].EMA20, Ema50 = snapshots[i].EMA50, Ema200 = snapshots[i].EMA200, Rsi = snapshots[i].RSI14, Macd = snapshots[i].MACD, MacdSignal = snapshots[i].MACDSignal, MacdHistogram = snapshots[i].MACDHistogram }).Where(b => b.Timestamp >= startDate).ToList();
        }
        return Ok(ApiResponse<IEnumerable<PriceBarDto>>.Ok(bars));
    }

    [HttpGet("{symbol}/latest")]
    public async Task<ActionResult<ApiResponse<PriceBarDto>>> GetLatestBar(
        string symbol,
        [FromQuery] Timeframe timeframe = Timeframe.Daily,
        CancellationToken cancellationToken = default)
    {
        var bar = await _provider.GetLatestBarAsync(symbol, timeframe, cancellationToken);
        if (bar == null)
        {
            return NotFound(ApiResponse<PriceBarDto>.Fail($"Latest bar for '{symbol}' not found."));
        }

        return Ok(ApiResponse<PriceBarDto>.Ok(bar));
    }
}
