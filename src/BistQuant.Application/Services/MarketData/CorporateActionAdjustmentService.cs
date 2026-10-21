using BistQuant.Application.Common.Interfaces;
using BistQuant.Domain.Entities;
using BistQuant.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace BistQuant.Application.Services.MarketData;

public class CorporateActionAdjustmentService(IApplicationDbContext context, IConfiguration configuration,
    ILogger<CorporateActionAdjustmentService> logger) : ICorporateActionAdjustmentService
{
    public async Task ProcessCorporateActionsAsync(DateOnly sessionDate, IReadOnlyList<BistBulletinEquityRecord> records,
        CancellationToken cancellationToken = default)
    {
        RejectUnsupportedAdjustment();
        foreach (var record in records.Where(r => !string.IsNullOrWhiteSpace(r.CorporateAction)))
        {
            var id = await context.Symbols.Where(s => s.Ticker == record.Ticker)
                .Select(s => (int?)s.Id).FirstOrDefaultAsync(cancellationToken);
            if (id.HasValue)
                await RecordWarningAsync(id.Value, sessionDate, record.CorporateAction!, record.PreviousLastPrice, cancellationToken);
        }
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task ReconcileStoredEventsAsync(CancellationToken cancellationToken = default)
    {
        RejectUnsupportedAdjustment();
        var events = await context.DailyInstrumentMarketStats.AsNoTracking()
            .Where(s => s.CorporateActionRaw != null && s.CorporateActionRaw.Trim() != "")
            .OrderBy(s => s.SessionDate).ToListAsync(cancellationToken);
        foreach (var item in events)
            await RecordWarningAsync(item.SymbolId, item.SessionDate, item.CorporateActionRaw!, item.PreviousLastPrice, cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
    }

    private void RejectUnsupportedAdjustment()
    {
        if (configuration.GetValue<bool>("CorporateActions:AutomaticAdjustmentEnabled", false))
            throw new InvalidOperationException("Automatic corporate-action adjustment is unsupported: verified full OHLC factors are required. Disable CorporateActions:AutomaticAdjustmentEnabled and review raw-history warnings.");
    }

    private async Task RecordWarningAsync(int symbolId, DateOnly date, string action, decimal? reportedClose, CancellationToken token)
    {
        var boundary = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var rawClose = await context.PriceBars.AsNoTracking()
            .Where(b => b.SymbolId == symbolId && b.Timeframe == Timeframe.Daily && b.Timestamp < boundary)
            .OrderByDescending(b => b.Timestamp).Select(b => (decimal?)b.Close).FirstOrDefaultAsync(token);
        var warning = await context.IndicatorContinuityWarnings
            .FirstOrDefaultAsync(w => w.SymbolId == symbolId && w.SessionDate == date, token);
        if (warning != null && warning.CorporateActionRaw == action &&
            warning.PreviousCloseReported == (reportedClose ?? 0) && warning.PreviousRawCloseInDb == (rawClose ?? 0)) return;
        if (warning == null)
        {
            warning = new IndicatorContinuityWarning { SymbolId = symbolId, SessionDate = date };
            context.IndicatorContinuityWarnings.Add(warning);
        }
        warning.CorporateActionRaw = action;
        warning.PreviousCloseReported = reportedClose ?? 0;
        warning.PreviousRawCloseInDb = rawClose ?? 0;
        warning.IsAcknowledged = false;
        // Equal reported/raw previous close does not prove that the history is adjusted.
        warning.WarningMessage = $"Bulletin corporate-action code '{action}' on {date}. Raw OHLC history is unadjusted; review the official event before using this series. Previous reported close: {reportedClose?.ToString() ?? "unavailable"}; previous raw close: {rawClose?.ToString() ?? "unavailable"}.";
        logger.LogWarning("Corporate action requires review: symbol {SymbolId}, session {Date}, code {Action}", symbolId, date, action);
    }
}
