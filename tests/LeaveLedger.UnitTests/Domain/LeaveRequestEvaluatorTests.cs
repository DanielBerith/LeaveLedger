using LeaveLedger.Domain.Holidays;
using LeaveLedger.Domain.Requests;
using static LeaveLedger.UnitTests.TestData;

namespace LeaveLedger.UnitTests.Domain;

public class LeaveRequestEvaluatorTests
{
    private static readonly LeaveRequestEvaluator Evaluator = new();
    private static readonly DateOnly EmployeeStart = new(2025, 1, 1);

    private static LeaveRequestCheckInput Input(
        DateOnly? start = null,
        DateOnly? end = null,
        decimal available = 10m,
        bool employeeActive = true,
        bool leaveTypeActive = true,
        WorkingDayCalendar? calendar = null,
        params OpenRequest[] others)
    {
        var startDate = start ?? NextMonday;
        var endDate = end ?? startDate.AddDays(4);
        var days = (calendar ?? WorkingDayCalendar.WithoutHolidays).Breakdown(startDate, endDate);
        return new LeaveRequestCheckInput(employeeActive, EmployeeStart, leaveTypeActive, "ANNUAL", startDate, endDate, days, available, others);
    }

    private static IEnumerable<string> Codes(LeaveRequestCheckResult result) => result.Problems.Select(p => p.Code);

    [Fact]
    public void A_clean_request_is_allowed()
    {
        var result = Evaluator.Evaluate(Input());

        Assert.True(result.Allowed);
        Assert.Equal(5m, result.WorkingDays);
        Assert.Empty(result.Problems);
    }

    [Fact]
    public void Holidays_reduce_the_working_days()
    {
        var calendar = new WorkingDayCalendar([(NextMonday.AddDays(2), "Company Day")]);

        Assert.Equal(4m, Evaluator.Evaluate(Input(calendar: calendar)).WorkingDays);
    }

    [Fact]
    public void Inactive_employee_is_reported()
    {
        var result = Evaluator.Evaluate(Input(employeeActive: false));

        Assert.Equal([RequestProblemCodes.EmployeeInactive], Codes(result));
    }

    [Fact]
    public void Inactive_leave_type_is_reported_with_its_code()
    {
        var problem = Assert.Single(Evaluator.Evaluate(Input(leaveTypeActive: false)).Problems);

        Assert.Equal(RequestProblemCodes.LeaveTypeInactive, problem.Code);
        Assert.Equal("Leave type ANNUAL is inactive.", problem.Message);
    }

    [Fact]
    public void Leave_before_the_employee_started_is_reported()
    {
        var problem = Assert.Single(Evaluator.Evaluate(Input(start: new DateOnly(2024, 12, 30), end: new DateOnly(2025, 1, 2))).Problems);

        Assert.Equal(RequestProblemCodes.BeforeStartDate, problem.Code);
        Assert.Contains("2025-01-01", problem.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_range_without_working_days_is_reported()
    {
        var saturday = NextMonday.AddDays(5);

        var result = Evaluator.Evaluate(Input(start: saturday, end: saturday.AddDays(1), available: 0m));

        Assert.Equal([RequestProblemCodes.NoWorkingDays], Codes(result));
        Assert.Equal(0m, result.WorkingDays);
    }

    [Fact]
    public void Requests_above_the_available_balance_are_reported()
    {
        var problem = Assert.Single(Evaluator.Evaluate(Input(available: 4.5m)).Problems);

        Assert.Equal(RequestProblemCodes.InsufficientBalance, problem.Code);
        Assert.Equal("5 working days are needed but only 4.5 are available.", problem.Message);
    }

    [Fact]
    public void Exactly_the_available_balance_is_allowed()
    {
        Assert.True(Evaluator.Evaluate(Input(available: 5m)).Allowed);
    }

    [Fact]
    public void A_negative_available_balance_is_shown_as_zero()
    {
        var problem = Assert.Single(Evaluator.Evaluate(Input(available: -2m)).Problems);

        Assert.EndsWith("only 0 are available.", problem.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(LeaveRequestStatus.Submitted)]
    [InlineData(LeaveRequestStatus.Approved)]
    public void Open_requests_on_the_same_days_are_reported(LeaveRequestStatus status)
    {
        var other = new OpenRequest(12, NextMonday.AddDays(4), NextMonday.AddDays(8), status);

        var problem = Assert.Single(Evaluator.Evaluate(Input(others: other)).Problems);

        Assert.Equal(RequestProblemCodes.OverlappingRequest, problem.Code);
        Assert.Equal([12], problem.RequestIds);
        Assert.Contains($"12 ({NextMonday.AddDays(4):yyyy-MM-dd} to {NextMonday.AddDays(8):yyyy-MM-dd}, {status})", problem.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(LeaveRequestStatus.Rejected)]
    [InlineData(LeaveRequestStatus.Cancelled)]
    public void Closed_requests_do_not_block_the_dates(LeaveRequestStatus status)
    {
        var other = new OpenRequest(12, NextMonday, NextMonday.AddDays(4), status);

        Assert.True(Evaluator.Evaluate(Input(others: other)).Allowed);
    }

    [Fact]
    public void Requests_on_other_days_do_not_overlap()
    {
        var before = new OpenRequest(1, NextMonday.AddDays(-7), NextMonday.AddDays(-1), LeaveRequestStatus.Approved);
        var after = new OpenRequest(2, NextMonday.AddDays(5), NextMonday.AddDays(6), LeaveRequestStatus.Submitted);

        Assert.True(Evaluator.Evaluate(Input(others: [before, after])).Allowed);
    }

    [Fact]
    public void Several_overlaps_are_listed_in_date_order_in_one_problem()
    {
        var later = new OpenRequest(9, NextMonday.AddDays(3), NextMonday.AddDays(3), LeaveRequestStatus.Approved);
        var earlier = new OpenRequest(15, NextMonday, NextMonday, LeaveRequestStatus.Submitted);

        var problem = Assert.Single(Evaluator.Evaluate(Input(others: [later, earlier])).Problems);

        Assert.Equal([15, 9], problem.RequestIds);
    }

    [Fact]
    public void Every_problem_is_reported_in_a_fixed_order()
    {
        var other = new OpenRequest(3, NextMonday, NextMonday, LeaveRequestStatus.Approved);

        var result = Evaluator.Evaluate(Input(available: 1m, employeeActive: false, leaveTypeActive: false, others: other));

        Assert.Equal(
            [RequestProblemCodes.EmployeeInactive, RequestProblemCodes.LeaveTypeInactive, RequestProblemCodes.OverlappingRequest, RequestProblemCodes.InsufficientBalance],
            Codes(result));
        Assert.False(result.Allowed);
    }

    [Fact]
    public void Rejection_message_counts_the_problems()
    {
        var one = new LeaveRequestRejectedException([new RequestProblem("a", "A", [])]);
        var two = new LeaveRequestRejectedException([new RequestProblem("a", "A", []), new RequestProblem("b", "B", [])]);

        Assert.Equal("The leave request cannot be submitted (1 problem).", one.Message);
        Assert.Equal("The leave request cannot be submitted (2 problems).", two.Message);
        Assert.Equal("leave_request_not_allowed", two.Code);
        Assert.Equal(2, two.Problems.Count);
    }
}
