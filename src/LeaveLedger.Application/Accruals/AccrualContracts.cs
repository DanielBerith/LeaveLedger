using LeaveLedger.Application.Common;
using LeaveLedger.Domain.Accruals;

namespace LeaveLedger.Application.Accruals;

public sealed record RunAccrualRequest(int? Year, int? Month);

public sealed record AccrualRunDto(
    int Id,
    string Period,
    AccrualTrigger Trigger,
    string RunBy,
    DateTimeOffset RanAt,
    int AccountsAccrued,
    decimal DaysAccrued,
    int AlreadyAccrued,
    int NotStarted,
    int EmployeesInactive,
    int PreviousYearOpen,
    int AccountsClosed,
    decimal DaysForfeited,
    int CarryOversExpired,
    decimal DaysExpired)
{
    public static AccrualRunDto From(AccrualRun run) => new(
        run.Id,
        run.Month.ToString(),
        run.Trigger,
        run.RunBy,
        run.RanAt,
        run.AccountsAccrued,
        run.DaysAccrued,
        run.AlreadyAccrued,
        run.NotStarted,
        run.EmployeesInactive,
        run.PreviousYearOpen,
        run.AccountsClosed,
        run.DaysForfeited,
        run.CarryOversExpired,
        run.DaysExpired);
}

public sealed record AccrualRunQuery(
    int? Year = null,
    AccrualTrigger? Trigger = null,
    int? Page = null,
    int? PageSize = null) : IPagedQuery;
