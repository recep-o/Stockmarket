using BistQuant.Application.Common.Interfaces;
using BistQuant.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace BistQuant.Infrastructure.Persistence;

public static class MarketDataMaintenance
{
    // Explicit upgrade repair for metadata written by older out-of-order import code.
    // Uses imported bulletin membership; it does not infer listings or price adjustments.
    public static async Task ReconcileAsync(BistQuantDbContext db, ICorporateActionAdjustmentService actions,
        CancellationToken cancellationToken = default)
    {
        var latest = await db.MarketDataImports.Where(i => i.IsCurrent && i.Status == MarketDataImportStatus.Success)
            .Select(i => (DateOnly?)i.SessionDate).MaxAsync(cancellationToken);
        if (!latest.HasValue) return;
        var lastSeen = await db.DailyInstrumentMarketStats.GroupBy(s => s.SymbolId)
            .Select(g => new { Id = g.Key, Last = g.Max(s => s.SessionDate) })
            .ToDictionaryAsync(s => s.Id, cancellationToken);
        var symbols = await db.Symbols.Where(s => s.Market.Code == "BIST").ToListAsync(cancellationToken);
        foreach (var symbol in symbols)
        {
            if (!lastSeen.TryGetValue(symbol.Id, out var seen)) continue;
            symbol.LastSeenInBulletinDate = seen.Last;
            symbol.IsActive = seen.Last == latest.Value;
        }
        await db.SaveChangesAsync(cancellationToken);
        await actions.ReconcileStoredEventsAsync(cancellationToken);
    }
}
