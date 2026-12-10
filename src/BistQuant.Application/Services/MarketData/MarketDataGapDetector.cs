using BistQuant.Application.Common.Interfaces;
using BistQuant.Application.DTOs.MarketData;
using BistQuant.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BistQuant.Application.Services.MarketData;

public class MarketDataGapDetector : IMarketDataGapDetector
{
    private readonly IApplicationDbContext _context;
    private readonly IMarketSessionCalendar _sessionCalendar;
    private readonly ILogger<MarketDataGapDetector> _logger;

    public MarketDataGapDetector(
        IApplicationDbContext context,
        IMarketSessionCalendar sessionCalendar,
        ILogger<MarketDataGapDetector> logger)
    {
        _context = context;
        _sessionCalendar = sessionCalendar;
        _logger = logger;
    }

    public async Task<SymbolGapsDto> DetectGapsForSymbolAsync(
        string ticker,
        DateOnly startDate,
        DateOnly endDate,
        CancellationToken cancellationToken = default)
    {
        var symbol = await _context.Symbols
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Ticker == ticker.ToUpperInvariant(), cancellationToken);

        if (symbol == null)
        {
            return new SymbolGapsDto(ticker, 0, new List<MarketDataGapDto>());
        }

        // Get expected trading sessions from calendar (strictly skipping weekends & holidays)
        var expectedSessions = new List<DateOnly>();
        for (var d = startDate; d <= endDate; d = d.AddDays(1))
        {
            if (_sessionCalendar.IsTradingDay(d))
            {
                expectedSessions.Add(d);
            }
        }

        // Get actual price bars for symbol in range
        var startDt = startDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var endDt = endDate.ToDateTime(new TimeOnly(23, 59, 59), DateTimeKind.Utc);

        var existingBarDates = await _context.PriceBars
            .AsNoTracking()
            .Where(p => p.SymbolId == symbol.Id && p.Timeframe == Timeframe.Daily && p.Timestamp >= startDt && p.Timestamp <= endDt)
            .Select(p => DateOnly.FromDateTime(p.Timestamp))
            .ToHashSetAsync(cancellationToken);

        var gaps = new List<MarketDataGapDto>();

        foreach (var sessionDate in expectedSessions)
        {
            if (existingBarDates.Contains(sessionDate))
            {
                continue;
            }

            // Detect gap reason
            var import = await _context.MarketDataImports
                .AsNoTracking()
                .Where(i => i.SessionDate == sessionDate && i.IsCurrent)
                .OrderByDescending(i => i.Id)
                .FirstOrDefaultAsync(cancellationToken);

            if (import == null)
            {
                gaps.Add(new MarketDataGapDto(sessionDate, MarketDataGapReason.BulletinMissing, "No bulletin imported for session."));
                continue;
            }

            if (import.Status != MarketDataImportStatus.Success)
            {
                gaps.Add(new MarketDataGapDto(sessionDate, MarketDataGapReason.ImportFailed, $"Bulletin import failed: {import.ErrorMessage}"));
                continue;
            }

            var stats = await _context.DailyInstrumentMarketStats
                .AsNoTracking()
                .FirstOrDefaultAsync(s => s.SymbolId == symbol.Id && s.SessionDate == sessionDate, cancellationToken);

            if (stats != null)
            {
                if (stats.Suspended)
                {
                    gaps.Add(new MarketDataGapDto(sessionDate, MarketDataGapReason.Suspended, "Instrument was suspended on trading session."));
                }
                else if (stats.TotalTradedVolume == 0 || stats.TotalTradedValue == 0)
                {
                    gaps.Add(new MarketDataGapDto(sessionDate, MarketDataGapReason.NoTrade, "Instrument had zero traded volume/value on session."));
                }
                else
                {
                    gaps.Add(new MarketDataGapDto(sessionDate, MarketDataGapReason.Unknown, "Bar missing despite valid bulletin row."));
                }
            }
            else
            {
                gaps.Add(new MarketDataGapDto(sessionDate, MarketDataGapReason.Unknown, "Symbol not listed in session bulletin."));
            }
        }

        return new SymbolGapsDto(ticker, gaps.Count, gaps);
    }

    public async Task<UniverseCoverageSummaryDto> GetUniverseCoverageAsync(
        DateOnly? startDate = null,
        DateOnly? endDate = null,
        CancellationToken cancellationToken = default)
    {
        var symbols = await _context.Symbols
            .AsNoTracking()
            .Where(s => s.IsActive)
            .OrderBy(s => s.Ticker)
            .ToListAsync(cancellationToken);

        var latestBulletin = await _context.MarketDataImports
            .AsNoTracking()
            .Where(i => i.Status == MarketDataImportStatus.Success && i.IsCurrent)
            .OrderByDescending(i => i.SessionDate)
            .Select(i => (DateOnly?)i.SessionDate)
            .FirstOrDefaultAsync(cancellationToken);

        var warnings = await _context.IndicatorContinuityWarnings
            .AsNoTracking()
            .Where(w => !w.IsAcknowledged)
            .Select(w => w.SymbolId)
            .ToHashSetAsync(cancellationToken);

        if (startDate.HasValue && endDate.HasValue && startDate > endDate)
            throw new ArgumentException("Start date must not exceed end date.");
        var rangeStart = startDate?.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc) ?? DateTime.MinValue;
        var rangeEnd = (endDate ?? latestBulletin)?.ToDateTime(TimeOnly.MaxValue, DateTimeKind.Utc) ?? DateTime.MaxValue;
        var barSummaries = await _context.PriceBars.AsNoTracking().Where(p => p.Timeframe == Timeframe.Daily)
            .GroupBy(p => p.SymbolId).Select(g => new
            {
                SymbolId = g.Key, Total = g.Count(), First = g.Min(p => p.Timestamp), Last = g.Max(p => p.Timestamp),
                InRange = g.Count(p => p.Timestamp >= rangeStart && p.Timestamp <= rangeEnd)
            }).ToDictionaryAsync(x => x.SymbolId, cancellationToken);
        var symbolCoverages = new List<SymbolCoverageDto>();

        foreach (var sym in symbols)
        {
            barSummaries.TryGetValue(sym.Id, out var summary);
            var barCount = summary?.Total ?? 0;
            var coveredSessions = summary?.InRange ?? 0;
            DateOnly? firstBar = summary == null ? null : DateOnly.FromDateTime(summary.First);
            DateOnly? lastBar = summary == null ? null : DateOnly.FromDateTime(summary.Last);
            var effectiveStart = startDate ?? firstBar;
            var effectiveEnd = endDate ?? latestBulletin ?? lastBar;

            int expectedSessions = 0;
            if (effectiveStart.HasValue && effectiveEnd.HasValue && effectiveStart.Value <= effectiveEnd.Value)
            {
                for (var d = effectiveStart.Value; d <= effectiveEnd.Value; d = d.AddDays(1))
                {
                    if (_sessionCalendar.IsTradingDay(d))
                    {
                        expectedSessions++;
                    }
                }
            }

            int missingSessions = Math.Max(0, expectedSessions - coveredSessions);
            decimal coveragePercent = expectedSessions > 0
                ? Math.Round(Math.Min(100m, (decimal)coveredSessions / expectedSessions * 100m), 2)
                : (barCount > 0 ? 100m : 0m);

            bool ema200Ready = barCount >= 220; // Stabilized EMA200 threshold
            bool hasWarning = warnings.Contains(sym.Id);

            symbolCoverages.Add(new SymbolCoverageDto(
                sym.Ticker,
                sym.Name,
                firstBar,
                lastBar,
                barCount,
                expectedSessions,
                missingSessions,
                coveragePercent,
                ema200Ready,
                sym.LastSeenInBulletinDate ?? latestBulletin,
                hasWarning
            ));
        }

        int totalSymbols = symbolCoverages.Count;
        int with300 = symbolCoverages.Count(s => s.DailyBarCount >= 300);
        int with500 = symbolCoverages.Count(s => s.DailyBarCount >= 500);
        decimal avgCoverage = totalSymbols > 0 ? Math.Round(symbolCoverages.Average(s => s.CoveragePercent), 2) : 0m;
        int totalMissing = symbolCoverages.Sum(s => s.MissingSessions);
        int withWarnings = symbolCoverages.Count(s => s.HasCorporateActionWarning);

        return new UniverseCoverageSummaryDto(
            totalSymbols,
            with300,
            with500,
            avgCoverage,
            totalMissing,
            withWarnings,
            symbolCoverages,
            startDate,
            endDate ?? latestBulletin,
            symbolCoverages.Count(s => s.Ema200Ready),
            220
        );
    }
}
