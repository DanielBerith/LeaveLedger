using LeaveLedger.Domain.Accounts;
using LeaveLedger.Domain.Common;
using LeaveLedger.Domain.LeaveTypes;
using static LeaveLedger.UnitTests.TestData;

namespace LeaveLedger.UnitTests.Domain;

public class LeaveAccountAccrualTests
{
    [Fact]
    public void Accrual_posts_an_entry_at_the_end_of_the_month()
    {
        var account = new LeaveAccount(1, 2);

        var entry = account.Accrue(new YearMonth(2026, 2), 1.75m, Now);

        Assert.Equal((LedgerEntryKind.Accrual, 1.75m, new DateOnly(2026, 2, 28), 202602), (entry.Kind, entry.Days, entry.EffectiveDate, entry.Period));
        Assert.Equal("Accrual for 2026-02", entry.Description);
        Assert.Equal(Now, entry.PostedAt);
        Assert.Equal(1.75m, account.Balance);
        Assert.Equal(new YearMonth(2026, 2), account.LastAccruedMonth);
    }

    [Fact]
    public void The_same_month_is_never_accrued_twice()
    {
        var account = Account(balance: 1.5m);

        var exception = Assert.Throws<BusinessRuleException>(() => account.Accrue(January, 1.5m, Now));

        Assert.Equal("already_accrued", exception.Code);
        Assert.Equal(1.5m, account.Balance);
        Assert.Single(account.Entries);
    }

    [Fact]
    public void An_earlier_month_cannot_be_accrued_after_a_later_one()
    {
        var account = Account();

        Assert.Equal("already_accrued", Assert.Throws<BusinessRuleException>(() => account.Accrue(January.Previous(), 1m, Now)).Code);
        Assert.True(account.HasAccrued(January.Previous()));
        Assert.False(account.HasAccrued(January.Next()));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("0.001")]
    public void Accrued_days_must_be_positive_hundredths(string days)
    {
        var account = new LeaveAccount(1, 1);

        Assert.Throws<BusinessRuleException>(() => account.Accrue(January, decimal.Parse(days, System.Globalization.CultureInfo.InvariantCulture), Now));
    }

    [Fact]
    public void A_new_year_needs_the_previous_year_closed()
    {
        var account = new LeaveAccount(1, 1);
        account.Accrue(new YearMonth(2025, 11), 1m, Now);

        var exception = Assert.Throws<BusinessRuleException>(() => account.Accrue(January, 1m, Now));

        Assert.Equal("previous_year_open", exception.Code);
        Assert.True(account.HasOpenYearBefore(January));
    }

    [Fact]
    public void After_closing_the_year_the_next_year_accrues()
    {
        var account = new LeaveAccount(1, 1);
        account.Accrue(new YearMonth(2025, 12), 1m, Now);
        account.CloseYear(2025, Rules(), Now);

        account.Accrue(January, 1m, Now);

        Assert.Equal(2m, account.Balance);
        Assert.False(account.HasOpenYearBefore(January.Next()));
    }

    [Fact]
    public void A_closed_year_cannot_accrue()
    {
        var account = new LeaveAccount(1, 1);
        account.CloseYear(2026, Rules(), Now);

        Assert.Equal("year_closed", Assert.Throws<BusinessRuleException>(() => account.Accrue(new YearMonth(2026, 12), 1m, Now)).Code);
    }
}

public class LeaveAccountRequestTests
{
    [Fact]
    public void Reserving_holds_days_without_touching_the_balance()
    {
        var account = Account(balance: 10m);

        account.Reserve(3m);

        Assert.Equal((10m, 3m, 7m), (account.Balance, account.PendingDays, account.Available));
    }

    [Fact]
    public void Reserving_more_than_is_available_is_refused()
    {
        var account = Account(balance: 10m);
        account.Reserve(8m);

        var exception = Assert.Throws<BusinessRuleException>(() => account.Reserve(2.5m));

        Assert.Equal("insufficient_balance", exception.Code);
        Assert.Equal("2.5 days are needed but only 2 are available.", exception.Message);
        Assert.Equal(8m, account.PendingDays);
    }

    [Fact]
    public void All_available_days_can_be_reserved()
    {
        var account = Account(balance: 2.5m);

        account.Reserve(2.5m);

        Assert.Equal(0m, account.Available);
    }

    [Fact]
    public void Releasing_gives_back_pending_days()
    {
        var account = Account();
        account.Reserve(4m);

        account.Release(4m);

        Assert.Equal(0m, account.PendingDays);
        Assert.Throws<InvalidOperationException>(() => account.Release(1m));
    }

    [Fact]
    public void Taking_moves_days_from_pending_to_the_ledger()
    {
        var account = Account(balance: 10m);
        account.Reserve(3m);

        var entry = account.Take(42, 3m, NextMonday, Rules(), Now);

        Assert.Equal((10m - 3m, 0m), (account.Balance, account.PendingDays));
        Assert.Equal((LedgerEntryKind.Taken, -3m, NextMonday, 42, (int?)null), (entry.Kind, entry.Days, entry.EffectiveDate, entry.LeaveRequestId, entry.Period));
        Assert.Equal("Leave request 42", entry.Description);
    }

    [Fact]
    public void Taking_days_that_were_never_reserved_is_a_programming_error()
    {
        var account = Account();

        Assert.Throws<InvalidOperationException>(() => account.Take(1, 1m, NextMonday, Rules(), Now));
    }

    [Fact]
    public void Taking_more_than_the_balance_is_refused_and_changes_nothing()
    {
        var account = new LeaveAccount(1, 1);
        account.Accrue(new YearMonth(2025, 12), 6m, Now);
        account.Reserve(4m);
        account.CloseYear(2025, Rules(limit: 3m), Now);

        var exception = Assert.Throws<BusinessRuleException>(() => account.Take(1, 4m, NextMonday, Rules(), Now));

        Assert.Equal("insufficient_balance", exception.Code);
        Assert.Equal((3m, 4m), (account.Balance, account.PendingDays));
    }

    [Fact]
    public void Restoring_credits_the_days_back()
    {
        var account = Account(balance: 5m);
        account.Reserve(2m);
        account.Take(7, 2m, NextMonday, Rules(), Now);

        var entry = account.Restore(7, 2m, NextMonday, Now);

        Assert.Equal(5m, account.Balance);
        Assert.Equal((LedgerEntryKind.Restored, 2m, 7), (entry.Kind, entry.Days, entry.LeaveRequestId));
        Assert.Equal("Leave request 7 cancelled", entry.Description);
    }

    [Fact]
    public void Falling_below_the_threshold_raises_balance_low_once()
    {
        var account = Account(balance: 5m, employeeId: 3, leaveTypeId: 4);
        var rules = Rules(threshold: 2m);
        account.Reserve(4m);

        account.Take(1, 3.5m, NextMonday, rules, Now);
        account.Take(2, 0.5m, NextMonday.AddDays(7), rules, Now);

        var raised = Assert.Single(account.DequeueDomainEvents());
        Assert.Equal(new LeaveBalanceLow(3, 4, 1.5m, 2m, Now), raised);
    }

    [Fact]
    public void Reaching_exactly_the_threshold_is_not_low()
    {
        var account = Account(balance: 5m);
        account.Reserve(3m);

        account.Take(1, 3m, NextMonday, Rules(threshold: 2m), Now);

        Assert.False(account.HasDomainEvents);
    }

    [Fact]
    public void Without_a_threshold_no_event_is_raised()
    {
        var account = Account(balance: 1m);
        account.Reserve(1m);

        account.Take(1, 1m, NextMonday, Rules(threshold: null), Now);

        Assert.Empty(account.DequeueDomainEvents());
    }

    [Fact]
    public void Events_are_removed_once_dequeued()
    {
        var account = Account(balance: 1m);
        account.Reserve(1m);
        account.Take(1, 1m, NextMonday, Rules(threshold: 1m), Now);

        Assert.Single(account.DequeueDomainEvents());
        Assert.False(account.HasDomainEvents);
    }
}

public class LeaveAccountYearEndTests
{
    private static LeaveAccount AccountFor2025(decimal accrued)
    {
        var account = new LeaveAccount(1, 1);
        account.Accrue(new YearMonth(2025, 12), accrued, Now);
        return account;
    }

    [Fact]
    public void Closing_forfeits_the_days_above_the_limit()
    {
        var account = AccountFor2025(12m);

        var outcome = account.CloseYear(2025, Rules(limit: 5m, expiryMonths: 3), Now);

        Assert.Equal(new CarryOverOutcome(5m, 7m, new DateOnly(2026, 3, 31)), outcome);
        var forfeit = account.Entries[^1];
        Assert.Equal((LedgerEntryKind.Forfeited, -7m, new DateOnly(2025, 12, 31), 202512), (forfeit.Kind, forfeit.Days, forfeit.EffectiveDate, forfeit.Period));
        Assert.Equal((5m, 5m, new DateOnly(2026, 3, 31), 2025), (account.Balance, account.CarriedOverDays, account.CarryOverExpiresOn, account.ClosedThroughYear));
    }

    [Fact]
    public void Closing_within_the_limit_posts_nothing()
    {
        var account = AccountFor2025(3m);

        account.CloseYear(2025, Rules(limit: 5m), Now);

        Assert.Single(account.Entries);
        Assert.Equal((3m, 3m, (DateOnly?)null), (account.Balance, account.CarriedOverDays, account.CarryOverExpiresOn));
    }

    [Fact]
    public void A_year_closes_only_once()
    {
        var account = AccountFor2025(3m);
        account.CloseYear(2025, Rules(), Now);

        Assert.False(account.CanCloseYear(2025));
        Assert.Equal("year_already_closed", Assert.Throws<BusinessRuleException>(() => account.CloseYear(2025, Rules(), Now)).Code);
    }

    [Fact]
    public void A_year_cannot_close_after_a_later_year_accrued()
    {
        var account = new LeaveAccount(1, 1);
        account.Accrue(January, 1m, Now);

        Assert.False(account.CanCloseYear(2025));
        Assert.True(account.CanCloseYear(2026));
    }

    [Fact]
    public void Forfeiting_below_the_threshold_raises_balance_low()
    {
        var account = AccountFor2025(10m);

        account.CloseYear(2025, Rules(limit: 1m, threshold: 2m), Now);

        Assert.IsType<LeaveBalanceLow>(Assert.Single(account.DequeueDomainEvents()));
    }
}

public class LeaveAccountExpiryTests
{
    private static readonly DateOnly ExpiryDate = new(2026, 3, 31);

    private static LeaveAccount WithCarryOver(decimal carried = 5m, decimal accrued = 5m)
    {
        var account = new LeaveAccount(1, 1);
        account.Accrue(new YearMonth(2025, 12), carried, Now);
        account.CloseYear(2025, Rules(limit: 5m, expiryMonths: 3), Now);
        if (accrued > 0m)
        {
            account.Accrue(January, accrued, Now);
        }

        return account;
    }

    private static void TakeLeave(LeaveAccount account, int requestId, DateOnly start, decimal days)
    {
        account.Reserve(days);
        account.Take(requestId, days, start, Rules(), Now);
    }

    [Fact]
    public void Nothing_expires_before_the_expiry_date()
    {
        var account = WithCarryOver();

        Assert.Equal(0m, account.ExpireCarryOver(ExpiryDate.AddDays(-1), Rules(), Now));
        Assert.Equal(ExpiryDate, account.CarryOverExpiresOn);
    }

    [Fact]
    public void Unused_carry_over_expires_on_the_date()
    {
        var account = WithCarryOver();

        var expired = account.ExpireCarryOver(ExpiryDate, Rules(), Now);

        Assert.Equal(5m, expired);
        Assert.Equal(5m, account.Balance);
        var entry = account.Entries[^1];
        Assert.Equal((LedgerEntryKind.Expired, -5m, ExpiryDate, 202603), (entry.Kind, entry.Days, entry.EffectiveDate, entry.Period));
        Assert.Equal("Carried-over days from 2025 not used by 2026-03-31", entry.Description);
        Assert.Null(account.CarryOverExpiresOn);
    }

    [Fact]
    public void Leave_taken_before_expiry_uses_the_carry_over_first()
    {
        var account = WithCarryOver();
        TakeLeave(account, 1, new DateOnly(2026, 2, 9), 3m);

        Assert.Equal(2m, account.ExpireCarryOver(ExpiryDate, Rules(), Now));
        Assert.Equal(5m, account.Balance);
    }

    [Fact]
    public void Leave_after_the_expiry_date_does_not_use_the_carry_over()
    {
        var account = WithCarryOver();
        TakeLeave(account, 1, new DateOnly(2026, 4, 6), 3m);

        Assert.Equal(5m, account.ExpireCarryOver(ExpiryDate, Rules(), Now));
        Assert.Equal(2m, account.Balance);
    }

    [Fact]
    public void Cancelled_leave_does_not_count_as_used()
    {
        var account = WithCarryOver();
        TakeLeave(account, 1, new DateOnly(2026, 2, 9), 3m);
        account.Restore(1, 3m, new DateOnly(2026, 2, 9), Now);

        Assert.Equal(5m, account.ExpireCarryOver(ExpiryDate, Rules(), Now));
    }

    [Fact]
    public void No_more_than_the_balance_expires()
    {
        var account = WithCarryOver(accrued: 0m);
        TakeLeave(account, 1, new DateOnly(2026, 6, 1), 4m);

        Assert.Equal(1m, account.ExpireCarryOver(ExpiryDate, Rules(), Now));
        Assert.Equal(0m, account.Balance);
    }

    [Fact]
    public void Expiry_is_processed_once()
    {
        var account = WithCarryOver();
        account.ExpireCarryOver(ExpiryDate, Rules(), Now);

        Assert.Equal(0m, account.ExpireCarryOver(ExpiryDate.AddMonths(1), Rules(), Now));
        Assert.Single(account.Entries, e => e.Kind == LedgerEntryKind.Expired);
    }

    [Fact]
    public void Fully_used_carry_over_clears_the_expiry_without_an_entry()
    {
        var account = WithCarryOver();
        TakeLeave(account, 1, new DateOnly(2026, 1, 12), 5m);

        Assert.Equal(0m, account.ExpireCarryOver(ExpiryDate, Rules(), Now));
        Assert.DoesNotContain(account.Entries, e => e.Kind == LedgerEntryKind.Expired);
        Assert.Null(account.CarryOverExpiresOn);
    }
}
