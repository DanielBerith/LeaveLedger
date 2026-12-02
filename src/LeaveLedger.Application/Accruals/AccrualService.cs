using LeaveLedger.Application.Abstractions;
using LeaveLedger.Application.Common;
using LeaveLedger.Domain.Accruals;
using LeaveLedger.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace LeaveLedger.Application.Accruals;

/// <summary>
/// Runs the month end: accrual, carry-over at the end of December, and expiry of carried-over days.
/// Each account accrues a month at most once, so a month can be run again to pick up employees or
/// leave types added since, without paying anyone twice.
/// </summary>
public sealed class AccrualService(
    IAppDbContext db,
    MonthEndProcessor processor,
    TimeProvider timeProvider,
    ICurrentUser currentUser)
{
    public const string EntityName = "Accrual run";

    public static ValidationResult Validate(RunAccrualRequest request) => new ValidationBuilder()
        .Must(request.Year is not null || request.Month is null, "year", "Required when month is given.")
        .Must(request.Month is not null || request.Year is null, "month", "Required when year is given.")
        .Range(request.Year, "year", YearMonth.MinYear, YearMonth.MaxYear)
        .Range(request.Month, "month", 1, 12)
        .Build();

    public static ValidationResult Validate(AccrualRunQuery query) => new ValidationBuilder()
        .Range(query.Year, "year", YearMonth.MinYear, YearMonth.MaxYear)
        .Defined(query.Trigger, "trigger")
        .Paging(query)
        .Build();

    /// <summary>Runs one month by hand; by default the previous month.</summary>
    public async Task<AccrualRunDto> RunAsync(RunAccrualRequest? request, CancellationToken cancellationToken)
    {
        request ??= new RunAccrualRequest(null, null);
        Validate(request).ThrowIfInvalid();

        var month = request is { Year: { } year, Month: { } monthNumber }
            ? new YearMonth(year, monthNumber)
            : YearMonth.Of(timeProvider.Today()).Previous();
        return await RunMonthAsync(month, AccrualTrigger.Manual, cancellationToken);
    }

    /// <summary>Runs every ended month that has not been run yet. Used by the scheduled job.</summary>
    public async Task<IReadOnlyList<AccrualRunDto>> RunDueAsync(CancellationToken cancellationToken)
    {
        var lastKey = await db.AccrualRuns.MaxAsync(r => (int?)r.Period, cancellationToken);
        var due = AccrualSchedule.DueMonths(timeProvider.Today(), lastKey is { } key ? YearMonth.FromKey(key) : null);
        var runs = new List<AccrualRunDto>();
        foreach (var month in due)
        {
            runs.Add(await RunMonthAsync(month, AccrualTrigger.Scheduled, cancellationToken));
        }

        return runs;
    }

    public async Task<PagedResult<AccrualRunDto>> ListAsync(AccrualRunQuery query, CancellationToken cancellationToken)
    {
        Validate(query).ThrowIfInvalid();

        var runs = db.AccrualRuns.AsNoTracking();
        if (query.Year is { } year)
        {
            var (first, last) = (new YearMonth(year, 1).Key, new YearMonth(year, 12).Key);
            runs = runs.Where(r => r.Period >= first && r.Period <= last);
        }

        if (query.Trigger is { } trigger)
        {
            runs = runs.Where(r => r.Trigger == trigger);
        }

        return await runs
            .OrderByDescending(r => r.Id)
            .ToPagedResultAsync(query, AccrualRunDto.From, cancellationToken);
    }

    public async Task<AccrualRunDto> GetAsync(int id, CancellationToken cancellationToken) =>
        AccrualRunDto.From(await db.AccrualRuns.AsNoTracking().FindRequiredAsync(id, EntityName, cancellationToken));

    private async Task<AccrualRunDto> RunMonthAsync(YearMonth month, AccrualTrigger trigger, CancellationToken cancellationToken)
    {
        var today = timeProvider.Today();
        if (!AccrualSchedule.HasEnded(month, today))
        {
            throw new BusinessRuleException(
                "month_not_ended",
                $"{month} has not ended yet. It can be run from {month.LastDay.AddDays(1):yyyy-MM-dd}.");
        }

        var employees = await db.Employees.AsNoTracking().ToListAsync(cancellationToken);
        var leaveTypes = await db.LeaveTypes.AsNoTracking().ToListAsync(cancellationToken);
        var accounts = await db.LeaveAccounts.Include(a => a.Entries).ToListAsync(cancellationToken);

        var now = timeProvider.GetUtcNow();
        var result = processor.Process(month, employees, leaveTypes, accounts, now);
        db.LeaveAccounts.AddRange(result.NewAccounts);
        var run = new AccrualRun(result, trigger, currentUser.Name, now);
        db.AccrualRuns.Add(run);
        await db.SaveChangesAsync(cancellationToken);
        return AccrualRunDto.From(run);
    }
}
