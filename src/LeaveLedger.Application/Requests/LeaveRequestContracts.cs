using LeaveLedger.Application.Common;
using LeaveLedger.Application.Holidays;
using LeaveLedger.Domain.Requests;

namespace LeaveLedger.Application.Requests;

public sealed record LeaveRequestDto(
    int Id,
    int EmployeeId,
    string EmployeeNumber,
    int LeaveTypeId,
    string LeaveTypeCode,
    DateOnly StartDate,
    DateOnly EndDate,
    decimal WorkingDays,
    string? Reason,
    LeaveRequestStatus Status,
    string SubmittedBy,
    DateTimeOffset SubmittedAt,
    string? DecidedBy,
    DateTimeOffset? DecidedAt,
    string? DecisionComment,
    string? CancelledBy,
    DateTimeOffset? CancelledAt,
    string? CancellationReason,
    IReadOnlyList<LeaveRequestStatus> AllowedTransitions)
{
    public static LeaveRequestDto From(LeaveRequest request, string employeeNumber, string leaveTypeCode) => new(
        request.Id,
        request.EmployeeId,
        employeeNumber,
        request.LeaveTypeId,
        leaveTypeCode,
        request.StartDate,
        request.EndDate,
        request.WorkingDays,
        request.Reason,
        request.Status,
        request.SubmittedBy,
        request.SubmittedAt,
        request.DecidedBy,
        request.DecidedAt,
        request.DecisionComment,
        request.CancelledBy,
        request.CancelledAt,
        request.CancellationReason,
        request.AllowedTransitions);
}

public sealed record SubmitLeaveRequest(int? EmployeeId, int? LeaveTypeId, DateOnly? StartDate, DateOnly? EndDate, string? Reason);

public sealed record LeaveQuoteQuery(int? EmployeeId = null, int? LeaveTypeId = null, DateOnly? StartDate = null, DateOnly? EndDate = null);

public sealed record LeaveQuoteDto(
    int EmployeeId,
    int LeaveTypeId,
    DateOnly StartDate,
    DateOnly EndDate,
    int CalendarDays,
    decimal WorkingDays,
    int WeekendDays,
    IReadOnlyList<HolidayInRangeDto> Holidays,
    decimal Balance,
    decimal Pending,
    decimal Available,
    bool Allowed,
    IReadOnlyList<RequestProblem> Problems);

public sealed record ApproveLeaveRequest(string? Comment);

public sealed record RejectLeaveRequest(string? Reason);

public sealed record CancelLeaveRequest(string? Reason);

public sealed record LeaveRequestQuery(
    int? EmployeeId = null,
    int? LeaveTypeId = null,
    LeaveRequestStatus? Status = null,
    DateOnly? From = null,
    DateOnly? To = null,
    int? Page = null,
    int? PageSize = null) : IPagedQuery;
