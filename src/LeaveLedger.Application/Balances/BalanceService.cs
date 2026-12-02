using LeaveLedger.Application.Abstractions;
using LeaveLedger.Application.Common;
using LeaveLedger.Application.Employees;
using LeaveLedger.Application.LeaveTypes;
using LeaveLedger.Domain.Accounts;
using LeaveLedger.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace LeaveLedger.Application.Balances;

public sealed class BalanceService(IAppDbContext db, TimeProvider timeProvider)
{
    public static ValidationResult Validate(BalanceQuery query) => new ValidationBuilder()
        .Range(query.Year, "year", DateRules.Earliest.Year, DateRules.Latest.Year)
        .Build();

    public static ValidationResult Validate(LedgerQuery query) => new ValidationBuilder()
        .Id(query.LeaveTypeId, "leaveTypeId", required: false)
        .Defined(query.Kind, "kind")
        .Date(query.From, "from")
        .Date(query.To, "to")
        .DateRange(query.From, query.To, "to", "from")
        .Paging(query)
        .Build();

    /// <summary>
    /// One balance per leave type: every active type, and inactive types the employee still has an
    /// account for. The yearly figures are for <see cref="BalanceQuery.Year"/>, by default the current year.
    /// </summary>
    public async Task<EmployeeBalancesDto> GetBalancesAsync(int employeeId, BalanceQuery query, CancellationToken cancellationToken)
    {
        Validate(query).ThrowIfInvalid();

        var employee = await db.Employees.AsNoTracking().FindRequiredAsync(employeeId, EmployeeService.EntityName, cancellationToken);
        var today = timeProvider.Today();
        var year = query.Year ?? today.Year;
        var accounts = await db.LeaveAccounts.AsNoTracking()
            .Include(a => a.Entries)
            .Where(a => a.EmployeeId == employeeId)
            .ToDictionaryAsync(a => a.LeaveTypeId, cancellationToken);
        var leaveTypes = await db.LeaveTypes.AsNoTracking().OrderBy(t => t.Code).ToListAsync(cancellationToken);

        var balances = new List<LeaveBalanceDto>();
        foreach (var leaveType in leaveTypes.Where(t => t.IsActive || accounts.ContainsKey(t.Id)))
        {
            accounts.TryGetValue(leaveType.Id, out var account);
            var totals = LedgerStatement.TotalsFor(account?.Entries ?? [], year);
            var balance = account?.Balance ?? 0m;
            balances.Add(new LeaveBalanceDto(
                leaveType.Id,
                leaveType.Code,
                leaveType.Name,
                balance,
                account?.PendingDays ?? 0m,
                account?.Available ?? 0m,
                totals.Accrued,
                totals.Taken,
                totals.Forfeited,
                totals.Expired,
                account?.CarriedOverDays ?? 0m,
                account?.CarryOverExpiresOn,
                account?.LastAccruedMonth?.ToString(),
                leaveType.Rules.IsLow(balance)));
        }

        return new EmployeeBalancesDto(employee.Id, employee.EmployeeNumber, employee.DisplayName, today, year, balances);
    }

    /// <summary>The employee's ledger in date order with a running balance per leave type.</summary>
    public async Task<LedgerDto> GetLedgerAsync(int employeeId, LedgerQuery query, CancellationToken cancellationToken)
    {
        Validate(query).ThrowIfInvalid();

        var employee = await db.Employees.AsNoTracking().FindRequiredAsync(employeeId, EmployeeService.EntityName, cancellationToken);
        if (query.LeaveTypeId is { } leaveTypeId)
        {
            await db.LeaveTypes.AsNoTracking().FindRequiredAsync(leaveTypeId, LeaveTypeService.EntityName, cancellationToken);
        }

        var accounts = await db.LeaveAccounts.AsNoTracking()
            .Include(a => a.Entries)
            .Where(a => a.EmployeeId == employee.Id && (query.LeaveTypeId == null || a.LeaveTypeId == query.LeaveTypeId))
            .ToListAsync(cancellationToken);
        var typeIds = accounts.Select(a => a.LeaveTypeId).ToList();
        var codes = await db.LeaveTypes.AsNoTracking()
            .Where(t => typeIds.Contains(t.Id))
            .ToDictionaryAsync(t => t.Id, t => t.Code, cancellationToken);

        var summaries = new List<LedgerAccountDto>();
        var lines = new List<LedgerLineDto>();
        foreach (var account in accounts.OrderBy(a => codes[a.LeaveTypeId], StringComparer.Ordinal))
        {
            var code = codes[account.LeaveTypeId];
            var statement = LedgerStatement.Build(account.Entries, query.From, query.To, query.Kind);
            summaries.Add(new LedgerAccountDto(account.LeaveTypeId, code, statement.OpeningBalance, statement.ClosingBalance));
            lines.AddRange(statement.Lines.Select(line => new LedgerLineDto(
                line.Entry.Id,
                account.LeaveTypeId,
                code,
                line.Entry.Kind,
                line.Entry.Days,
                line.Entry.EffectiveDate,
                line.Entry.Period is { } period ? YearMonth.FromKey(period).ToString() : null,
                line.Entry.LeaveRequestId,
                line.Entry.Description,
                line.Entry.PostedAt,
                line.RunningBalance)));
        }

        var ordered = lines
            .OrderBy(l => l.EffectiveDate)
            .ThenBy(l => l.PostedAt)
            .ThenBy(l => l.EntryId)
            .ToList();
        return new LedgerDto(employee.Id, query.From, query.To, summaries, ordered.ToPagedResult(query));
    }
}
