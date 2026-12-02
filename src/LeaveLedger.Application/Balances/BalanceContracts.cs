using LeaveLedger.Application.Common;
using LeaveLedger.Domain.Accounts;

namespace LeaveLedger.Application.Balances;

public sealed record BalanceQuery(int? Year = null);

public sealed record LeaveBalanceDto(
    int LeaveTypeId,
    string LeaveTypeCode,
    string LeaveTypeName,
    decimal Balance,
    decimal Pending,
    decimal Available,
    decimal AccruedInYear,
    decimal TakenInYear,
    decimal ForfeitedInYear,
    decimal ExpiredInYear,
    decimal CarriedOver,
    DateOnly? CarryOverExpiresOn,
    string? LastAccruedMonth,
    bool IsLow);

public sealed record EmployeeBalancesDto(
    int EmployeeId,
    string EmployeeNumber,
    string DisplayName,
    DateOnly AsOf,
    int Year,
    IReadOnlyList<LeaveBalanceDto> Balances);

public sealed record LedgerQuery(
    int? LeaveTypeId = null,
    LedgerEntryKind? Kind = null,
    DateOnly? From = null,
    DateOnly? To = null,
    int? Page = null,
    int? PageSize = null) : IPagedQuery;

public sealed record LedgerAccountDto(int LeaveTypeId, string LeaveTypeCode, decimal OpeningBalance, decimal ClosingBalance);

public sealed record LedgerLineDto(
    int EntryId,
    int LeaveTypeId,
    string LeaveTypeCode,
    LedgerEntryKind Kind,
    decimal Days,
    DateOnly EffectiveDate,
    string? Period,
    int? LeaveRequestId,
    string Description,
    DateTimeOffset PostedAt,
    decimal RunningBalance);

public sealed record LedgerDto(
    int EmployeeId,
    DateOnly? From,
    DateOnly? To,
    IReadOnlyList<LedgerAccountDto> Accounts,
    PagedResult<LedgerLineDto> Entries);
