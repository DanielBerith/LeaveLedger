using LeaveLedger.Application.Accruals;
using LeaveLedger.Application.Common;
using LeaveLedger.Application.Employees;
using LeaveLedger.Application.Holidays;
using LeaveLedger.Application.LeaveTypes;
using LeaveLedger.Application.Requests;
using LeaveLedger.Domain.Accounts;
using LeaveLedger.Domain.Requests;
using LeaveLedger.Infrastructure.Persistence;
using LeaveLedger.Infrastructure.Seeding;
using LeaveLedger.IntegrationTests.Infrastructure;

namespace LeaveLedger.IntegrationTests;

/// <summary>
/// The seed data at the test clock's date (16 March 2026): accrual runs from January 2024 to February 2026,
/// a year end with forfeited days in 2024 and 2025, and an expiry of carried-over days in March 2025.
/// </summary>
public class SeedDataTests(SeededApiFactory factory) : IClassFixture<SeededApiFactory>
{
    private readonly TestApi _api = factory.Api();

    private async Task<EmployeeDto> EmployeeAsync(string number) =>
        Assert.Single((await _api.Client.GetOkAsync<PagedResult<EmployeeDto>>($"/api/employees?search={number}")).Items);

    private async Task<LeaveTypeDto> LeaveTypeAsync(string code) =>
        Assert.Single((await _api.Client.GetOkAsync<PagedResult<LeaveTypeDto>>($"/api/leave-types?search={code}")).Items);

    private async Task<IReadOnlyList<LeaveRequestDto>> RequestsAsync() =>
        (await _api.Client.GetOkAsync<PagedResult<LeaveRequestDto>>("/api/leave-requests?pageSize=100")).Items;

    [Fact]
    public async Task Seed_has_a_request_in_every_status()
    {
        var requests = await RequestsAsync();

        Assert.Equal(7, requests.Count);
        Assert.Equal(Enum.GetValues<LeaveRequestStatus>().ToHashSet(), requests.Select(r => r.Status).ToHashSet());
    }

    [Fact]
    public async Task Annual_leave_of_employee_001_shows_carry_over_and_pending_days()
    {
        var employee = await EmployeeAsync("E001");
        var annual = await LeaveTypeAsync("ANNUAL");

        var balance = await _api.BalanceAsync(employee.Id, annual.Id);

        Assert.Equal((4.5m, 2m, 2.5m), (balance.Balance, balance.Pending, balance.Available));
        Assert.Equal((5m, new DateOnly(2026, 3, 31)), (balance.CarriedOver, balance.CarryOverExpiresOn));
        Assert.Equal((3.5m, 4m), (balance.AccruedInYear, balance.TakenInYear));
    }

    [Fact]
    public async Task Ledger_shows_forfeits_at_each_year_end_and_an_expiry()
    {
        var employee = await EmployeeAsync("E001");
        var annual = await LeaveTypeAsync("ANNUAL");

        var forfeits = await _api.LedgerAsync(employee.Id, $"leaveTypeId={annual.Id}&kind=Forfeited");
        var expiries = await _api.LedgerAsync(employee.Id, $"leaveTypeId={annual.Id}&kind=Expired");

        Assert.Equal(
            [(new DateOnly(2024, 12, 31), -16m), (new DateOnly(2025, 12, 31), -16m)],
            forfeits.Entries.Items.Select(e => (e.EffectiveDate, e.Days)));
        var expiry = Assert.Single(expiries.Entries.Items);
        Assert.Equal((new DateOnly(2025, 3, 31), -3m), (expiry.EffectiveDate, expiry.Days));
    }

    [Fact]
    public async Task Study_leave_forfeits_everything_at_year_end()
    {
        var employee = await EmployeeAsync("E001");
        var study = await LeaveTypeAsync("STUDY");

        var forfeits = await _api.LedgerAsync(employee.Id, $"leaveTypeId={study.Id}&kind=Forfeited");

        Assert.Equal([-6m, -6m], forfeits.Entries.Items.Select(e => e.Days));
        Assert.Equal(1m, (await _api.BalanceAsync(employee.Id, study.Id)).Balance);
    }

    [Fact]
    public async Task Employee_002_started_mid_month_and_is_below_the_low_balance_threshold()
    {
        var employee = await EmployeeAsync("E002");
        var annual = await LeaveTypeAsync("ANNUAL");

        var balance = await _api.BalanceAsync(employee.Id, annual.Id);
        var ledger = await _api.LedgerAsync(employee.Id, $"leaveTypeId={annual.Id}");

        Assert.Equal(new DateOnly(2025, 12, 15), employee.StartDate);
        Assert.Equal((2.46m, true), (balance.Balance, balance.IsLow));
        Assert.Equal(0.96m, ledger.Entries.Items[0].Days);
        Assert.Contains(ledger.Entries.Items, e => e.Kind == LedgerEntryKind.Restored);
    }

    [Fact]
    public async Task Employee_003_has_no_balance_yet()
    {
        var employee = await EmployeeAsync("E003");
        var annual = await LeaveTypeAsync("ANNUAL");

        var quote = await _api.Client.GetOkAsync<LeaveQuoteDto>(
            $"/api/leave-requests/quote?employeeId={employee.Id}&leaveTypeId={annual.Id}&startDate=2026-03-23&endDate=2026-03-24");

        Assert.Equal(RequestProblemCodes.InsufficientBalance, Assert.Single(quote.Problems).Code);
    }

    [Fact]
    public async Task Company_day_is_not_counted_and_its_week_is_taken()
    {
        var employee = await EmployeeAsync("E001");
        var annual = await LeaveTypeAsync("ANNUAL");
        var holiday = Assert.Single((await _api.Client.GetOkAsync<PagedResult<HolidayDto>>($"/api/holidays?search={Uri.EscapeDataString(DataSeeder.CompanyDayName)}")).Items);

        var week = Assert.Single(await RequestsAsync(), r => r.StartDate <= holiday.Date && r.EndDate >= holiday.Date && r.EmployeeId == employee.Id);
        var quote = await _api.Client.GetOkAsync<LeaveQuoteDto>(
            $"/api/leave-requests/quote?employeeId={employee.Id}&leaveTypeId={annual.Id}&startDate={holiday.Date:yyyy-MM-dd}&endDate={holiday.Date.AddDays(1):yyyy-MM-dd}");

        Assert.Equal((new DateOnly(2026, 4, 8), 4m, LeaveRequestStatus.Approved), (holiday.Date, week.WorkingDays, week.Status));
        Assert.Equal([week.Id], Assert.Single(quote.Problems, p => p.Code == RequestProblemCodes.OverlappingRequest).RequestIds);
    }

    [Fact]
    public async Task Inactive_employee_and_leave_type_are_seeded()
    {
        var inactiveEmployees = await _api.Client.GetOkAsync<PagedResult<EmployeeDto>>("/api/employees?isActive=false");
        var inactiveTypes = await _api.Client.GetOkAsync<PagedResult<LeaveTypeDto>>("/api/leave-types?isActive=false");
        var e001 = await EmployeeAsync("E001");

        Assert.Equal("E004", Assert.Single(inactiveEmployees.Items).EmployeeNumber);
        var legacy = Assert.Single(inactiveTypes.Items);
        Assert.Equal("LEGACY", legacy.Code);
        Assert.Equal(25m, (await _api.BalanceAsync(e001.Id, legacy.Id)).Balance);
    }

    [Fact]
    public async Task Last_accrual_run_skips_new_starters_and_the_inactive_employee()
    {
        var runs = await _api.Client.GetOkAsync<PagedResult<AccrualRunDto>>("/api/accruals/runs?pageSize=1");

        var last = Assert.Single(runs.Items);
        Assert.Equal(26, runs.TotalCount);
        Assert.Equal(("2026-02", 6, 6, 3), (last.Period, last.AccountsAccrued, last.NotStarted, last.EmployeesInactive));
    }

    [Fact]
    public async Task Seeding_again_changes_nothing()
    {
        var before = (await RequestsAsync()).Count;

        await factory.Services.InitialiseDatabaseAsync();

        Assert.Equal(before, (await RequestsAsync()).Count);
    }

    [Fact]
    public async Task Seed_uses_placeholder_contact_details_only()
    {
        var employees = await _api.Client.GetOkAsync<PagedResult<EmployeeDto>>("/api/employees?pageSize=100");

        Assert.Equal(5, employees.TotalCount);
        Assert.All(employees.Items, e =>
        {
            Assert.EndsWith("@example.com", e.Email, StringComparison.Ordinal);
            Assert.StartsWith("Employee ", e.DisplayName, StringComparison.Ordinal);
        });
    }
}
