using BistQuant.Domain.Enums;

namespace BistQuant.Application.DTOs.MarketData;

public record SymbolCoverageDto(
    string Ticker,
    string Name,
    DateOnly? FirstBarDate,
    DateOnly? LastBarDate,
    int DailyBarCount,
    int ExpectedTradingSessions,
    int MissingSessions,
    decimal CoveragePercent,
    bool Ema200Ready,
    DateOnly? LatestBulletinDate,
    bool HasCorporateActionWarning
);

public record UniverseCoverageSummaryDto(
    int ActiveSymbols,
    int SymbolsWith300PlusBars,
    int SymbolsWith500PlusBars,
    decimal AverageCoveragePercent,
    int TotalMissingSessions,
    int SymbolsWithCorporateActionWarnings,
    List<SymbolCoverageDto> SymbolCoverages,
    // Period the coverage percentages refer to. Null start means each symbol's own first bar.
    DateOnly? RangeStart = null,
    DateOnly? RangeEnd = null,
    // Symbols with enough daily bars for stabilized indicators (EMA200) and actionable signals.
    int SymbolsReadyForAnalysis = 0,
    int RequiredBarsForAnalysis = 220
);

public record MarketDataGapDto(
    DateOnly SessionDate,
    MarketDataGapReason Reason,
    string Description
);

public record SymbolGapsDto(
    string Ticker,
    int TotalGaps,
    List<MarketDataGapDto> Gaps
);
