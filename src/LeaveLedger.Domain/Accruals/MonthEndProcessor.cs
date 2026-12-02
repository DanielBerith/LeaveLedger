using LeaveLedger.Domain.Accounts;
using LeaveLedger.Domain.Common;
using LeaveLedger.Domain.Employees;
using LeaveLedger.Domain.LeaveTypes;

namespace LeaveLedger.Domain.Accruals;

public enum AccrualDecision
{
    Accrue,
    AlreadyAccrued,
    NotStarted,
    EmployeeInactive,
    PreviousYearOpen,
}

public sealed record PlannedAccrual(int EmployeeId, int LeaveTypeId, AccrualDecision Decision, decimal Days);

public sealed record MonthEndResult(
    YearMonth Month,
    IReadOnlyList<PlannedAccrual> Plan,
    IReadOnlyList<LeaveAccount> NewAccounts,
    int AccountsClosed,
    decimal DaysForfeited,
    int CarryOversExpired,
    decimal DaysExpired)
{
    public int Accrued => Count(AccrualDecision.Accrue);

    public decimal DaysAccrued => Plan.Where(p => p.Decision == AccrualDecision.Accrue).Sum(p => p.Days);

    public int Count(AccrualDecision decision) => Plan.Count(p => p.Decision == decision);
}

/// <summary>
/// Everything that happens at the end of a month, without any database access: accrue each active
/// leave type for each employee once, apply the carry-over limits after December, and expire
/// carried-over days whose expiry date has passed.
/// </summary>
public sealed class MonthEndProcessor
{
    public IReadOnlyList<PlannedAccrual> Plan(
        YearMonth month,
        IReadOnlyCollection<Employee> employees,
        IReadOnlyCollection<LeaveType> leaveTypes,
        IReadOnlyCollection<LeaveAccount> accounts)
    {
        var accountsByKey = accounts.ToDictionary(a => (a.EmployeeId, a.LeaveTypeId));
        var plan = new List<PlannedAccrual>();
        foreach (var employee in employees.OrderBy(e => e.Id))
        {
            foreach (var leaveType in leaveTypes.Where(t => t.IsActive).OrderBy(t => t.Id))
            {
                accountsByKey.TryGetValue((employee.Id, leaveType.Id), out var account);
                var days = leaveType.Rules.AccrualFor(month, employee.StartDate);
                var decision = Decide(month, employee, account, days);
                plan.Add(new PlannedAccrual(employee.Id, leaveType.Id, decision, decision == AccrualDecision.Accrue ? days : 0m));
            }
        }

        return plan;
    }

    /// <summary>Applies the month end to the accounts. Accounts created on the way are returned in the result.</summary>
    public MonthEndResult Process(
        YearMonth month,
        IReadOnlyCollection<Employee> employees,
        IReadOnlyCollection<LeaveType> leaveTypes,
        IList<LeaveAccount> accounts,
        DateTimeOffset now)
    {
        var plan = Plan(month, employees, leaveTypes, accounts.AsReadOnly());
        var newAccounts = new List<LeaveAccount>();
        var accountsByKey = accounts.ToDictionary(a => (a.EmployeeId, a.LeaveTypeId));
        foreach (var item in plan.Where(p => p.Decision == AccrualDecision.Accrue))
        {
            if (!accountsByKey.TryGetValue((item.EmployeeId, item.LeaveTypeId), out var account))
            {
                account = new LeaveAccount(item.EmployeeId, item.LeaveTypeId);
                accountsByKey.Add((item.EmployeeId, item.LeaveTypeId), account);
                accounts.Add(account);
                newAccounts.Add(account);
            }

            account.Accrue(month, item.Days, now);
        }

        var rulesByType = leaveTypes.ToDictionary(t => t.Id, t => t.Rules);
        var closed = 0;
        var forfeited = 0m;
        if (month.Month == 12)
        {
            foreach (var account in accounts.Where(a => a.CanCloseYear(month.Year) && rulesByType.ContainsKey(a.LeaveTypeId)))
            {
                forfeited += account.CloseYear(month.Year, rulesByType[account.LeaveTypeId], now).Forfeited;
                closed++;
            }
        }

        var expiredCount = 0;
        var expiredDays = 0m;
        foreach (var account in accounts.Where(a => a.CarryOverExpiresOn <= month.LastDay && rulesByType.ContainsKey(a.LeaveTypeId)))
        {
            var expired = account.ExpireCarryOver(month.LastDay, rulesByType[account.LeaveTypeId], now);
            if (expired > 0m)
            {
                expiredCount++;
                expiredDays += expired;
            }
        }

        return new MonthEndResult(month, plan, newAccounts, closed, forfeited, expiredCount, expiredDays);
    }

    private static AccrualDecision Decide(YearMonth month, Employee employee, LeaveAccount? account, decimal days)
    {
        if (!employee.IsActive)
        {
            return AccrualDecision.EmployeeInactive;
        }

        if (days <= 0m)
        {
            return AccrualDecision.NotStarted;
        }

        if (account is null)
        {
            return AccrualDecision.Accrue;
        }

        if (account.HasAccrued(month) || account.ClosedThroughYear >= month.Year)
        {
            return AccrualDecision.AlreadyAccrued;
        }

        return account.HasOpenYearBefore(month) ? AccrualDecision.PreviousYearOpen : AccrualDecision.Accrue;
    }
}
