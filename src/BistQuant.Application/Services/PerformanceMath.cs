namespace BistQuant.Application.Services;

public static class PerformanceMath
{
    /// <summary>Returns null when undefined or outside the persisted decimal(10,4) range.</summary>
    public static decimal? AnnualizedReturn(decimal initial, decimal final, double days)
    {
        if (initial <= 0 || final < 0 || !double.IsFinite(days) || days <= 0) return null;
        if (final == 0) return -100m;
        var result = (Math.Pow((double)final / (double)initial, 365.0 / Math.Max(1, days)) - 1) * 100;
        if (!double.IsFinite(result) || result >= 999999.995 || result < -100) return null;
        return Math.Round((decimal)result, 2);
    }
}
