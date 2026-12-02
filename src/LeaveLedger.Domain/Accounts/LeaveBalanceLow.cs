using LeaveLedger.Domain.Common;

namespace LeaveLedger.Domain.Accounts;

/// <summary>Raised when a balance drops below the leave type's low balance threshold.</summary>
public sealed record LeaveBalanceLow(
    int EmployeeId,
    int LeaveTypeId,
    decimal Balance,
    decimal Threshold,
    DateTimeOffset OccurredAt) : IDomainEvent;
