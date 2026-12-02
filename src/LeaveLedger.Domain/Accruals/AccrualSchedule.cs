using LeaveLedger.Domain.Common;

namespace LeaveLedger.Domain.Accruals;

/// <summary>Decides which months the scheduled job should process.</summary>
public static class AccrualSchedule
{
    public const int MaxCatchUpMonths = 12;

    /// <summary>A month can be processed once it has ended.</summary>
    public static bool HasEnded(YearMonth month, DateOnly today) => month.LastDay < today;

    /// <summary>
    /// The ended months after the last processed one, oldest first, up to the previous month. Without
    /// an earlier run only the previous month is due. At most <see cref="MaxCatchUpMonths"/> months are returned.
    /// </summary>
    public static IReadOnlyList<YearMonth> DueMonths(DateOnly today, YearMonth? lastProcessed)
    {
        var previous = YearMonth.Of(today).Previous();
        var first = lastProcessed is { } last ? last.Next() : previous;
        var earliest = previous.AddMonths(-(MaxCatchUpMonths - 1));
        if (first < earliest)
        {
            first = earliest;
        }

        var months = new List<YearMonth>();
        for (var month = first; month <= previous; month = month.Next())
        {
            months.Add(month);
        }

        return months;
    }
}
