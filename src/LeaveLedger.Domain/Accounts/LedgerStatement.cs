namespace LeaveLedger.Domain.Accounts;

public sealed record StatementLine(LedgerEntry Entry, decimal RunningBalance);

public sealed record Statement(decimal OpeningBalance, decimal ClosingBalance, IReadOnlyList<StatementLine> Lines);

public sealed record YearTotals(int Year, decimal Accrued, decimal Taken, decimal Forfeited, decimal Expired);

/// <summary>Turns ledger entries into a statement with a running balance, and totals per year.</summary>
public static class LedgerStatement
{
    /// <summary>
    /// Entries in date order (posting order within a day) with the balance after each one. The opening
    /// balance covers everything before <paramref name="from"/>. The kind filter only hides lines; the
    /// running balance always includes every entry.
    /// </summary>
    public static Statement Build(IEnumerable<LedgerEntry> entries, DateOnly? from = null, DateOnly? to = null, LedgerEntryKind? kind = null)
    {
        var ordered = entries.OrderBy(e => e.EffectiveDate).ThenBy(e => e.PostedAt).ThenBy(e => e.Id).ToList();
        var opening = 0m;
        var running = 0m;
        var lines = new List<StatementLine>();
        foreach (var entry in ordered)
        {
            if (to is { } end && entry.EffectiveDate > end)
            {
                break;
            }

            running += entry.Days;
            if (from is { } start && entry.EffectiveDate < start)
            {
                opening = running;
                continue;
            }

            if (kind is null || entry.Kind == kind)
            {
                lines.Add(new StatementLine(entry, running));
            }
        }

        return new Statement(opening, running, lines);
    }

    /// <summary>Totals by the year of the effective date. Taken is net of cancelled leave and shown as a positive number.</summary>
    public static YearTotals TotalsFor(IEnumerable<LedgerEntry> entries, int year)
    {
        var inYear = entries.Where(e => e.EffectiveDate.Year == year).ToList();
        decimal Sum(params LedgerEntryKind[] kinds) => inYear.Where(e => kinds.Contains(e.Kind)).Sum(e => e.Days);
        return new YearTotals(
            year,
            Sum(LedgerEntryKind.Accrual),
            -Sum(LedgerEntryKind.Taken, LedgerEntryKind.Restored),
            -Sum(LedgerEntryKind.Forfeited),
            -Sum(LedgerEntryKind.Expired));
    }
}
