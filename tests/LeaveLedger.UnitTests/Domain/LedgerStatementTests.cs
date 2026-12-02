using LeaveLedger.Domain.Accounts;
using LeaveLedger.Domain.Common;
using static LeaveLedger.UnitTests.TestData;

namespace LeaveLedger.UnitTests.Domain;

public class LedgerStatementTests
{
    /// <summary>
    /// Builds an account whose entries are posted out of date order: approved leave for April is
    /// posted before the February and March accruals.
    /// </summary>
    private static LeaveAccount History()
    {
        var account = new LeaveAccount(1, 1);
        account.Accrue(January, 2m, Now);
        account.Reserve(1.5m);
        account.Take(1, 1.5m, new DateOnly(2026, 4, 6), Rules(), Now.AddMinutes(1));
        account.Accrue(new YearMonth(2026, 2), 2m, Now.AddMinutes(2));
        account.Accrue(new YearMonth(2026, 3), 2m, Now.AddMinutes(3));
        return account;
    }

    [Fact]
    public void Lines_are_in_date_order_with_a_running_balance()
    {
        var statement = LedgerStatement.Build(History().Entries);

        Assert.Equal(
            [(LedgerEntryKind.Accrual, 2m), (LedgerEntryKind.Accrual, 4m), (LedgerEntryKind.Accrual, 6m), (LedgerEntryKind.Taken, 4.5m)],
            statement.Lines.Select(l => (l.Entry.Kind, l.RunningBalance)));
        Assert.Equal((0m, 4.5m), (statement.OpeningBalance, statement.ClosingBalance));
    }

    [Fact]
    public void From_gives_an_opening_balance()
    {
        var statement = LedgerStatement.Build(History().Entries, from: new DateOnly(2026, 3, 1));

        Assert.Equal(4m, statement.OpeningBalance);
        Assert.Equal([new DateOnly(2026, 3, 31), new DateOnly(2026, 4, 6)], statement.Lines.Select(l => l.Entry.EffectiveDate));
        Assert.Equal(4.5m, statement.ClosingBalance);
    }

    [Fact]
    public void To_stops_at_the_closing_date()
    {
        var statement = LedgerStatement.Build(History().Entries, to: new DateOnly(2026, 3, 31));

        Assert.Equal(3, statement.Lines.Count);
        Assert.Equal(6m, statement.ClosingBalance);
    }

    [Fact]
    public void Kind_filter_hides_lines_but_keeps_the_running_balance()
    {
        var statement = LedgerStatement.Build(History().Entries, kind: LedgerEntryKind.Taken);

        var line = Assert.Single(statement.Lines);
        Assert.Equal((-1.5m, 4.5m), (line.Entry.Days, line.RunningBalance));
    }

    [Fact]
    public void Entries_on_the_same_day_keep_their_posting_order()
    {
        var account = new LeaveAccount(1, 1);
        account.Accrue(new YearMonth(2025, 12), 8m, Now);
        account.CloseYear(2025, Rules(limit: 5m), Now.AddMinutes(1));

        var statement = LedgerStatement.Build(account.Entries);

        Assert.Equal([8m, 5m], statement.Lines.Select(l => l.RunningBalance));
    }

    [Fact]
    public void An_empty_ledger_has_zero_balances()
    {
        var statement = LedgerStatement.Build([], new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31));

        Assert.Equal((0m, 0m), (statement.OpeningBalance, statement.ClosingBalance));
        Assert.Empty(statement.Lines);
    }

    [Fact]
    public void Year_totals_net_cancelled_leave_and_show_debits_as_positive()
    {
        var account = new LeaveAccount(1, 1);
        account.Accrue(new YearMonth(2025, 12), 9m, Now);
        account.CloseYear(2025, Rules(limit: 5m, expiryMonths: 3), Now);
        account.Accrue(January, 2m, Now);
        account.Reserve(3m);
        account.Take(1, 2m, new DateOnly(2026, 2, 2), Rules(), Now);
        account.Take(2, 1m, new DateOnly(2026, 2, 9), Rules(), Now);
        account.Restore(2, 1m, new DateOnly(2026, 2, 9), Now);
        account.ExpireCarryOver(new DateOnly(2026, 3, 31), Rules(), Now);

        var totals2026 = LedgerStatement.TotalsFor(account.Entries, 2026);
        var totals2025 = LedgerStatement.TotalsFor(account.Entries, 2025);

        Assert.Equal(new YearTotals(2026, 2m, 2m, 0m, 3m), totals2026);
        Assert.Equal(new YearTotals(2025, 9m, 0m, 4m, 0m), totals2025);
    }
}
