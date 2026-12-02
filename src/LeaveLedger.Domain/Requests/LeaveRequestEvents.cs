using LeaveLedger.Domain.Common;

namespace LeaveLedger.Domain.Requests;

public sealed record LeaveRequestSubmitted(
    int RequestId,
    int EmployeeId,
    int LeaveTypeId,
    DateOnly StartDate,
    DateOnly EndDate,
    decimal WorkingDays,
    DateTimeOffset OccurredAt) : IDomainEvent;

public sealed record LeaveRequestApproved(
    int RequestId,
    int EmployeeId,
    int LeaveTypeId,
    DateOnly StartDate,
    DateOnly EndDate,
    decimal WorkingDays,
    string ApprovedBy,
    DateTimeOffset OccurredAt) : IDomainEvent;
