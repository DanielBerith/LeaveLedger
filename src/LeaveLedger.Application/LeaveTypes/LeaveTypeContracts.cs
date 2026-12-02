using LeaveLedger.Application.Common;
using LeaveLedger.Domain.LeaveTypes;

namespace LeaveLedger.Application.LeaveTypes;

public sealed record LeaveTypeDto(
    int Id,
    string Code,
    string Name,
    decimal MonthlyAccrualRate,
    decimal? CarryOverLimit,
    int? CarryOverExpiryMonths,
    decimal? LowBalanceThreshold,
    bool IsActive)
{
    public static LeaveTypeDto From(LeaveType leaveType) => new(
        leaveType.Id,
        leaveType.Code,
        leaveType.Name,
        leaveType.Rules.MonthlyAccrualRate,
        leaveType.Rules.CarryOverLimit,
        leaveType.Rules.CarryOverExpiryMonths,
        leaveType.Rules.LowBalanceThreshold,
        leaveType.IsActive);
}

public sealed record CreateLeaveTypeRequest(
    string? Code,
    string? Name,
    decimal? MonthlyAccrualRate,
    decimal? CarryOverLimit,
    int? CarryOverExpiryMonths,
    decimal? LowBalanceThreshold)
{
    public AccrualSettings ToSettings() => new(MonthlyAccrualRate!.Value, CarryOverLimit, CarryOverExpiryMonths, LowBalanceThreshold);
}

public sealed record UpdateLeaveTypeRequest(
    string? Name,
    decimal? MonthlyAccrualRate,
    decimal? CarryOverLimit,
    int? CarryOverExpiryMonths,
    decimal? LowBalanceThreshold)
{
    public AccrualSettings ToSettings() => new(MonthlyAccrualRate!.Value, CarryOverLimit, CarryOverExpiryMonths, LowBalanceThreshold);
}

public sealed record LeaveTypeQuery(
    string? Search = null,
    bool? IsActive = null,
    int? Page = null,
    int? PageSize = null) : IPagedQuery;
