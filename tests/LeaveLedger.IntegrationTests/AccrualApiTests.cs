using System.Net;
using LeaveLedger.Application.Accruals;
using LeaveLedger.Application.Common;
using LeaveLedger.Domain.Accounts;
using LeaveLedger.Domain.Accruals;
using LeaveLedger.Infrastructure.Jobs;
using LeaveLedger.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace LeaveLedger.IntegrationTests;

public class AccrualApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api();

    private async Task<int> AccrualEntriesAsync(int employeeId, int leaveTypeId, string period) =>
        (await _api.LedgerAsync(employeeId, $"leaveTypeId={leaveTypeId}&kind=Accrual")).Entries.Items.Count(e => e.Period == period);

    [Fact]
    public async Task Running_a_month_accrues_each_employee_once()
    {
        var leaveType = await _api.CreateLeaveTypeAsync(rate: 2m);
        var employee = await _api.CreateEmployeeAsync(new DateOnly(2025, 1, 1));

        var response = await _api.PostRunAsync(2026, 1);
        var again = await _api.RunAccrualAsync(2026, 1);

        var run = await response.ReadAsync<AccrualRunDto>(HttpStatusCode.Created);
        Assert.Equal($"/api/accruals/runs/{run.Id}", response.Headers.Location?.OriginalString);
        Assert.Equal(("2026-01", AccrualTrigger.Manual, "tester"), (run.Period, run.Trigger, run.RunBy));
        Assert.True(run.AccountsAccrued >= 1);
        Assert.Equal(0, again.AccountsAccrued);
        Assert.True(again.AlreadyAccrued >= 1);
        Assert.Equal(2m, (await _api.BalanceAsync(employee.Id, leaveType.Id)).Balance);
        Assert.Equal(1, await AccrualEntriesAsync(employee.Id, leaveType.Id, "2026-01"));
    }

    [Fact]
    public async Task Running_a_month_again_picks_up_new_employees_only()
    {
        var leaveType = await _api.CreateLeaveTypeAsync(rate: 1.5m);
        var first = await _api.CreateEmployeeAsync();
        await _api.RunAccrualAsync(2026, 2);
        var second = await _api.CreateEmployeeAsync();

        var rerun = await _api.RunAccrualAsync(2026, 2);

        Assert.True(rerun.AccountsAccrued >= 1);
        Assert.Equal(1.5m, (await _api.BalanceAsync(second.Id, leaveType.Id)).Balance);
        Assert.Equal(1.5m, (await _api.BalanceAsync(first.Id, leaveType.Id)).Balance);
        Assert.Equal(1, await AccrualEntriesAsync(first.Id, leaveType.Id, "2026-02"));
    }

    [Fact]
    public async Task Employees_starting_mid_month_get_a_share()
    {
        var leaveType = await _api.CreateLeaveTypeAsync(rate: 2m);
        var employee = await _api.CreateEmployeeAsync(new DateOnly(2026, 2, 15));

        await _api.RunAccrualAsync(2026, 2);

        Assert.Equal(1m, (await _api.BalanceAsync(employee.Id, leaveType.Id)).Balance);
    }

    [Fact]
    public async Task Employees_starting_later_and_inactive_employees_get_nothing()
    {
        var leaveType = await _api.CreateLeaveTypeAsync();
        var future = await _api.CreateEmployeeAsync(new DateOnly(2026, 3, 1));
        var inactive = await _api.CreateEmployeeAsync();
        await _api.Client.PostAsync($"/api/employees/{inactive.Id}/deactivate", null);

        var run = await _api.RunAccrualAsync(2026, 2);

        Assert.True(run.NotStarted >= 1);
        Assert.True(run.EmployeesInactive >= 1);
        Assert.Equal(0m, (await _api.BalanceAsync(future.Id, leaveType.Id)).Balance);
        Assert.Equal(0m, (await _api.BalanceAsync(inactive.Id, leaveType.Id)).Balance);
    }

    [Fact]
    public async Task A_month_cannot_run_before_it_ends()
    {
        var problem = await (await _api.PostRunAsync(2026, 3)).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal("month_not_ended", problem.Code());
        Assert.Equal("2026-03 has not ended yet. It can be run from 2026-04-01.", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Without_a_body_the_previous_month_runs()
    {
        var run = await (await _api.Client.PostAsync("/api/accruals/run", null)).ReadAsync<AccrualRunDto>(HttpStatusCode.Created);

        Assert.Equal("2026-02", run.Period);
    }

    [Fact]
    public async Task Month_without_year_is_a_validation_error()
    {
        var problem = await (await _api.Client.PostJsonAsync("/api/accruals/run", new RunAccrualRequest(null, 2))).ProblemAsync(HttpStatusCode.BadRequest);

        Assert.Equal(["Required when month is given."], problem.FieldErrors("year"));
    }

    [Fact]
    public async Task December_forfeits_days_above_the_carry_over_limit()
    {
        var leaveType = await _api.CreateLeaveTypeAsync(rate: 4m, limit: 5m, expiryMonths: 2);
        var employee = await _api.CreateEmployeeAsync(new DateOnly(2024, 1, 1));
        await _api.RunAccrualAsync(2025, 11);

        var december = await _api.RunAccrualAsync(2025, 12);

        Assert.True(december.AccountsClosed >= 1);
        Assert.True(december.DaysForfeited >= 3m);
        var balance = await _api.BalanceAsync(employee.Id, leaveType.Id);
        Assert.Equal((5m, 5m, new DateOnly(2026, 2, 28)), (balance.Balance, balance.CarriedOver, balance.CarryOverExpiresOn));
        var forfeit = Assert.Single((await _api.LedgerAsync(employee.Id, $"leaveTypeId={leaveType.Id}&kind=Forfeited")).Entries.Items);
        Assert.Equal((-3m, new DateOnly(2025, 12, 31), "2025-12"), (forfeit.Days, forfeit.EffectiveDate, forfeit.Period));
        var lastYear = Assert.Single((await _api.BalancesAsync(employee.Id, 2025)).Balances, b => b.LeaveTypeId == leaveType.Id);
        Assert.Equal((8m, 3m), (lastYear.AccruedInYear, lastYear.ForfeitedInYear));
    }

    [Fact]
    public async Task Unused_carried_over_days_expire_in_the_expiry_month()
    {
        var leaveType = await _api.CreateLeaveTypeAsync(rate: 4m, limit: 5m, expiryMonths: 1);
        var employee = await _api.CreateEmployeeAsync(new DateOnly(2024, 1, 1));
        await _api.RunAccrualAsync(2025, 11);
        await _api.RunAccrualAsync(2025, 12);

        var january = await _api.RunAccrualAsync(2026, 1);

        Assert.True(january.CarryOversExpired >= 1);
        var balance = await _api.BalanceAsync(employee.Id, leaveType.Id);
        Assert.Equal((4m, 5m, (DateOnly?)null), (balance.Balance, balance.ExpiredInYear, balance.CarryOverExpiresOn));
        var expired = Assert.Single((await _api.LedgerAsync(employee.Id, $"leaveTypeId={leaveType.Id}&kind=Expired")).Entries.Items);
        Assert.Equal((-5m, new DateOnly(2026, 1, 31)), (expired.Days, expired.EffectiveDate));
    }

    [Fact]
    public async Task Leave_taken_before_expiry_uses_the_carry_over_first()
    {
        var leaveType = await _api.CreateLeaveTypeAsync(rate: 4m, limit: 5m, expiryMonths: 1);
        var employee = await _api.CreateEmployeeAsync(new DateOnly(2024, 1, 1));
        await _api.RunAccrualAsync(2025, 11);
        await _api.RunAccrualAsync(2025, 12);
        await _api.ApprovedAsync(employee.Id, leaveType.Id, new DateOnly(2026, 1, 12), new DateOnly(2026, 1, 13));

        await _api.RunAccrualAsync(2026, 1);

        var balance = await _api.BalanceAsync(employee.Id, leaveType.Id);
        Assert.Equal((3m, 4m, 2m), (balance.ExpiredInYear, balance.Balance, balance.TakenInYear));
    }

    [Fact]
    public async Task A_new_year_waits_until_december_has_run()
    {
        var leaveType = await _api.CreateLeaveTypeAsync(rate: 1m);
        var employee = await _api.CreateEmployeeAsync(new DateOnly(2024, 1, 1));
        await _api.RunAccrualAsync(2025, 11);

        var skipped = await _api.RunAccrualAsync(2026, 1);
        Assert.True(skipped.PreviousYearOpen >= 1);
        Assert.Equal(1m, (await _api.BalanceAsync(employee.Id, leaveType.Id)).Balance);

        await _api.RunAccrualAsync(2025, 12);
        await _api.RunAccrualAsync(2026, 1);
        Assert.Equal(3m, (await _api.BalanceAsync(employee.Id, leaveType.Id)).Balance);
    }

    [Fact]
    public async Task Runs_are_listed_newest_first_and_filtered()
    {
        var first = await _api.RunAccrualAsync(2025, 6);
        var second = await _api.RunAccrualAsync(2025, 7);

        var in2025 = await _api.Client.GetOkAsync<PagedResult<AccrualRunDto>>("/api/accruals/runs?year=2025&pageSize=100");
        var scheduled = await _api.Client.GetOkAsync<PagedResult<AccrualRunDto>>("/api/accruals/runs?trigger=Scheduled");

        Assert.All(in2025.Items, r => Assert.StartsWith("2025-", r.Period, StringComparison.Ordinal));
        Assert.True(in2025.Items.ToList().FindIndex(r => r.Id == second.Id) < in2025.Items.ToList().FindIndex(r => r.Id == first.Id));
        Assert.Empty(scheduled.Items);
        Assert.Equal(first, await _api.Client.GetOkAsync<AccrualRunDto>($"/api/accruals/runs/{first.Id}"));
        await (await _api.Client.GetAsync("/api/accruals/runs/999999")).ProblemAsync(HttpStatusCode.NotFound);
    }
}

public class AccrualJobTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Job_runs_each_ended_month_once_and_catches_up()
    {
        var api = factory.Api();
        var leaveType = await api.CreateLeaveTypeAsync(rate: 1m);
        var employee = await api.CreateEmployeeAsync();
        var job = factory.Services.GetRequiredService<MonthlyAccrualJob>();

        Assert.Equal(1, await job.RunOnceAsync(CancellationToken.None));
        Assert.Equal(0, await job.RunOnceAsync(CancellationToken.None));

        factory.Time.Advance(TimeSpan.FromDays(61));
        Assert.Equal(2, await job.RunOnceAsync(CancellationToken.None));

        var runs = await api.Client.GetOkAsync<PagedResult<AccrualRunDto>>("/api/accruals/runs?trigger=Scheduled");
        Assert.Equal(["2026-04", "2026-03", "2026-02"], runs.Items.Select(r => r.Period));
        Assert.All(runs.Items, r => Assert.Equal("system", r.RunBy));
        Assert.Equal(3m, (await api.BalanceAsync(employee.Id, leaveType.Id)).Balance);
    }
}

public class ScheduledAccrualJobTests(ScheduledJobApiFactory factory) : IClassFixture<ScheduledJobApiFactory>
{
    [Fact]
    public async Task Enabled_job_runs_the_previous_month_on_start_up()
    {
        var api = factory.Api();
        PagedResult<AccrualRunDto>? runs = null;
        for (var attempt = 0; attempt < 50; attempt++)
        {
            runs = await api.Client.GetOkAsync<PagedResult<AccrualRunDto>>("/api/accruals/runs?trigger=Scheduled");
            if (runs.TotalCount > 0)
            {
                break;
            }

            await Task.Delay(100);
        }

        Assert.Equal("2026-02", Assert.Single(runs!.Items).Period);
    }
}
