using BistQuant.Application.Common.Interfaces;
using BistQuant.Application.Common.Models;
using BistQuant.Application.DTOs.MarketData;
using BistQuant.Application.Interfaces;
using BistQuant.Domain.Enums;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BistQuant.API.Controllers;

[ApiController]
[Route("api/market-data")]
public class MarketDataController : ControllerBase
{
    private readonly IMarketDataProvider _provider;
    private readonly IApplicationDbContext _context;

    public MarketDataController(IMarketDataProvider provider, IApplicationDbContext context)
    {
        _provider = provider;
        _context = context;
    }

    /// <summary>
    /// Reports first/last bar dates and bar counts so the UI can explain, before a run,
    /// whether a backtest or analysis has enough history and which period it will cover.
    /// </summary>
    [HttpGet("{symbol}/availability")]
    public async Task<ActionResult<ApiResponse<MarketDataAvailabilityDto>>> GetAvailability(
        string symbol,
        [FromQuery] Timeframe timeframe = Timeframe.Daily,
        CancellationToken cancellationToken = default)
    {
        var ticker = symbol.ToUpperInvariant();
        var sym = await _context.Symbols.AsNoTracking().FirstOrDefaultAsync(s => s.Ticker == ticker, cancellationToken);
        if (sym == null) return NotFound(ApiResponse<MarketDataAvailabilityDto>.Fail($"Symbol '{ticker}' not found."));

        var bars = _context.PriceBars.AsNoTracking().Where(p => p.SymbolId == sym.Id && p.Timeframe == timeframe);
        var count = await bars.CountAsync(cancellationToken);
        DateTime? first = count > 0 ? await bars.MinAsync(p => p.Timestamp, cancellationToken) : null;
        DateTime? last = count > 0 ? await bars.MaxAsync(p => p.Timestamp, cancellationToken) : null;

        // Mirrors BacktestEngine defaults: six months back, ending now.
        var defaultEnd = DateTime.UtcNow;
        var defaultStart = defaultEnd.AddMonths(-6);
        var inRange = count > 0 ? await bars.CountAsync(p => p.Timestamp >= defaultStart && p.Timestamp <= defaultEnd, cancellationToken) : 0;

        return Ok(ApiResponse<MarketDataAvailabilityDto>.Ok(new MarketDataAvailabilityDto(
            ticker, timeframe, first, last, count,
            MarketDataAvailabilityDto.BacktestMinimumBars,
            MarketDataAvailabilityDto.AnalysisRecommendedBars,
            defaultStart, defaultEnd, inRange,
            count >= MarketDataAvailabilityDto.BacktestMinimumBars && inRange > 0,
            count >= MarketDataAvailabilityDto.AnalysisRecommendedBars)));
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
