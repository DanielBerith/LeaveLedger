using System.Net;
using LeaveLedger.Domain.Accounts;
using LeaveLedger.IntegrationTests.Infrastructure;

namespace LeaveLedger.IntegrationTests;

public class BalanceAndLedgerApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly DateOnly Monday = TestApi.Monday;
    private readonly TestApi _api = factory.Api();

    /// <summary>January accrued, then leave approved for April, then February accrued: posted out of date order.</summary>
    private async Task<(int EmployeeId, int LeaveTypeId, int RequestId)> HistoryAsync()
    {
        var leaveType = await _api.CreateLeaveTypeAsync(rate: 3m);
        var employee = await _api.CreateEmployeeAsync();
        await _api.RunAccrualAsync(2026, 1);
        var request = await _api.ApprovedAsync(employee.Id, leaveType.Id, Monday, Monday);
        await _api.RunAccrualAsync(2026, 2);
        return (employee.Id, leaveType.Id, request.Id);
    }

    [Fact]
    public async Task New_employee_has_zero_balances_for_active_leave_types()
    {
        var active = await _api.CreateLeaveTypeAsync();
        var inactive = await _api.CreateLeaveTypeAsync();
        await _api.Client.PostAsync($"/api/leave-types/{inactive.Id}/deactivate", null);
        var employee = await _api.CreateEmployeeAsync(new DateOnly(2026, 3, 1));

        var balances = await _api.BalancesAsync(employee.Id);

        Assert.Equal((employee.EmployeeNumber, new DateOnly(2026, 3, 16), 2026), (balances.EmployeeNumber, balances.AsOf, balances.Year));
        var balance = Assert.Single(balances.Balances, b => b.LeaveTypeId == active.Id);
        Assert.Equal((0m, 0m, 0m, (string?)null, false), (balance.Balance, balance.Pending, balance.Available, balance.LastAccruedMonth, balance.IsLow));
        Assert.DoesNotContain(balances.Balances, b => b.LeaveTypeId == inactive.Id);
    }

    [Fact]
    public async Task Balance_shows_the_year_so_far_and_flags_low_balances()
    {
        var (employee, leaveType) = await _api.EmployeeWithBalanceAsync(rate: 2m, threshold: 3m);
        await _api.ApprovedAsync(employee.Id, leaveType.Id, Monday, Monday);
        await _api.ApprovedAsync(employee.Id, leaveType.Id, Monday.AddDays(7), Monday.AddDays(7));
        await _api.SubmitAsync(employee.Id, leaveType.Id, Monday.AddDays(14), Monday.AddDays(14));

        var balance = await _api.BalanceAsync(employee.Id, leaveType.Id);

        Assert.Equal((2m, 1m, 1m), (balance.Balance, balance.Pending, balance.Available));
        Assert.Equal((4m, 2m, "2026-02", true), (balance.AccruedInYear, balance.TakenInYear, balance.LastAccruedMonth, balance.IsLow));
    }

    [Fact]
    public async Task Yearly_figures_follow_the_requested_year()
    {
        var (employee, leaveType) = await _api.EmployeeWithBalanceAsync();

        var lastYear = Assert.Single((await _api.BalancesAsync(employee.Id, 2025)).Balances, b => b.LeaveTypeId == leaveType.Id);

        Assert.Equal((0m, 10m), (lastYear.AccruedInYear, lastYear.Balance));
    }

    [Fact]
    public async Task Inactive_leave_types_with_a_balance_are_still_shown()
    {
        var (employee, leaveType) = await _api.EmployeeWithBalanceAsync();
        await _api.Client.PostAsync($"/api/leave-types/{leaveType.Id}/deactivate", null);

        Assert.Equal(10m, (await _api.BalanceAsync(employee.Id, leaveType.Id)).Balance);
    }

    [Fact]
    public async Task Ledger_is_in_date_order_with_a_running_balance()
    {
        var (employeeId, leaveTypeId, requestId) = await HistoryAsync();

        var ledger = await _api.LedgerAsync(employeeId, $"leaveTypeId={leaveTypeId}");

        Assert.Equal(
            [(LedgerEntryKind.Accrual, 3m, 3m), (LedgerEntryKind.Accrual, 3m, 6m), (LedgerEntryKind.Taken, -1m, 5m)],
            ledger.Entries.Items.Select(e => (e.Kind, e.Days, e.RunningBalance)));
        Assert.Equal(requestId, ledger.Entries.Items[^1].LeaveRequestId);
        var account = Assert.Single(ledger.Accounts);
        Assert.Equal((leaveTypeId, 0m, 5m), (account.LeaveTypeId, account.OpeningBalance, account.ClosingBalance));
    }

    [Fact]
    public async Task Ledger_date_range_gives_opening_and_closing_balances()
    {
        var (employeeId, leaveTypeId, _) = await HistoryAsync();

        var february = await _api.LedgerAsync(employeeId, $"leaveTypeId={leaveTypeId}&from=2026-02-01&to=2026-02-28");

        var account = Assert.Single(february.Accounts);
        Assert.Equal((3m, 6m), (account.OpeningBalance, account.ClosingBalance));
        Assert.Equal("2026-02", Assert.Single(february.Entries.Items).Period);
    }

    [Fact]
    public async Task Ledger_kind_filter_and_paging()
    {
        var (employeeId, leaveTypeId, _) = await HistoryAsync();

        var accruals = await _api.LedgerAsync(employeeId, $"leaveTypeId={leaveTypeId}&kind=Accrual");
        var page = await _api.LedgerAsync(employeeId, $"leaveTypeId={leaveTypeId}&pageSize=1&page=2");

        Assert.Equal(2, accruals.Entries.TotalCount);
        Assert.Equal((3, 6m), (page.Entries.TotalCount, Assert.Single(page.Entries.Items).RunningBalance));
    }

    [Fact]
    public async Task Ledger_without_a_leave_type_covers_every_account()
    {
        var (employee, leaveType) = await _api.EmployeeWithBalanceAsync();

        var ledger = await _api.LedgerAsync(employee.Id, "pageSize=100");

        Assert.Contains(ledger.Accounts, a => a.LeaveTypeId == leaveType.Id && a.ClosingBalance == 10m);
        Assert.Equal(ledger.Accounts.Count, ledger.Entries.Items.Select(e => e.LeaveTypeId).Distinct().Count());
        Assert.Equal(ledger.Entries.Items.OrderBy(e => e.EffectiveDate).Select(e => e.EntryId), ledger.Entries.Items.Select(e => e.EntryId));
    }

    [Fact]
    public async Task Unknown_employee_or_leave_type_is_not_found()
    {
        var employee = await _api.CreateEmployeeAsync();

        await (await _api.Client.GetAsync("/api/employees/999999/balances")).ProblemAsync(HttpStatusCode.NotFound);
        await (await _api.Client.GetAsync("/api/employees/999999/ledger")).ProblemAsync(HttpStatusCode.NotFound);
        await (await _api.Client.GetAsync($"/api/employees/{employee.Id}/ledger?leaveTypeId=999999")).ProblemAsync(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Invalid_ledger_query_is_a_validation_error()
    {
        var employee = await _api.CreateEmployeeAsync();

        var problem = await (await _api.Client.GetAsync($"/api/employees/{employee.Id}/ledger?from=2026-03-01&to=2026-02-01")).ProblemAsync(HttpStatusCode.BadRequest);
        var badYear = await (await _api.Client.GetAsync($"/api/employees/{employee.Id}/balances?year=1990")).ProblemAsync(HttpStatusCode.BadRequest);

        Assert.NotEmpty(problem.FieldErrors("to"));
        Assert.NotEmpty(badYear.FieldErrors("year"));
    }
}
