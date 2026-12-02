using System.Globalization;
using LeaveLedger.Domain.Common;
using LeaveLedger.Domain.Holidays;

namespace LeaveLedger.Domain.Requests;

public static class RequestProblemCodes
{
    public const string EmployeeInactive = "employee_inactive";
    public const string LeaveTypeInactive = "leave_type_inactive";
    public const string BeforeStartDate = "before_start_date";
    public const string NoWorkingDays = "no_working_days";
    public const string OverlappingRequest = "overlapping_request";
    public const string InsufficientBalance = "insufficient_balance";
}

/// <summary>A reason why a leave request cannot be submitted.</summary>
public sealed record RequestProblem(string Code, string Message, IReadOnlyList<int> RequestIds);

/// <summary>An open request of the same employee, used for the overlap check.</summary>
public sealed record OpenRequest(int Id, DateOnly StartDate, DateOnly EndDate, LeaveRequestStatus Status);

public sealed record LeaveRequestCheckInput(
    bool EmployeeIsActive,
    DateOnly EmployeeStartDate,
    bool LeaveTypeIsActive,
    string LeaveTypeCode,
    DateOnly StartDate,
    DateOnly EndDate,
    DayBreakdown Days,
    decimal Available,
    IReadOnlyList<OpenRequest> OtherRequests);

public sealed record LeaveRequestCheckResult(decimal WorkingDays, IReadOnlyList<RequestProblem> Problems)
{
    public bool Allowed => Problems.Count == 0;
}

public sealed class LeaveRequestRejectedException(IReadOnlyList<RequestProblem> problems)
    : DomainException(
        "leave_request_not_allowed",
        string.Create(CultureInfo.InvariantCulture, $"The leave request cannot be submitted ({problems.Count} problem{(problems.Count == 1 ? string.Empty : "s")})."))
{
    public IReadOnlyList<RequestProblem> Problems { get; } = problems;
}

/// <summary>Checks a new leave request: the employee and leave type, the dates, overlaps and the balance.</summary>
public sealed class LeaveRequestEvaluator
{
    public LeaveRequestCheckResult Evaluate(LeaveRequestCheckInput input)
    {
        var problems = new List<RequestProblem>();
        decimal workingDays = input.Days.WorkingDays;

        if (!input.EmployeeIsActive)
        {
            problems.Add(new RequestProblem(RequestProblemCodes.EmployeeInactive, "The employee is inactive and cannot request leave.", []));
        }

        if (!input.LeaveTypeIsActive)
        {
            problems.Add(new RequestProblem(RequestProblemCodes.LeaveTypeInactive, $"Leave type {input.LeaveTypeCode} is inactive.", []));
        }

        if (input.StartDate < input.EmployeeStartDate)
        {
            problems.Add(new RequestProblem(
                RequestProblemCodes.BeforeStartDate,
                $"Leave cannot start before the employee's start date of {input.EmployeeStartDate:yyyy-MM-dd}.", []));
        }

        if (workingDays == 0m)
        {
            problems.Add(new RequestProblem(
                RequestProblemCodes.NoWorkingDays,
                $"{input.StartDate:yyyy-MM-dd} to {input.EndDate:yyyy-MM-dd} has no working days.", []));
        }

        var overlapping = input.OtherRequests
            .Where(r => r.Status is LeaveRequestStatus.Submitted or LeaveRequestStatus.Approved)
            .Where(r => r.StartDate <= input.EndDate && input.StartDate <= r.EndDate)
            .OrderBy(r => r.StartDate)
            .ThenBy(r => r.Id)
            .ToList();
        if (overlapping.Count > 0)
        {
            var described = string.Join(", ", overlapping.Select(r => $"{r.Id} ({r.StartDate:yyyy-MM-dd} to {r.EndDate:yyyy-MM-dd}, {r.Status})"));
            problems.Add(new RequestProblem(
                RequestProblemCodes.OverlappingRequest,
                $"The dates overlap request {described}.",
                overlapping.Select(r => r.Id).ToList()));
        }

        if (workingDays > 0m && workingDays > input.Available)
        {
            problems.Add(new RequestProblem(
                RequestProblemCodes.InsufficientBalance,
                $"{LeaveDays.Format(workingDays)} working days are needed but only {LeaveDays.Format(Math.Max(0m, input.Available))} are available.", []));
        }

        return new LeaveRequestCheckResult(workingDays, problems);
    }
}
