using BistQuant.Application.Common.Interfaces;
using BistQuant.Application.DTOs.PaperTrading;
using BistQuant.Domain.Entities;
using BistQuant.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BistQuant.Application.Services;

public interface IPaperTradingService
{
    Task<PaperPortfolioDto> GetOrCreateDefaultPortfolioAsync(long userId, CancellationToken cancellationToken = default);

    Task<List<PaperPositionDto>> GetPositionsAsync(long portfolioId, CancellationToken cancellationToken = default);

    Task<List<PaperTradeDto>> GetTradesAsync(long portfolioId, CancellationToken cancellationToken = default);

    Task<PaperTradeDto> ExecuteOrderAsync(CreatePaperOrderRequest request, CancellationToken cancellationToken = default);

    Task<int> ExecutePendingOrdersForSessionAsync(DateOnly sessionDate, CancellationToken cancellationToken = default);

    Task AutoTradeScanAsync(long portfolioId, CancellationToken cancellationToken = default);

    Task<PaperPortfolioDto> GetOrCreateForwardTestPortfolioAsync(long userId, CancellationToken cancellationToken = default);
}

public class PaperTradingService : IPaperTradingService
{
    private readonly IApplicationDbContext _context;
    private readonly ISignalEngine _signalEngine;
    private readonly IMarketDataFreshnessPolicy _freshnessPolicy;
    private readonly IMarketSessionCalendar? _sessionCalendar;
    private readonly ILogger<PaperTradingService> _logger;

    private readonly TimeProvider _clock;

    private const decimal CommissionRate = 0.0015m; // 0.15%
    private const decimal ExpectedPriceTolerance = 0.005m; // 0.5% between displayed and authoritative price

    public PaperTradingService(
        IApplicationDbContext context,
        ISignalEngine signalEngine,
        IMarketDataFreshnessPolicy freshnessPolicy,
        ILogger<PaperTradingService> logger,
        IMarketSessionCalendar? sessionCalendar = null, TimeProvider? clock = null)
    {
        _context = context;
        _signalEngine = signalEngine;
        _freshnessPolicy = freshnessPolicy;
        _logger = logger;
        _sessionCalendar = sessionCalendar;
        _clock = clock ?? TimeProvider.System;
    }

    public async Task<PaperPortfolioDto> GetOrCreateDefaultPortfolioAsync(long userId, CancellationToken cancellationToken = default)
    {
        var portfolio = await _context.PaperPortfolios
            .Include(p => p.Positions)
            .ThenInclude(pos => pos.Symbol)
            .FirstOrDefaultAsync(p => p.UserId == userId && !p.IsForwardTest, cancellationToken);

        if (portfolio == null)
        {
            portfolio = new PaperPortfolio
            {
                UserId = userId,
                Name = "Sanal BIST Portfoyu",
                InitialBalance = 100000m,
                CashBalance = 100000m,
                IsAutoTradingEnabled = false,
                AutoTradingMinScore = 80,
                AutoTradingMaxAllocationPercent = 5.0m
            };

            _context.PaperPortfolios.Add(portfolio);
            try { await _context.SaveChangesAsync(cancellationToken); }
            catch (DbUpdateException)
            {
                // The unique owner/kind key arbitrates concurrent first requests.
                _context.PaperPortfolios.Remove(portfolio); // Added -> Detached
                var winner = await _context.PaperPortfolios.Include(p => p.Positions).ThenInclude(p => p.Symbol)
                    .FirstOrDefaultAsync(p => p.UserId == userId && p.IsForwardTest == portfolio.IsForwardTest, cancellationToken);
                if (winner == null) throw;
                portfolio = winner;
            }
        }

        // Calculate real-time portfolio market value
        decimal positionsValue = 0;
        foreach (var pos in portfolio.Positions)
        {
            var latestBar = await _context.PriceBars
                .AsNoTracking()
                .Where(p => p.SymbolId == pos.SymbolId && p.Timeframe == Timeframe.Daily)
                .OrderByDescending(p => p.Timestamp)
                .FirstOrDefaultAsync(cancellationToken);

            pos.CurrentPrice = latestBar?.Close ?? pos.AveragePrice;
            positionsValue += pos.Quantity * pos.CurrentPrice;
        }

        decimal totalValue = portfolio.CashBalance + positionsValue;
        decimal totalPnL = totalValue - portfolio.InitialBalance;
        decimal totalPnLPct = portfolio.InitialBalance > 0 ? (totalPnL / portfolio.InitialBalance) * 100m : 0m;

        return new PaperPortfolioDto(
            portfolio.Id,
            portfolio.UserId,
            portfolio.Name,
            portfolio.InitialBalance,
            Math.Round(portfolio.CashBalance, 2),
            Math.Round(totalValue, 2),
            Math.Round(totalPnL, 2),
            Math.Round(totalPnLPct, 2),
            portfolio.IsAutoTradingEnabled,
            portfolio.AutoTradingMinScore,
            portfolio.AutoTradingMaxAllocationPercent
        );
    }

    public async Task<List<PaperPositionDto>> GetPositionsAsync(long portfolioId, CancellationToken cancellationToken = default)
    {
        var positions = await _context.PaperPositions
            .Include(p => p.Symbol)
            .Where(p => p.PortfolioId == portfolioId && p.Quantity > 0)
            .ToListAsync(cancellationToken);

        var result = new List<PaperPositionDto>();

        foreach (var pos in positions)
        {
            var latestBar = await _context.PriceBars
                .AsNoTracking()
                .Where(p => p.SymbolId == pos.SymbolId && p.Timeframe == Timeframe.Daily)
                .OrderByDescending(p => p.Timestamp)
                .FirstOrDefaultAsync(cancellationToken);

            decimal currentPrice = latestBar?.Close ?? pos.AveragePrice;
            decimal totalCost = pos.Quantity * pos.AveragePrice;
            decimal currentValue = pos.Quantity * currentPrice;
            decimal unrealizedPnL = currentValue - totalCost;
            decimal unrealizedPnLPct = totalCost > 0 ? (unrealizedPnL / totalCost) * 100m : 0m;

            result.Add(new PaperPositionDto(
                pos.Id,
                pos.SymbolId,
                pos.Symbol.Ticker,
                pos.Quantity,
                pos.AveragePrice,
                currentPrice,
                Math.Round(totalCost, 2),
                Math.Round(currentValue, 2),
                Math.Round(unrealizedPnL, 2),
                Math.Round(unrealizedPnLPct, 2)
            ));
        }

        return result;
    }

    public async Task<List<PaperTradeDto>> GetTradesAsync(long portfolioId, CancellationToken cancellationToken = default)
    {
        var trades = await _context.PaperTrades
            .AsNoTracking()
            .Include(t => t.Symbol)
            .Where(t => t.PortfolioId == portfolioId)
            .OrderByDescending(t => t.ExecutedAt)
            .ToListAsync(cancellationToken);

        return trades.Select(t => new PaperTradeDto(
            t.Id,
            t.SymbolId,
            t.Symbol.Ticker,
            t.Side,
            t.Quantity,
            t.Price,
            Math.Round(t.Quantity * t.Price, 2),
            t.RealizedPnL,
            t.Commission,
            t.ExecutedAt,
            t.SourceSignalId
        )).ToList();
    }

    public async Task<PaperTradeDto> ExecuteOrderAsync(CreatePaperOrderRequest request, CancellationToken cancellationToken = default)
    {
        if (request.Quantity <= 0 || request.Quantity != decimal.Truncate(request.Quantity)
            || string.IsNullOrWhiteSpace(request.Symbol) || !Enum.IsDefined(request.Side)
            || !Enum.IsDefined(request.Type) || request.ClientOrderId?.Length > 100)
            throw new ArgumentException("A valid symbol, side, type and positive whole-share quantity are required.");
        if (request.Type == OrderType.StopLoss)
            throw new ArgumentException("Manual stop orders require an intraday trigger feed and are not supported by this EOD simulator.");

        // 1. Idempotency check with ClientOrderId
        if (!string.IsNullOrWhiteSpace(request.ClientOrderId))
        {
            var existingOrder = await _context.PaperOrders
                .FirstOrDefaultAsync(o => o.PortfolioId == request.PortfolioId && o.ClientOrderId == request.ClientOrderId, cancellationToken);

            if (existingOrder != null)
            {
                var ticker = await _context.Symbols.Where(s => s.Id == existingOrder.SymbolId)
                    .Select(s => s.Ticker).SingleAsync(cancellationToken);
                if (!string.Equals(ticker, request.Symbol.Trim(), StringComparison.OrdinalIgnoreCase)
                    || existingOrder.Side != request.Side || existingOrder.Type != request.Type
                    || existingOrder.Quantity != request.Quantity || existingOrder.LimitPrice != request.LimitPrice)
                    throw new InvalidOperationException("ClientOrderId already belongs to a different order.");
                var existingTrade = await _context.PaperTrades
                    .Include(t => t.Symbol)
                    .FirstOrDefaultAsync(t => t.PaperOrderId == existingOrder.Id, cancellationToken);

                if (existingTrade == null)
                {
                    throw new InvalidOperationException("This order has no linked execution. It cannot be replayed as a new order.");
                }

                if (existingTrade != null)
                {
                    _logger.LogInformation("Idempotent order request '{ClientOrderId}' returned exact linked trade {TradeId}.", request.ClientOrderId, existingTrade.Id);
                    return new PaperTradeDto(
                        existingTrade.Id,
                        existingTrade.SymbolId,
                        existingTrade.Symbol.Ticker,
                        existingTrade.Side,
                        existingTrade.Quantity,
                        existingTrade.Price,
                        Math.Round(existingTrade.Quantity * existingTrade.Price, 2),
                        existingTrade.RealizedPnL,
                        existingTrade.Commission,
                        existingTrade.ExecutedAt,
                        existingTrade.SourceSignalId
                    );
                }
            }
        }

        var portfolio = await _context.PaperPortfolios
            .Include(p => p.Positions)
            .FirstOrDefaultAsync(p => p.Id == request.PortfolioId, cancellationToken);

        if (portfolio == null) throw new ArgumentException("Portfolio not found.");
        if (portfolio.IsForwardTest) throw new InvalidOperationException("Forward-test portfolios accept only scheduled orders.");

        var symbol = await _context.Symbols
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Ticker == request.Symbol.ToUpper(), cancellationToken);

        if (symbol == null) throw new ArgumentException($"Symbol '{request.Symbol}' not found.");

        // 2. Market price check and freshness guard (No fallback to 100)
        var latestBar = await _context.PriceBars
            .AsNoTracking()
            .Where(p => p.SymbolId == symbol.Id && p.Timeframe == Timeframe.Daily)
            .OrderByDescending(p => p.Timestamp)
            .FirstOrDefaultAsync(cancellationToken);

        if (latestBar == null)
        {
            throw new InvalidOperationException($"Market price for '{request.Symbol}' is unavailable. Order rejected.");
        }

        if (!_freshnessPolicy.IsFresh(latestBar))
        {
            throw new InvalidOperationException($"Market price for '{request.Symbol}' is stale ({latestBar.Timestamp:yyyy-MM-dd}). Order rejected.");
        }

        // 3. Price determination and limit order condition validation
        decimal marketPrice = latestBar.Close;
        decimal executionPrice;

        if (request.ExpectedPrice.HasValue)
        {
            var expected = request.ExpectedPrice.Value;
            if (expected <= 0 || Math.Abs(expected - marketPrice) > marketPrice * ExpectedPriceTolerance)
            {
                throw new InvalidOperationException(
                    $"Displayed price ({expected:F2}) does not match the current daily close for '{request.Symbol.ToUpperInvariant()}' " +
                    $"({marketPrice:F2}, session {latestBar.Timestamp:yyyy-MM-dd}). Order rejected; refresh the price and retry.");
            }
        }

        if (request.Type == OrderType.Limit)
        {
            if (!request.LimitPrice.HasValue || request.LimitPrice.Value <= 0)
            {
                throw new ArgumentException("Limit orders must specify a positive LimitPrice.");
            }

            decimal limitPrice = request.LimitPrice.Value;

            if (request.Side == OrderSide.Buy && marketPrice > limitPrice)
            {
                throw new InvalidOperationException($"Limit Buy rejected: current market price ({marketPrice:F2}) is higher than limit price ({limitPrice:F2}).");
            }

            if (request.Side == OrderSide.Sell && marketPrice < limitPrice)
            {
                throw new InvalidOperationException($"Limit Sell rejected: current market price ({marketPrice:F2}) is lower than limit price ({limitPrice:F2}).");
            }

            // Limit execution fills at marketPrice when condition is satisfied
            executionPrice = marketPrice;
        }
        else
        {
            executionPrice = marketPrice;
        }

        decimal totalOrderValue = executionPrice * request.Quantity;
        decimal commission = Math.Round(totalOrderValue * CommissionRate, 2);
        decimal realizedPnL = 0;

        if (request.Side == OrderSide.Buy)
        {
            var requiredCash = totalOrderValue + commission;
            if (portfolio.CashBalance < requiredCash)
            {
                throw new InvalidOperationException($"Insufficient cash balance ({portfolio.CashBalance:F2} TRY). Required: {requiredCash:F2} TRY.");
            }

            portfolio.CashBalance -= requiredCash;

            var existingPos = portfolio.Positions.FirstOrDefault(p => p.SymbolId == symbol.Id);
            if (existingPos != null)
            {
                var newQty = existingPos.Quantity + request.Quantity;
                // Entry commission is included in cost basis so it is not lost in realized PnL
                var newCost = (existingPos.Quantity * existingPos.AveragePrice) + totalOrderValue + commission;
                existingPos.AveragePrice = Math.Round(newCost / newQty, 4);
                existingPos.Quantity = newQty;
                existingPos.CurrentPrice = executionPrice;
            }
            else
            {
                portfolio.Positions.Add(new PaperPosition
                {
                    PortfolioId = portfolio.Id,
                    SymbolId = symbol.Id,
                    Quantity = request.Quantity,
                    AveragePrice = Math.Round((totalOrderValue + commission) / request.Quantity, 4),
                    CurrentPrice = executionPrice
                });
            }
        }
        else // Sell
        {
            var existingPos = portfolio.Positions.FirstOrDefault(p => p.SymbolId == symbol.Id);
            if (existingPos == null || existingPos.Quantity < request.Quantity)
            {
                throw new InvalidOperationException($"Insufficient position to sell. Available: {existingPos?.Quantity ?? 0} shares.");
            }

            realizedPnL = (executionPrice - existingPos.AveragePrice) * request.Quantity - commission;
            portfolio.CashBalance += (totalOrderValue - commission);
            existingPos.Quantity -= request.Quantity;
        }

        // 4. Persist PaperOrder
        var paperOrder = new PaperOrder
        {
            PortfolioId = portfolio.Id,
            SymbolId = symbol.Id,
            ClientOrderId = request.ClientOrderId,
            Side = request.Side,
            Type = request.Type,
            Status = OrderStatus.Filled,
            Quantity = request.Quantity,
            LimitPrice = request.LimitPrice,
            FilledPrice = executionPrice,
            FilledAt = _clock.GetUtcNow().UtcDateTime
        };
        _context.PaperOrders.Add(paperOrder);

        // 5. Persist PaperTrade
        var trade = new PaperTrade
        {
            PortfolioId = portfolio.Id,
            SymbolId = symbol.Id,
            PaperOrder = paperOrder,
            Side = request.Side,
            Quantity = request.Quantity,
            Price = executionPrice,
            RealizedPnL = Math.Round(realizedPnL, 2),
            Commission = Math.Round(commission, 2),
            ExecutedAt = _clock.GetUtcNow().UtcDateTime,
            SourceSignalId = paperOrder.SourceSignalId
        };

        _context.PaperTrades.Add(trade);
        await _context.SaveChangesAsync(cancellationToken);

        return new PaperTradeDto(
            trade.Id,
            symbol.Id,
            symbol.Ticker,
            trade.Side,
            trade.Quantity,
            trade.Price,
            Math.Round(totalOrderValue, 2),
            trade.RealizedPnL,
            trade.Commission,
            trade.ExecutedAt,
            trade.SourceSignalId
        );
    }

    public async Task AutoTradeScanAsync(long portfolioId, CancellationToken cancellationToken = default)
    {
        var portfolio = await _context.PaperPortfolios
            .Include(p => p.Positions)
            .FirstOrDefaultAsync(p => p.Id == portfolioId, cancellationToken);

        if (portfolio == null || !portfolio.IsAutoTradingEnabled) return;
        await QueueExitOrdersAsync(portfolio, cancellationToken);
        if (portfolio.CashBalance <= 0) return;

        decimal portfolioEquity = portfolio.CashBalance + portfolio.Positions.Sum(p => p.Quantity * p.CurrentPrice);
        int currentOpenPositions = portfolio.Positions.Count(p => p.Quantity > 0);
        int pendingBuyOrders = await _context.PaperOrders
            .CountAsync(o => o.PortfolioId == portfolio.Id && o.Side == OrderSide.Buy && (o.Status == OrderStatus.Pending || o.Status == OrderStatus.PendingNextSessionOpen), cancellationToken);

        // Forward Testing Safety Gates (Strictly enforced when portfolio.IsForwardTest is true)
        if (portfolio.IsForwardTest)
        {
            // Safety Gate 1: Universe coverage gate (>= 95% of active symbols must have valid bars for session)
            var activeSymbolsCount = await _context.Symbols.CountAsync(s => s.IsActive, cancellationToken);
            var latestSessionDate = await _context.MarketDataImports
                .Where(i => i.Status == MarketDataImportStatus.Success && i.IsCurrent)
                .OrderByDescending(i => i.SessionDate)
                .Select(i => (DateOnly?)i.SessionDate)
                .FirstOrDefaultAsync(cancellationToken);

            if (!latestSessionDate.HasValue || activeSymbolsCount == 0) return;
            if (latestSessionDate.HasValue && activeSymbolsCount > 0)
            {
                var sessionTimestamp = latestSessionDate.Value.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
                var validBarsCount = await _context.PriceBars
                    .CountAsync(p => p.Symbol.IsActive && p.Timeframe == Timeframe.Daily && p.Timestamp == sessionTimestamp, cancellationToken);

                decimal coverage = (decimal)validBarsCount / activeSymbolsCount;
                if (coverage < 0.95m)
                {
                    _logger.LogWarning("Auto trading safety gate: Universe coverage for session {SessionDate} is {Coverage:P1} (required >= 95%). Valid bars: {Valid}, Active: {Active}. Aborting trade generation.",
                        latestSessionDate.Value, coverage, validBarsCount, activeSymbolsCount);
                    return;
                }
            }

            // Safety Gate 2: Maximum loss from initial balance (3.0%; not a daily reset)
            if (portfolio.InitialBalance > 0 && (portfolio.InitialBalance - portfolioEquity) > (portfolio.InitialBalance * 0.03m))
            {
                _logger.LogWarning("Auto trading safety gate: Portfolio {PortfolioId} has hit the loss limit from initial balance (3.0%). Current equity: {Equity:N2}, Initial: {Init:N2}. Halting orders.",
                    portfolio.Id, portfolioEquity, portfolio.InitialBalance);
                return;
            }

            // Safety Gate 3: Max open positions limit (max 10 open positions including pending buys)
            if (currentOpenPositions + pendingBuyOrders >= 10)
            {
                _logger.LogInformation("Auto trading safety gate: Portfolio {PortfolioId} has reached max open positions limit (10).", portfolio.Id);
                return;
            }
        }

        var now = _clock.GetUtcNow().UtcDateTime;

        var candidateSignals = await _context.Signals
            .Include(s => s.Symbol)
            .Where(s => s.Score >= portfolio.AutoTradingMinScore 
                     && s.Timeframe == Timeframe.Daily 
                     && !s.IsSuperseded && (s.SignalType == SignalType.Buy || s.SignalType == SignalType.StrongBuy)
                     && s.ExpiresAt > now 
                     && s.Symbol.IsActive)
            .OrderByDescending(s => s.CreatedAt)
            .ToListAsync(cancellationToken);

        // Deduplicate: select strictly the latest signal per symbol
        var latestSignalsPerSymbol = candidateSignals
            .GroupBy(s => s.SymbolId)
            .Select(g => g.First())
            .Take(10)
            .ToList();

        foreach (var sig in latestSignalsPerSymbol)
        {
            if (currentOpenPositions + pendingBuyOrders >= 10)
            {
                _logger.LogInformation("Reached max open positions limit (10). Halting further order generation.");
                break;
            }

            // Position rule: skip if already holding a position in this symbol
            if (portfolio.Positions.Any(p => p.SymbolId == sig.SymbolId && p.Quantity > 0))
            {
                continue;
            }

            if (portfolio.IsForwardTest)
            {
                // Safety Gate 4: History gate (symbol must have >= 220 Daily bars in DB for stabilized EMA200 / indicators)
                var barCount = await _context.PriceBars
                    .CountAsync(p => p.SymbolId == sig.SymbolId && p.Timeframe == Timeframe.Daily, cancellationToken);
                if (barCount < 220)
                {
                    _logger.LogWarning("Auto paper trade skipped for {Ticker}: insufficient history ({Count} < 220 bars).", sig.Symbol.Ticker, barCount);
                    continue;
                }

                // Safety Gate 5: Corporate action warning gate (unacknowledged IndicatorContinuityWarning blocks trading)
                var hasUnackWarning = await _context.IndicatorContinuityWarnings
                    .AnyAsync(w => w.SymbolId == sig.SymbolId && !w.IsAcknowledged, cancellationToken);
                if (hasUnackWarning)
                {
                    _logger.LogWarning("Auto paper trade skipped for {Ticker}: unacknowledged corporate action warning exists.", sig.Symbol.Ticker);
                    continue;
                }
            }

            // Market data freshness check
            var latestBar = await _context.PriceBars
                .AsNoTracking()
                .Where(p => p.SymbolId == sig.SymbolId && p.Timeframe == Timeframe.Daily)
                .OrderByDescending(p => p.Timestamp)
                .FirstOrDefaultAsync(cancellationToken);

            if (latestBar == null || !_freshnessPolicy.IsFresh(latestBar))
            {
                _logger.LogWarning("Auto paper trade skipped for {Ticker}: underlying market data is stale.", sig.Symbol.Ticker);
                continue;
            }

            if (portfolio.IsForwardTest)
            {
                // Safety Gate 6: Liquidity filter (traded volume > 100k shares and traded value > 10M TRY on previous session)
                var statsDate = sig.SourceSessionDate ?? DateOnly.FromDateTime(latestBar.Timestamp);
                var latestStats = await _context.DailyInstrumentMarketStats
                    .AsNoTracking()
                    .FirstOrDefaultAsync(s => s.SymbolId == sig.SymbolId && s.SessionDate == statsDate, cancellationToken);

                decimal tradedVolume = latestStats?.TotalTradedVolume ?? latestBar.Volume;
                decimal tradedValue = latestStats?.TotalTradedValue ?? (latestBar.Close * latestBar.Volume);

                if (tradedVolume <= 100_000 || tradedValue <= 10_000_000m)
                {
                    _logger.LogWarning("Auto paper trade skipped for {Ticker}: failed liquidity filter (Volume: {Vol:N0} <= 100k or Value: {Val:N0} <= 10M TRY).",
                        sig.Symbol.Ticker, tradedVolume, tradedValue);
                    continue;
                }
            }

            // Sizing based on portfolio equity and allocation limits (capped strictly at max 10%)
            decimal maxAllocPercent = Math.Min(10.0m, portfolio.AutoTradingMaxAllocationPercent);
            decimal maxAllocation = Math.Min(portfolio.CashBalance, portfolioEquity * (maxAllocPercent / 100.0m));
            if (maxAllocation <= 0 || sig.Price <= 0) continue;

            decimal shares = Math.Floor(maxAllocation / sig.Price);
            if (shares <= 0) continue;

            // Deterministic ClientOrderId: AUTO-{PortfolioId}-{SignalId} to guarantee idempotency across scan cycles
            var clientOrderId = $"AUTO-{portfolio.Id}-{sig.Id}";

            // Idempotency: check if pending or filled order already exists for this clientOrderId
            var existingOrder = await _context.PaperOrders
                .FirstOrDefaultAsync(o => o.PortfolioId == portfolio.Id && o.ClientOrderId == clientOrderId, cancellationToken);

            if (existingOrder != null)
            {
                continue;
            }

            try
            {
                var sigSessionDate = sig.SourceSessionDate ?? DateOnly.FromDateTime(latestBar.Timestamp);
                var targetExecutionDate = _sessionCalendar?.GetNextTradingDay(sigSessionDate) ?? sigSessionDate.AddDays(1);

                // Precommit before the target open; reconciliation happens after bulletin publication.
                var targetOpen = _sessionCalendar?.GetSessionOpenUtc(targetExecutionDate)
                    ?? targetExecutionDate.ToDateTime(new TimeOnly(7, 0), DateTimeKind.Utc);
                if (_clock.GetUtcNow().UtcDateTime >= targetOpen) continue;
                var pendingOrder = new PaperOrder
                {
                    PortfolioId = portfolio.Id,
                    SymbolId = sig.SymbolId,
                    ClientOrderId = clientOrderId,
                    CreatedAt = _clock.GetUtcNow().UtcDateTime,
                    Side = OrderSide.Buy,
                    Type = OrderType.Market,
                    Status = OrderStatus.PendingNextSessionOpen,
                    Quantity = shares,
                    TargetPrice = sig.TakeProfit1,
                    StopLossPrice = sig.StopLoss,
                    SourceSignalId = sig.Id,
                    SignalSessionDate = sigSessionDate,
                    TargetExecutionSessionDate = targetExecutionDate
                };

                _context.PaperOrders.Add(pendingOrder);
                await _context.SaveChangesAsync(cancellationToken);
                pendingBuyOrders++;

                _logger.LogInformation("Auto Paper Trade queued (PendingNextSessionOpen) for {Ticker} ({Shares} shares, SignalSession: {SignalSession}, TargetSession: {TargetSession}, ClientOrderId: {ClientOrderId})",
                    sig.Symbol.Ticker, shares, sigSessionDate, targetExecutionDate, clientOrderId);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Auto paper trade queueing failed for {Ticker} (ClientOrderId: {ClientOrderId})", sig.Symbol.Ticker, clientOrderId);
            }
        }
    }

    private async Task QueueExitOrdersAsync(PaperPortfolio portfolio, CancellationToken cancellationToken)
    {
        // EOD stop/target decisions precommit a sell at the NEXT session open.
        // No intraday price ordering is inferred from daily high/low.
        foreach (var position in portfolio.Positions.Where(p => p.Quantity > 0))
        {
            var bar = await _context.PriceBars.AsNoTracking()
                .Where(b => b.SymbolId == position.SymbolId && b.Timeframe == Timeframe.Daily)
                .OrderByDescending(b => b.Timestamp).FirstOrDefaultAsync(cancellationToken);
            if (bar == null || !_freshnessPolicy.IsFresh(bar)) continue;
            var session = DateOnly.FromDateTime(bar.Timestamp);
            var target = _sessionCalendar?.GetNextTradingDay(session) ?? session.AddDays(1);
            var open = _sessionCalendar?.GetSessionOpenUtc(target) ?? target.ToDateTime(new TimeOnly(7, 0), DateTimeKind.Utc);
            var publication = _sessionCalendar?.GetBulletinPublicationTimeUtc(session) ?? session.ToDateTime(new TimeOnly(15, 25), DateTimeKind.Utc);
            var now = _clock.GetUtcNow().UtcDateTime;
            if (now < publication || now >= open) continue;
            var entry = await _context.PaperOrders.AsNoTracking()
                .Where(o => o.PortfolioId == portfolio.Id && o.SymbolId == position.SymbolId && o.Side == OrderSide.Buy && o.Status == OrderStatus.Filled)
                .OrderByDescending(o => o.Id).FirstOrDefaultAsync(cancellationToken);
            if (entry == null) continue;
            if (!(entry.StopLossPrice > 0 && bar.Close <= entry.StopLossPrice)
                && !(entry.TargetPrice > 0 && bar.Close >= entry.TargetPrice)) continue;
            var key = $"EXIT-{portfolio.Id}-{position.SymbolId}-{session:yyyyMMdd}";
            if (await _context.PaperOrders.AnyAsync(o => o.PortfolioId == portfolio.Id && o.ClientOrderId == key, cancellationToken)) continue;
            _context.PaperOrders.Add(new PaperOrder
            {
                PortfolioId = portfolio.Id, SymbolId = position.SymbolId, Quantity = position.Quantity,
                Side = OrderSide.Sell, Type = OrderType.Market, Status = OrderStatus.PendingNextSessionOpen,
                ClientOrderId = key, CreatedAt = now, SignalSessionDate = session,
                TargetExecutionSessionDate = target, SourceSignalId = entry.SourceSignalId
            });
        }
        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task<int> ExecutePendingOrdersForSessionAsync(DateOnly sessionDate, CancellationToken cancellationToken = default)
    {
        // Strictly execute only orders targeted for this specific session date
        var pendingOrders = await _context.PaperOrders
            .Include(o => o.Portfolio)
            .ThenInclude(p => p.Positions)
            .Include(o => o.Symbol)
            .Where(o => o.Status == OrderStatus.PendingNextSessionOpen && o.TargetExecutionSessionDate == sessionDate)
            .OrderBy(o => o.Id)
            .ToListAsync(cancellationToken);

        var publishedAt = _sessionCalendar?.GetBulletinPublicationTimeUtc(sessionDate)
            ?? sessionDate.ToDateTime(new TimeOnly(15, 25), DateTimeKind.Utc);
        if (_clock.GetUtcNow().UtcDateTime < publishedAt) return 0;

        int filledCount = 0;
        var barTimestampUtc = sessionDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        DateTime fillTimestampUtc;
        if (_sessionCalendar != null)
        {
            fillTimestampUtc = _sessionCalendar.GetSessionOpenUtc(sessionDate);
        }
        else
        {
            var localOpen = sessionDate.ToDateTime(new TimeOnly(10, 0, 0));
            try
            {
                var tz = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");
                fillTimestampUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(localOpen, DateTimeKind.Unspecified), tz);
            }
            catch
            {
                fillTimestampUtc = DateTime.SpecifyKind(localOpen.AddHours(-3), DateTimeKind.Utc);
            }
        }

        foreach (var order in pendingOrders)
        {
            var publicationUtc = _sessionCalendar?.GetBulletinPublicationTimeUtc(sessionDate)
                ?? barTimestampUtc.AddHours(15).AddMinutes(25);
            if (_clock.GetUtcNow().UtcDateTime < publicationUtc) continue;
            if (order.CreatedAt >= fillTimestampUtc || !Enum.IsDefined(order.Side) || order.Quantity <= 0)
            {
                order.Status = OrderStatus.Cancelled;
                order.CancellationReason = "Order was not committed before session open or is invalid.";
                continue;
            }
            var bar = await _context.PriceBars
                .AsNoTracking()
                .FirstOrDefaultAsync(b => b.SymbolId == order.SymbolId && b.Timeframe == Timeframe.Daily && b.Timestamp == barTimestampUtc, cancellationToken);

            var stats = await _context.DailyInstrumentMarketStats
                .AsNoTracking()
                .FirstOrDefaultAsync(s => s.SymbolId == order.SymbolId && s.SessionDate == sessionDate, cancellationToken);

            if (stats?.Suspended == true || bar == null || bar.Open <= 0)
            {
                _logger.LogInformation("Order {OrderId} for {Ticker} cannot fill on target session {SessionDate}: suspended or no valid open price. Order expired (no T+2 carry).",
                    order.Id, order.Symbol.Ticker, sessionDate);
                order.Status = OrderStatus.Expired;
                order.CancellationReason = stats?.Suspended == true
                    ? "Symbol was suspended on target execution session (no T+2 carry)."
                    : "No valid opening price on target execution session (no T+2 carry).";
                continue;
            }

            decimal fillPrice = bar.Open;
            decimal realizedPnL = 0;
            if (order.Side == OrderSide.Sell)
            {
                var held = order.Portfolio.Positions.FirstOrDefault(p => p.SymbolId == order.SymbolId);
                if (held == null || held.Quantity < order.Quantity)
                {
                    order.Status = OrderStatus.Cancelled;
                    order.CancellationReason = "Insufficient position quantity.";
                    continue;
                }
                decimal proceeds = order.Quantity * fillPrice - Math.Round(order.Quantity * fillPrice * CommissionRate, 2);
                realizedPnL = proceeds - order.Quantity * held.AveragePrice;
                order.Portfolio.CashBalance += proceeds;
                held.Quantity -= order.Quantity;
                held.CurrentPrice = bar.Close;
            }
            else
            {
            decimal totalCost = (order.Quantity * fillPrice) + Math.Round(order.Quantity * fillPrice * CommissionRate, 2);

            if (order.Portfolio.CashBalance < totalCost)
            {
                _logger.LogWarning("Order {OrderId} cancelled due to insufficient cash balance (Required: {Cost}, Available: {Balance}).",
                    order.Id, totalCost, order.Portfolio.CashBalance);
                order.Status = OrderStatus.Cancelled;
                order.CancellationReason = $"Insufficient cash balance (Required: {totalCost:N2}, Available: {order.Portfolio.CashBalance:N2}).";
                continue;
            }

            // Deduct cash
            order.Portfolio.CashBalance -= totalCost;

            // Upsert position
            var position = order.Portfolio.Positions.FirstOrDefault(p => p.SymbolId == order.SymbolId);
            if (position == null)
            {
                position = new PaperPosition
                {
                    PortfolioId = order.PortfolioId,
                    SymbolId = order.SymbolId,
                    Quantity = order.Quantity,
                    AveragePrice = Math.Round(totalCost / order.Quantity, 4),
                    CurrentPrice = bar.Close
                };
                _context.PaperPositions.Add(position);
                order.Portfolio.Positions.Add(position);
            }
            else
            {
                var oldQty = position.Quantity;
                var newQty = oldQty + order.Quantity;
                position.AveragePrice = Math.Round(((oldQty * position.AveragePrice) + totalCost) / newQty, 4);
                position.Quantity = newQty;
                position.CurrentPrice = bar.Close;
            }

            }

            // Create trade
            var trade = new PaperTrade
            {
                PortfolioId = order.PortfolioId,
                SymbolId = order.SymbolId,
                PaperOrderId = order.Id,
                Side = order.Side,
                Quantity = order.Quantity,
                Price = fillPrice,
                RealizedPnL = Math.Round(realizedPnL, 2),
                Commission = Math.Round(order.Quantity * fillPrice * CommissionRate, 2),
                ExecutedAt = _clock.GetUtcNow().UtcDateTime,
                SourceSignalId = order.SourceSignalId
            };
            _context.PaperTrades.Add(trade);

            order.Status = OrderStatus.Filled;
            order.FilledPrice = fillPrice;
            order.FilledAt = trade.ExecutedAt;
            order.ExecutedSessionDate = sessionDate;
            filledCount++;

            _logger.LogInformation("Filled pending T+1 paper order {OrderId} for {Ticker} ({Shares} shares at official OPEN {Price} TL on session {SessionDate})",
                order.Id, order.Symbol.Ticker, order.Quantity, fillPrice, sessionDate);
        }

        // Also update current prices for all open positions of active portfolios to session close
        var activePositions = await _context.PaperPositions
            .Include(p => p.Portfolio)
            .Where(p => p.Quantity > 0)
            .ToListAsync(cancellationToken);

        foreach (var pos in activePositions)
        {
            var bar = await _context.PriceBars
                .AsNoTracking()
                .FirstOrDefaultAsync(b => b.SymbolId == pos.SymbolId && b.Timeframe == Timeframe.Daily && b.Timestamp == barTimestampUtc, cancellationToken);

            if (bar != null && bar.Close > 0)
            {
                pos.CurrentPrice = bar.Close;
            }
        }

        await _context.SaveChangesAsync(cancellationToken);
        return filledCount;
    }

    public async Task<PaperPortfolioDto> GetOrCreateForwardTestPortfolioAsync(long userId, CancellationToken cancellationToken = default)
    {
        var portfolio = await _context.PaperPortfolios
            .Include(p => p.Positions)
            .ThenInclude(pos => pos.Symbol)
            .FirstOrDefaultAsync(p => p.UserId == userId && p.IsForwardTest, cancellationToken);

        if (portfolio == null)
        {
            portfolio = new PaperPortfolio
            {
                UserId = userId,
                Name = "BIST Zero-Cost Forward Test Portfolio",
                InitialBalance = 100000m,
                CashBalance = 100000m,
                IsAutoTradingEnabled = true,
                IsForwardTest = true,
                ForwardTestStartDate = DateOnly.FromDateTime(_clock.GetUtcNow().UtcDateTime),
                AutoTradingMinScore = 75,
                AutoTradingMaxAllocationPercent = 10.0m
            };

            _context.PaperPortfolios.Add(portfolio);
            try { await _context.SaveChangesAsync(cancellationToken); }
            catch (DbUpdateException)
            {
                // The unique owner/kind key arbitrates concurrent first requests.
                _context.PaperPortfolios.Remove(portfolio); // Added -> Detached
                var winner = await _context.PaperPortfolios.Include(p => p.Positions).ThenInclude(p => p.Symbol)
                    .FirstOrDefaultAsync(p => p.UserId == userId && p.IsForwardTest == portfolio.IsForwardTest, cancellationToken);
                if (winner == null) throw;
                portfolio = winner;
            }
        }

        decimal positionsValue = 0;
        foreach (var pos in portfolio.Positions)
        {
            positionsValue += pos.Quantity * pos.CurrentPrice;
        }

        decimal totalValue = portfolio.CashBalance + positionsValue;
        decimal totalPnL = totalValue - portfolio.InitialBalance;
        decimal totalPnLPercent = portfolio.InitialBalance > 0 ? Math.Round((totalPnL / portfolio.InitialBalance) * 100m, 2) : 0m;

        return new PaperPortfolioDto(
            portfolio.Id,
            portfolio.UserId,
            portfolio.Name,
            portfolio.InitialBalance,
            portfolio.CashBalance,
            totalValue,
            totalPnL,
            totalPnLPercent,
            portfolio.IsAutoTradingEnabled,
            portfolio.AutoTradingMinScore,
            portfolio.AutoTradingMaxAllocationPercent
        );
    }
}
