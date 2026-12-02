using System.Net;
using System.Text.Json;
using LeaveLedger.Application.Common;
using LeaveLedger.Application.Requests;
using LeaveLedger.Domain.Accounts;
using LeaveLedger.Domain.Requests;
using LeaveLedger.IntegrationTests.Infrastructure;

namespace LeaveLedger.IntegrationTests;

public class LeaveRequestApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly DateOnly Monday = TestApi.Monday;
    private readonly TestApi _api = factory.Api();

    private static string[] ProblemCodes(JsonElement problem) =>
        problem.GetProperty("problems").EnumerateArray().Select(p => p.GetProperty("code").GetString()!).ToArray();

    [Fact]
    public async Task Submitting_counts_working_days_and_holds_them()
    {
        var (employee, leaveType) = await _api.EmployeeWithBalanceAsync(rate: 5m);
        await _api.CreateHolidayAsync(new DateOnly(2026, 5, 6), "Company Day");

        var response = await _api.PostRequestAsync(employee.Id, leaveType.Id, new DateOnly(2026, 5, 4), new DateOnly(2026, 5, 10), "Family visit");

        var request = await response.ReadAsync<LeaveRequestDto>(HttpStatusCode.Created);
        Assert.Equal($"/api/leave-requests/{request.Id}", response.Headers.Location?.OriginalString);
        Assert.Equal((4m, LeaveRequestStatus.Submitted, "tester", "Family visit"), (request.WorkingDays, request.Status, request.SubmittedBy, request.Reason));
        Assert.Equal((employee.EmployeeNumber, leaveType.Code), (request.EmployeeNumber, request.LeaveTypeCode));
        Assert.Equal([LeaveRequestStatus.Approved, LeaveRequestStatus.Rejected, LeaveRequestStatus.Cancelled], request.AllowedTransitions);
        var balance = await _api.BalanceAsync(employee.Id, leaveType.Id);
        Assert.Equal((10m, 4m, 6m), (balance.Balance, balance.Pending, balance.Available));
    }

    [Fact]
    public async Task Requests_above_the_available_balance_are_rejected()
    {
        var (employee, leaveType) = await _api.EmployeeWithBalanceAsync(rate: 1m);

        var problem = await (await _api.PostRequestAsync(employee.Id, leaveType.Id, Monday, Monday.AddDays(4))).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal("leave_request_not_allowed", problem.Code());
        Assert.Equal(["insufficient_balance"], ProblemCodes(problem));
        Assert.Equal(0, (await _api.Client.GetOkAsync<PagedResult<LeaveRequestDto>>($"/api/leave-requests?employeeId={employee.Id}")).TotalCount);
    }

    [Fact]
    public async Task Pending_requests_count_against_the_balance()
    {
        var (employee, leaveType) = await _api.EmployeeWithBalanceAsync(rate: 3m);
        await _api.SubmitAsync(employee.Id, leaveType.Id, Monday, Monday.AddDays(3));

        var problem = await (await _api.PostRequestAsync(employee.Id, leaveType.Id, Monday.AddDays(7), Monday.AddDays(9))).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal(["insufficient_balance"], ProblemCodes(problem));
    }

    [Fact]
    public async Task Overlapping_an_open_request_is_rejected()
    {
        var (employee, leaveType) = await _api.EmployeeWithBalanceAsync();
        var approved = await _api.ApprovedAsync(employee.Id, leaveType.Id, Monday, Monday.AddDays(1));
        var submitted = await _api.SubmitAsync(employee.Id, leaveType.Id, Monday.AddDays(3), Monday.AddDays(3));

        var problem = await (await _api.PostRequestAsync(employee.Id, leaveType.Id, Monday.AddDays(1), Monday.AddDays(3))).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        var overlap = Assert.Single(problem.GetProperty("problems").EnumerateArray());
        Assert.Equal("overlapping_request", overlap.GetProperty("code").GetString());
        Assert.Equal([approved.Id, submitted.Id], overlap.GetProperty("requestIds").EnumerateArray().Select(i => i.GetInt32()));
    }

    [Fact]
    public async Task Overlap_applies_across_leave_types()
    {
        var (employee, leaveType) = await _api.EmployeeWithBalanceAsync();
        var otherType = await _api.CreateLeaveTypeAsync();
        await _api.RunAccrualAsync(2026, 2);
        await _api.SubmitAsync(employee.Id, leaveType.Id, Monday.AddDays(14), Monday.AddDays(15));

        var problem = await (await _api.PostRequestAsync(employee.Id, otherType.Id, Monday.AddDays(15), Monday.AddDays(15))).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal(["overlapping_request"], ProblemCodes(problem));
    }

    [Fact]
    public async Task Rejected_requests_free_their_dates()
    {
        var (employee, leaveType) = await _api.EmployeeWithBalanceAsync();
        var first = await _api.SubmitAsync(employee.Id, leaveType.Id, Monday, Monday);
        await _api.RejectAsync(first.Id, "Team is short");

        var again = await _api.SubmitAsync(employee.Id, leaveType.Id, Monday, Monday);

        Assert.Equal(LeaveRequestStatus.Submitted, again.Status);
    }

    [Fact]
    public async Task A_weekend_has_no_working_days()
    {
        var (employee, leaveType) = await _api.EmployeeWithBalanceAsync();

        var problem = await (await _api.PostRequestAsync(employee.Id, leaveType.Id, Monday.AddDays(5), Monday.AddDays(6))).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal(["no_working_days"], ProblemCodes(problem));
    }

    [Fact]
    public async Task Leave_before_the_start_date_is_rejected()
    {
        var (employee, leaveType) = await _api.EmployeeWithBalanceAsync();

        var problem = await (await _api.PostRequestAsync(employee.Id, leaveType.Id, new DateOnly(2025, 5, 26), new DateOnly(2025, 5, 27))).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal(["before_start_date"], ProblemCodes(problem));
    }

    [Fact]
    public async Task Inactive_employee_and_leave_type_are_both_reported()
    {
        var (employee, leaveType) = await _api.EmployeeWithBalanceAsync();
        await _api.Client.PostAsync($"/api/employees/{employee.Id}/deactivate", null);
        await _api.Client.PostAsync($"/api/leave-types/{leaveType.Id}/deactivate", null);

        var problem = await (await _api.PostRequestAsync(employee.Id, leaveType.Id, Monday, Monday)).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal(["employee_inactive", "leave_type_inactive"], ProblemCodes(problem));
    }

    [Fact]
    public async Task Unknown_employee_or_leave_type_is_not_found()
    {
        var (employee, leaveType) = await _api.EmployeeWithBalanceAsync();

        await (await _api.PostRequestAsync(999999, leaveType.Id, Monday, Monday)).ProblemAsync(HttpStatusCode.NotFound);
        await (await _api.PostRequestAsync(employee.Id, 999999, Monday, Monday)).ProblemAsync(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Invalid_dates_are_field_errors()
    {
        var problem = await (await _api.PostRequestAsync(1, 1, Monday, Monday.AddDays(-1))).ProblemAsync(HttpStatusCode.BadRequest);

        Assert.Equal(["Must be on or after startDate."], problem.FieldErrors("endDate"));
    }

    [Fact]
    public async Task Approving_books_the_days_on_the_ledger()
    {
        var (employee, leaveType) = await _api.EmployeeWithBalanceAsync(rate: 5m);
        var request = await _api.SubmitAsync(employee.Id, leaveType.Id, Monday, Monday.AddDays(1));

        var approved = await (await _api.ApproveAsync(request.Id, "Enjoy")).ReadAsync<LeaveRequestDto>();

        Assert.Equal((LeaveRequestStatus.Approved, "tester", "Enjoy"), (approved.Status, approved.DecidedBy, approved.DecisionComment));
        Assert.Equal([LeaveRequestStatus.Cancelled], approved.AllowedTransitions);
        var balance = await _api.BalanceAsync(employee.Id, leaveType.Id);
        Assert.Equal((8m, 0m, 8m), (balance.Balance, balance.Pending, balance.Available));
        var taken = Assert.Single((await _api.LedgerAsync(employee.Id, $"leaveTypeId={leaveType.Id}&kind=Taken")).Entries.Items);
        Assert.Equal((-2m, Monday, request.Id), (taken.Days, taken.EffectiveDate, taken.LeaveRequestId));
    }

    [Fact]
    public async Task Approve_accepts_an_empty_body()
    {
        var (employee, leaveType) = await _api.EmployeeWithBalanceAsync();
        var request = await _api.SubmitAsync(employee.Id, leaveType.Id, Monday.AddDays(21), Monday.AddDays(21));

        var approved = await (await _api.Client.PostAsync($"/api/leave-requests/{request.Id}/approve", null)).ReadAsync<LeaveRequestDto>();

        Assert.Null(approved.DecisionComment);
    }

    [Fact]
    public async Task Approving_twice_is_an_invalid_transition()
    {
        var (employee, leaveType) = await _api.EmployeeWithBalanceAsync();
        var approved = await _api.ApprovedAsync(employee.Id, leaveType.Id, Monday, Monday);

        var problem = await (await _api.ApproveAsync(approved.Id)).ProblemAsync(HttpStatusCode.Conflict);

        Assert.Equal("invalid_status_transition", problem.Code());
        Assert.Equal("Leave request cannot move from Approved to Approved.", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Rejecting_needs_a_reason_and_releases_the_days()
    {
        var (employee, leaveType) = await _api.EmployeeWithBalanceAsync(rate: 5m);
        var request = await _api.SubmitAsync(employee.Id, leaveType.Id, Monday, Monday.AddDays(2));

        var missing = await (await _api.RejectAsync(request.Id, null)).ProblemAsync(HttpStatusCode.BadRequest);
        var rejected = await (await _api.RejectAsync(request.Id, "Team is short that week")).ReadAsync<LeaveRequestDto>();

        Assert.Equal(["Required."], missing.FieldErrors("reason"));
        Assert.Equal((LeaveRequestStatus.Rejected, "Team is short that week"), (rejected.Status, rejected.DecisionComment));
        Assert.Equal(10m, (await _api.BalanceAsync(employee.Id, leaveType.Id)).Available);
    }

    [Fact]
    public async Task Cancelling_a_submitted_request_releases_the_days()
    {
        var (employee, leaveType) = await _api.EmployeeWithBalanceAsync(rate: 5m);
        var request = await _api.SubmitAsync(employee.Id, leaveType.Id, Monday, Monday.AddDays(2));

        var cancelled = await (await _api.CancelAsync(request.Id, "Plans changed")).ReadAsync<LeaveRequestDto>();

        Assert.Equal((LeaveRequestStatus.Cancelled, "tester", "Plans changed"), (cancelled.Status, cancelled.CancelledBy, cancelled.CancellationReason));
        var balance = await _api.BalanceAsync(employee.Id, leaveType.Id);
        Assert.Equal((10m, 0m), (balance.Balance, balance.Pending));
    }

    [Fact]
    public async Task Cancelling_approved_leave_restores_the_balance()
    {
        var (employee, leaveType) = await _api.EmployeeWithBalanceAsync(rate: 5m);
        var approved = await _api.ApprovedAsync(employee.Id, leaveType.Id, Monday, Monday.AddDays(2));

        var cancelled = await (await _api.Client.PostAsync($"/api/leave-requests/{approved.Id}/cancel", null)).ReadAsync<LeaveRequestDto>();

        Assert.Equal(LeaveRequestStatus.Cancelled, cancelled.Status);
        Assert.Equal(10m, (await _api.BalanceAsync(employee.Id, leaveType.Id)).Balance);
        var restored = Assert.Single((await _api.LedgerAsync(employee.Id, "kind=Restored")).Entries.Items);
        Assert.Equal((3m, approved.Id, LedgerEntryKind.Restored), (restored.Days, restored.LeaveRequestId, restored.Kind));
    }

    [Fact]
    public async Task Approved_leave_that_has_started_cannot_be_cancelled()
    {
        var (employee, leaveType) = await _api.EmployeeWithBalanceAsync();
        var approved = await _api.ApprovedAsync(employee.Id, leaveType.Id, new DateOnly(2026, 3, 9), new DateOnly(2026, 3, 10));

        var problem = await (await _api.CancelAsync(approved.Id)).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal("leave_already_started", problem.Code());
        Assert.Equal(LeaveRequestStatus.Approved, (await _api.GetRequestAsync(approved.Id)).Status);
    }

    [Fact]
    public async Task Rejected_requests_cannot_be_cancelled()
    {
        var (employee, leaveType) = await _api.EmployeeWithBalanceAsync();
        var request = await _api.SubmitAsync(employee.Id, leaveType.Id, Monday, Monday);
        await _api.RejectAsync(request.Id, "No");

        await (await _api.CancelAsync(request.Id)).ProblemAsync(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Quote_explains_the_days_and_problems_without_submitting()
    {
        var (employee, leaveType) = await _api.EmployeeWithBalanceAsync(rate: 1m);
        await _api.CreateHolidayAsync(new DateOnly(2026, 6, 3), "Quote Holiday");

        var quote = await _api.Client.GetOkAsync<LeaveQuoteDto>(
            $"/api/leave-requests/quote?employeeId={employee.Id}&leaveTypeId={leaveType.Id}&startDate=2026-06-01&endDate=2026-06-07");

        Assert.Equal((7, 4m, 2), (quote.CalendarDays, quote.WorkingDays, quote.WeekendDays));
        Assert.Equal("Quote Holiday", Assert.Single(quote.Holidays).Name);
        Assert.Equal((2m, 0m, 2m, false), (quote.Balance, quote.Pending, quote.Available, quote.Allowed));
        Assert.Equal(RequestProblemCodes.InsufficientBalance, Assert.Single(quote.Problems).Code);
        Assert.Equal(0, (await _api.Client.GetOkAsync<PagedResult<LeaveRequestDto>>($"/api/leave-requests?employeeId={employee.Id}")).TotalCount);
    }

    [Fact]
    public async Task Quote_for_an_allowed_request_has_no_problems()
    {
        var (employee, leaveType) = await _api.EmployeeWithBalanceAsync(rate: 5m);

        var quote = await _api.Client.GetOkAsync<LeaveQuoteDto>(
            $"/api/leave-requests/quote?employeeId={employee.Id}&leaveTypeId={leaveType.Id}&startDate=2026-06-08&endDate=2026-06-09");

        Assert.True(quote.Allowed);
        Assert.Empty(quote.Problems);
    }

    [Fact]
    public async Task List_filters_and_orders_by_start_date()
    {
        var (employee, leaveType) = await _api.EmployeeWithBalanceAsync(rate: 5m);
        var early = await _api.ApprovedAsync(employee.Id, leaveType.Id, Monday, Monday);
        var middle = await _api.SubmitAsync(employee.Id, leaveType.Id, Monday.AddDays(7), Monday.AddDays(7));
        var late = await _api.SubmitAsync(employee.Id, leaveType.Id, Monday.AddDays(14), Monday.AddDays(14));

        var all = await _api.Client.GetOkAsync<PagedResult<LeaveRequestDto>>($"/api/leave-requests?employeeId={employee.Id}");
        var submitted = await _api.Client.GetOkAsync<PagedResult<LeaveRequestDto>>($"/api/leave-requests?employeeId={employee.Id}&status=Submitted&leaveTypeId={leaveType.Id}");
        var inRange = await _api.Client.GetOkAsync<PagedResult<LeaveRequestDto>>(
            $"/api/leave-requests?employeeId={employee.Id}&from={Monday.AddDays(1):yyyy-MM-dd}&to={Monday.AddDays(7):yyyy-MM-dd}");
        var page = await _api.Client.GetOkAsync<PagedResult<LeaveRequestDto>>($"/api/leave-requests?employeeId={employee.Id}&pageSize=2&page=2");

        Assert.Equal([late.Id, middle.Id, early.Id], all.Items.Select(r => r.Id));
        Assert.Equal([late.Id, middle.Id], submitted.Items.Select(r => r.Id));
        Assert.Equal(middle.Id, Assert.Single(inRange.Items).Id);
        Assert.Equal(early.Id, Assert.Single(page.Items).Id);
    }

    [Fact]
    public async Task Unknown_request_is_not_found()
    {
        await (await _api.Client.GetAsync("/api/leave-requests/999999")).ProblemAsync(HttpStatusCode.NotFound);
        await (await _api.ApproveAsync(999999)).ProblemAsync(HttpStatusCode.NotFound);
    }
}
