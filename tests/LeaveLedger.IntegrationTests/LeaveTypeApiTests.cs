using System.Net;
using LeaveLedger.Application.Common;
using LeaveLedger.Application.LeaveTypes;
using LeaveLedger.IntegrationTests.Infrastructure;

namespace LeaveLedger.IntegrationTests;

public class LeaveTypeApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api();

    [Fact]
    public async Task Created_leave_type_returns_its_rules()
    {
        var response = await _api.Client.PostJsonAsync("/api/leave-types", new CreateLeaveTypeRequest("annual-x", "Annual leave", 1.75m, 5m, 3, 2m));

        var leaveType = await response.ReadAsync<LeaveTypeDto>(HttpStatusCode.Created);
        Assert.Equal(("ANNUAL-X", 1.75m, 5m, 3, 2m, true), (leaveType.Code, leaveType.MonthlyAccrualRate, leaveType.CarryOverLimit, leaveType.CarryOverExpiryMonths, leaveType.LowBalanceThreshold, leaveType.IsActive));
        Assert.Equal(leaveType, await _api.Client.GetOkAsync<LeaveTypeDto>($"/api/leave-types/{leaveType.Id}"));
    }

    [Fact]
    public async Task Codes_are_unique()
    {
        var existing = await _api.CreateLeaveTypeAsync();

        var response = await _api.Client.PostJsonAsync("/api/leave-types", new CreateLeaveTypeRequest(existing.Code, "Other", 1m, null, null, null));

        var problem = await response.ProblemAsync(HttpStatusCode.Conflict);
        Assert.Contains(existing.Code, problem.GetProperty("detail").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Invalid_rules_are_field_errors()
    {
        var response = await _api.Client.PostJsonAsync("/api/leave-types", new CreateLeaveTypeRequest("BAD", "Bad", 11m, 0m, 3, -1m));

        var problem = await response.ProblemAsync(HttpStatusCode.BadRequest);
        Assert.NotEmpty(problem.FieldErrors("monthlyAccrualRate"));
        Assert.Equal(["Needs a carry-over limit above zero."], problem.FieldErrors("carryOverExpiryMonths"));
        Assert.NotEmpty(problem.FieldErrors("lowBalanceThreshold"));
    }

    [Fact]
    public async Task Update_changes_name_and_rules()
    {
        var leaveType = await _api.CreateLeaveTypeAsync(rate: 1m);

        var updated = await (await _api.Client.PutJsonAsync($"/api/leave-types/{leaveType.Id}", new UpdateLeaveTypeRequest("Renamed", 2.5m, 10m, 6, null)))
            .ReadAsync<LeaveTypeDto>();

        Assert.Equal(("Renamed", 2.5m, 10m, 6, (decimal?)null), (updated.Name, updated.MonthlyAccrualRate, updated.CarryOverLimit, updated.CarryOverExpiryMonths, updated.LowBalanceThreshold));
        Assert.Equal(leaveType.Code, updated.Code);
    }

    [Fact]
    public async Task Rate_change_applies_to_the_next_accrual_only()
    {
        var leaveType = await _api.CreateLeaveTypeAsync(rate: 1m);
        var employee = await _api.CreateEmployeeAsync();
        await _api.RunAccrualAsync(2026, 1);
        await _api.Client.PutJsonAsync($"/api/leave-types/{leaveType.Id}", new UpdateLeaveTypeRequest(leaveType.Name, 3m, null, null, null));

        await _api.RunAccrualAsync(2026, 2);

        Assert.Equal(4m, (await _api.BalanceAsync(employee.Id, leaveType.Id)).Balance);
    }

    [Fact]
    public async Task Deactivate_and_activate_change_the_flag_once()
    {
        var leaveType = await _api.CreateLeaveTypeAsync();

        var inactive = await (await _api.Client.PostAsync($"/api/leave-types/{leaveType.Id}/deactivate", null)).ReadAsync<LeaveTypeDto>();
        var again = await (await _api.Client.PostAsync($"/api/leave-types/{leaveType.Id}/deactivate", null)).ProblemAsync(HttpStatusCode.UnprocessableEntity);
        var active = await (await _api.Client.PostAsync($"/api/leave-types/{leaveType.Id}/activate", null)).ReadAsync<LeaveTypeDto>();

        Assert.False(inactive.IsActive);
        Assert.Equal("leave_type_already_inactive", again.Code());
        Assert.True(active.IsActive);
    }

    [Fact]
    public async Task List_filters_by_search_and_activity()
    {
        var active = await _api.CreateLeaveTypeAsync();
        var inactive = await _api.CreateLeaveTypeAsync();
        await _api.Client.PostAsync($"/api/leave-types/{inactive.Id}/deactivate", null);

        var found = await _api.Client.GetOkAsync<PagedResult<LeaveTypeDto>>($"/api/leave-types?search={active.Code.ToLowerInvariant()}");
        var inactiveOnly = await _api.Client.GetOkAsync<PagedResult<LeaveTypeDto>>("/api/leave-types?isActive=false&pageSize=100");

        Assert.Equal(active.Id, Assert.Single(found.Items).Id);
        Assert.Contains(inactiveOnly.Items, t => t.Id == inactive.Id);
        Assert.DoesNotContain(inactiveOnly.Items, t => t.Id == active.Id);
    }

    [Fact]
    public async Task Unknown_leave_type_is_not_found()
    {
        await (await _api.Client.PutJsonAsync("/api/leave-types/999999", new UpdateLeaveTypeRequest("X", 1m, null, null, null)))
            .ProblemAsync(HttpStatusCode.NotFound);
    }
}
