using System.Globalization;
using System.Net;
using LeaveLedger.Application.Audit;
using LeaveLedger.Application.Common;
using LeaveLedger.Application.Employees;
using LeaveLedger.Domain.Auditing;
using LeaveLedger.IntegrationTests.Infrastructure;

namespace LeaveLedger.IntegrationTests;

public class AuditApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api("auditor1");

    private Task<PagedResult<AuditEntryDto>> AuditAsync(string query) =>
        _api.Client.GetOkAsync<PagedResult<AuditEntryDto>>($"/api/audit?{query}");

    private static string Id(int id) => id.ToString(CultureInfo.InvariantCulture);

    [Fact]
    public async Task Creating_an_employee_is_audited_with_actor_and_time()
    {
        var employee = await _api.CreateEmployeeAsync(new DateOnly(2025, 2, 3));

        var entry = Assert.Single((await AuditAsync($"entityType=Employee&entityId={employee.Id}")).Items);

        Assert.Equal((AuditAction.Created, "Employee created", "auditor1"), (entry.Action, entry.Summary, entry.Actor));
        Assert.Equal(factory.Time.GetUtcNow(), entry.OccurredAt);
        Assert.Equal("2025-02-03", entry.Changes.GetProperty("StartDate").GetString());
    }

    [Fact]
    public async Task Every_status_change_of_a_request_is_audited()
    {
        var (employee, leaveType) = await _api.EmployeeWithBalanceAsync();
        var approved = await _api.ApprovedAsync(employee.Id, leaveType.Id, TestApi.Monday, TestApi.Monday);
        await _api.CancelAsync(approved.Id, "Plans changed");

        var entries = await AuditAsync($"entityType=LeaveRequest&entityId={approved.Id}");

        Assert.Equal(
            ["Status changed from Approved to Cancelled", "Status changed from Submitted to Approved", "LeaveRequest created"],
            entries.Items.Select(e => e.Summary));
    }

    [Fact]
    public async Task Ledger_entries_are_audited_with_their_account()
    {
        var (employee, leaveType) = await _api.EmployeeWithBalanceAsync();
        var approved = await _api.ApprovedAsync(employee.Id, leaveType.Id, TestApi.Monday.AddDays(7), TestApi.Monday.AddDays(7));
        var taken = Assert.Single((await _api.LedgerAsync(employee.Id, "kind=Taken")).Entries.Items);

        var entry = Assert.Single((await AuditAsync($"entityType=LedgerEntry&entityId={Id(taken.EntryId)}")).Items);

        Assert.Equal("Taken", entry.Changes.GetProperty("Kind").GetString());
        Assert.Equal(approved.Id, entry.Changes.GetProperty("LeaveRequestId").GetInt32());
        Assert.True(entry.Changes.GetProperty("LeaveAccountId").GetInt32() > 0);
    }

    [Fact]
    public async Task Balance_changes_on_the_account_are_audited()
    {
        var (employee, leaveType) = await _api.EmployeeWithBalanceAsync();
        await _api.SubmitAsync(employee.Id, leaveType.Id, TestApi.Monday.AddDays(14), TestApi.Monday.AddDays(14));

        var updates = await AuditAsync("entityType=LeaveAccount&action=Updated&pageSize=100");

        Assert.Contains(updates.Items, e => e.Summary == "Changed PendingDays" && e.Changes.GetProperty("PendingDays").GetProperty("to").GetDecimal() == 1m);
    }

    [Fact]
    public async Task Accrual_runs_are_audited()
    {
        var run = await _api.RunAccrualAsync(2025, 3);

        var entry = Assert.Single((await AuditAsync($"entityType=AccrualRun&entityId={Id(run.Id)}")).Items);

        Assert.Equal(("AccrualRun created", "auditor1"), (entry.Summary, entry.Actor));
        Assert.Equal(202503, entry.Changes.GetProperty("Period").GetInt32());
    }

    [Fact]
    public async Task Deleting_a_holiday_is_audited()
    {
        var holiday = await _api.CreateHolidayAsync(new DateOnly(2036, 1, 1), "New Year's Day");
        await _api.Client.DeleteAsync($"/api/holidays/{holiday.Id}");

        var entry = Assert.Single((await AuditAsync($"entityType=PublicHoliday&entityId={Id(holiday.Id)}&action=Deleted")).Items);

        Assert.Equal("New Year's Day", entry.Changes.GetProperty("Name").GetString());
    }

    [Fact]
    public async Task Requests_without_an_actor_are_recorded_as_anonymous()
    {
        var client = factory.CreateClient();
        var number = TestApi.UniqueCode("E");
        var employee = await (await client.PostJsonAsync(
                "/api/employees",
                new CreateEmployeeRequest(number, "Employee", $"{number}@example.com", "Department A", new DateOnly(2025, 1, 1))))
            .ReadAsync<EmployeeDto>(HttpStatusCode.Created);

        Assert.Equal("anonymous", Assert.Single((await AuditAsync($"entityType=Employee&entityId={employee.Id}")).Items).Actor);
    }

    [Fact]
    public async Task Refused_requests_leave_no_audit_entries()
    {
        var (employee, leaveType) = await _api.EmployeeWithBalanceAsync(rate: 1m);
        var before = (await AuditAsync("pageSize=1")).TotalCount;

        await _api.PostRequestAsync(employee.Id, leaveType.Id, TestApi.Monday, TestApi.Monday.AddDays(4));
        await _api.PostRunAsync(2026, 3);

        Assert.Equal(before, (await AuditAsync("pageSize=1")).TotalCount);
    }
}
