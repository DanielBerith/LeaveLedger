using LeaveLedger.Domain.Accounts;
using LeaveLedger.Domain.Accruals;
using LeaveLedger.Domain.Common;
using LeaveLedger.Domain.Employees;
using LeaveLedger.Domain.LeaveTypes;
using static LeaveLedger.UnitTests.TestData;

namespace LeaveLedger.UnitTests.Domain;

public class MonthEndProcessorTests
{
    private static readonly MonthEndProcessor Processor = new();
    private static readonly YearMonth February = new(2026, 2);
    private static readonly YearMonth December = new(2025, 12);

    private static MonthEndResult Run(YearMonth month, IReadOnlyCollection<Employee> employees, IReadOnlyCollection<LeaveType> leaveTypes, List<LeaveAccount> accounts) =>
        Processor.Process(month, employees, leaveTypes, accounts, Now);

    [Fact]
    public void Every_active_leave_type_accrues_for_every_active_employee()
    {
        var accounts = new List<LeaveAccount>();

        var result = Run(February, [Employee(1), Employee(2)], [LeaveType(1, rate: 1.5m), LeaveType(2, rate: 1m)], accounts);

        Assert.Equal(4, result.Accrued);
        Assert.Equal(5m, result.DaysAccrued);
        Assert.Equal(4, result.NewAccounts.Count);
        Assert.Equal(4, accounts.Count);
        Assert.All(accounts, a => Assert.Equal(February, a.LastAccruedMonth));
    }

    [Fact]
    public void Inactive_leave_types_do_not_accrue()
    {
        var result = Run(February, [Employee(1)], [LeaveType(1), LeaveType(2, active: false)], []);

        var planned = Assert.Single(result.Plan);
        Assert.Equal(1, planned.LeaveTypeId);
    }

    [Fact]
    public void Inactive_employees_are_skipped()
    {
        var result = Run(February, [Employee(1, active: false)], [LeaveType(1)], []);

        Assert.Equal(AccrualDecision.EmployeeInactive, Assert.Single(result.Plan).Decision);
        Assert.Empty(result.NewAccounts);
    }

    [Fact]
    public void Employees_who_start_later_are_skipped()
    {
        var result = Run(February, [Employee(1, startDate: new DateOnly(2026, 3, 1))], [LeaveType(1)], []);

        Assert.Equal(new PlannedAccrual(1, 1, AccrualDecision.NotStarted, 0m), Assert.Single(result.Plan));
    }

    [Fact]
    public void Employees_who_start_during_the_month_get_a_share()
    {
        var result = Run(February, [Employee(1, startDate: new DateOnly(2026, 2, 15))], [LeaveType(1, rate: 2m)], []);

        Assert.Equal(new PlannedAccrual(1, 1, AccrualDecision.Accrue, 1m), Assert.Single(result.Plan));
    }

    [Fact]
    public void Running_a_month_again_accrues_nothing_twice()
    {
        var accounts = new List<LeaveAccount>();
        var employees = new[] { Employee(1) };
        var leaveTypes = new[] { LeaveType(1, rate: 1.5m) };
        Run(February, employees, leaveTypes, accounts);

        var again = Run(February, employees, leaveTypes, accounts);

        Assert.Equal(0, again.Accrued);
        Assert.Equal(1, again.Count(AccrualDecision.AlreadyAccrued));
        Assert.Equal(1.5m, Assert.Single(accounts).Balance);
    }

    [Fact]
    public void Running_again_picks_up_employees_added_since()
    {
        var accounts = new List<LeaveAccount>();
        var leaveTypes = new[] { LeaveType(1) };
        Run(February, [Employee(1)], leaveTypes, accounts);

        var again = Run(February, [Employee(1), Employee(2)], leaveTypes, accounts);

        Assert.Equal(1, again.Accrued);
        Assert.Equal(2, Assert.Single(again.NewAccounts).EmployeeId);
    }

    [Fact]
    public void A_new_year_waits_for_the_previous_year_to_close()
    {
        var account = new LeaveAccount(1, 1);
        account.Accrue(new YearMonth(2025, 11), 1m, Now);

        var result = Run(new YearMonth(2026, 1), [Employee(1)], [LeaveType(1)], [account]);

        Assert.Equal(AccrualDecision.PreviousYearOpen, Assert.Single(result.Plan).Decision);
        Assert.Equal(1m, account.Balance);
    }

    [Fact]
    public void December_accrues_and_then_closes_the_year()
    {
        var accounts = new List<LeaveAccount>();
        var account = new LeaveAccount(1, 1);
        account.Accrue(new YearMonth(2025, 11), 6m, Now);
        accounts.Add(account);

        var result = Run(December, [Employee(1)], [LeaveType(1, rate: 1.5m, limit: 5m, expiryMonths: 3)], accounts);

        Assert.Equal((1, 2.5m), (result.AccountsClosed, result.DaysForfeited));
        Assert.Equal((5m, 2025, new DateOnly(2026, 3, 31)), (account.Balance, account.ClosedThroughYear, account.CarryOverExpiresOn));
        Assert.Equal([LedgerEntryKind.Accrual, LedgerEntryKind.Accrual, LedgerEntryKind.Forfeited], account.Entries.Select(e => e.Kind));
    }

    [Fact]
    public void Accounts_of_inactive_employees_and_leave_types_still_close()
    {
        var inactiveEmployeeAccount = new LeaveAccount(2, 1);
        inactiveEmployeeAccount.Accrue(new YearMonth(2025, 6), 9m, Now);
        var inactiveTypeAccount = new LeaveAccount(1, 2);
        inactiveTypeAccount.Accrue(new YearMonth(2025, 6), 9m, Now);
        var accounts = new List<LeaveAccount> { inactiveEmployeeAccount, inactiveTypeAccount };

        var result = Run(December, [Employee(1), Employee(2, active: false)], [LeaveType(1, limit: 4m), LeaveType(2, limit: 3m, active: false)], accounts);

        // The third account is the one created for the active employee and leave type in this run.
        Assert.Equal(3, result.AccountsClosed);
        Assert.Equal((4m, 3m), (inactiveEmployeeAccount.Balance, inactiveTypeAccount.Balance));
    }

    [Fact]
    public void Months_other_than_december_do_not_close_the_year()
    {
        var accounts = new List<LeaveAccount>();

        var result = Run(new YearMonth(2025, 11), [Employee(1)], [LeaveType(1, limit: 0m)], accounts);

        Assert.Equal(0, result.AccountsClosed);
        Assert.Null(Assert.Single(accounts).ClosedThroughYear);
    }

    [Fact]
    public void Running_december_again_closes_nothing_twice()
    {
        var accounts = new List<LeaveAccount>();
        var employees = new[] { Employee(1) };
        var leaveTypes = new[] { LeaveType(1, limit: 0m) };
        Run(December, employees, leaveTypes, accounts);

        var again = Run(December, employees, leaveTypes, accounts);

        Assert.Equal((0, 0m), (again.AccountsClosed, again.DaysForfeited));
        Assert.Single(accounts[0].Entries, e => e.Kind == LedgerEntryKind.Forfeited);
    }

    [Fact]
    public void Carry_over_expires_in_the_month_of_its_expiry_date()
    {
        var accounts = new List<LeaveAccount>();
        var employees = new[] { Employee(1) };
        var leaveTypes = new[] { LeaveType(1, rate: 2m, limit: 1.5m, expiryMonths: 2) };
        Run(December, employees, leaveTypes, accounts);
        Run(new YearMonth(2026, 1), employees, leaveTypes, accounts);

        var february = Run(February, employees, leaveTypes, accounts);

        Assert.Equal((1, 1.5m), (february.CarryOversExpired, february.DaysExpired));
        Assert.Equal(4m, accounts[0].Balance);
    }

    [Fact]
    public void A_missed_expiry_is_caught_up_in_a_later_month()
    {
        var account = new LeaveAccount(1, 1);
        account.Accrue(new YearMonth(2025, 12), 2m, Now);
        account.CloseYear(2025, Rules(limit: 2m, expiryMonths: 1), Now);

        var result = Run(new YearMonth(2026, 4), [Employee(1)], [LeaveType(1, limit: 2m, expiryMonths: 1)], [account]);

        Assert.Equal(2m, result.DaysExpired);
    }

    [Fact]
    public void Plan_lists_employees_and_types_in_id_order()
    {
        var plan = Processor.Plan(February, [Employee(2), Employee(1)], [LeaveType(2), LeaveType(1)], []);

        Assert.Equal([(1, 1), (1, 2), (2, 1), (2, 2)], plan.Select(p => (p.EmployeeId, p.LeaveTypeId)));
    }
}

public class AccrualScheduleTests
{
    private static readonly DateOnly Today = new(2026, 3, 16);

    [Fact]
    public void A_month_has_ended_after_its_last_day()
    {
        Assert.True(AccrualSchedule.HasEnded(new YearMonth(2026, 2), new DateOnly(2026, 3, 1)));
        Assert.False(AccrualSchedule.HasEnded(new YearMonth(2026, 2), new DateOnly(2026, 2, 28)));
        Assert.False(AccrualSchedule.HasEnded(new YearMonth(2026, 3), Today));
    }

    [Fact]
    public void Without_earlier_runs_only_the_previous_month_is_due()
    {
        Assert.Equal([new YearMonth(2026, 2)], AccrualSchedule.DueMonths(Today, null));
    }

    [Fact]
    public void Nothing_is_due_when_the_previous_month_has_run()
    {
        Assert.Empty(AccrualSchedule.DueMonths(Today, new YearMonth(2026, 2)));
        Assert.Empty(AccrualSchedule.DueMonths(Today, new YearMonth(2026, 5)));
    }

    [Fact]
    public void Missed_months_are_due_oldest_first()
    {
        Assert.Equal(
            [new YearMonth(2025, 12), new YearMonth(2026, 1), new YearMonth(2026, 2)],
            AccrualSchedule.DueMonths(Today, new YearMonth(2025, 11)));
    }

    [Fact]
    public void Catch_up_is_limited_to_twelve_months()
    {
        var due = AccrualSchedule.DueMonths(Today, new YearMonth(2020, 1));

        Assert.Equal(AccrualSchedule.MaxCatchUpMonths, due.Count);
        Assert.Equal(new YearMonth(2025, 3), due[0]);
        Assert.Equal(new YearMonth(2026, 2), due[^1]);
    }

    [Fact]
    public void A_run_records_what_the_month_end_did()
    {
        var accounts = new List<LeaveAccount>();
        var result = new MonthEndProcessor().Process(
            new YearMonth(2025, 12),
            [Employee(1), Employee(2, active: false), Employee(3, startDate: new DateOnly(2026, 1, 1))],
            [LeaveType(1, rate: 2m, limit: 0.5m)],
            accounts,
            Now);

        var run = new AccrualRun(result, AccrualTrigger.Scheduled, "system", Now);

        Assert.Equal((202512, new YearMonth(2025, 12), AccrualTrigger.Scheduled, "system", Now), (run.Period, run.Month, run.Trigger, run.RunBy, run.RanAt));
        Assert.Equal((1, 2m, 0, 1, 1, 0), (run.AccountsAccrued, run.DaysAccrued, run.AlreadyAccrued, run.NotStarted, run.EmployeesInactive, run.PreviousYearOpen));
        Assert.Equal((1, 1.5m, 0, 0m), (run.AccountsClosed, run.DaysForfeited, run.CarryOversExpired, run.DaysExpired));
    }
}
