using LeaveLedger.Domain.Common;
using LeaveLedger.Domain.LeaveTypes;

namespace LeaveLedger.Domain.Accounts;

/// <summary>
/// The balance of one leave type for one employee, with the ledger that explains it. Every change to
/// the balance goes through a ledger entry, and the version number stops two requests spending the same
/// days at once.
/// </summary>
public sealed class LeaveAccount : AggregateRoot
{
    private readonly List<LedgerEntry> _entries = [];

    private LeaveAccount()
    {
    }

    public LeaveAccount(int employeeId, int leaveTypeId)
    {
        EmployeeId = employeeId;
        LeaveTypeId = leaveTypeId;
    }

    public int EmployeeId { get; private set; }

    public int LeaveTypeId { get; private set; }

    /// <summary>Sum of all ledger entries, including approved leave that has not been taken yet.</summary>
    public decimal Balance { get; private set; }

    /// <summary>Days held by submitted requests that are waiting for a decision.</summary>
    public decimal PendingDays { get; private set; }

    public decimal Available => Balance - PendingDays;

    /// <summary>The last accrued month as yyyyMM.</summary>
    public int? LastAccruedPeriod { get; private set; }

    public int? ClosedThroughYear { get; private set; }

    /// <summary>Days carried over at the last year end.</summary>
    public decimal CarriedOverDays { get; private set; }

    /// <summary>When unused carried-over days expire; cleared once the expiry has been processed.</summary>
    public DateOnly? CarryOverExpiresOn { get; private set; }

    public IReadOnlyList<LedgerEntry> Entries => _entries;

    public YearMonth? LastAccruedMonth => LastAccruedPeriod is { } key ? YearMonth.FromKey(key) : null;

    public bool HasAccrued(YearMonth month) => LastAccruedPeriod is { } last && month.Key <= last;

    /// <summary>A year can be closed once, and not after a later year has started accruing.</summary>
    public bool CanCloseYear(int year) =>
        (ClosedThroughYear ?? int.MinValue) < year
        && (LastAccruedMonth is not { } last || last.Year <= year);

    /// <summary>True when the account has accrued in an earlier year that has not been closed.</summary>
    public bool HasOpenYearBefore(YearMonth month) =>
        LastAccruedMonth is { } last && last.Year < month.Year && (ClosedThroughYear ?? int.MinValue) < last.Year;

    public LedgerEntry Accrue(YearMonth month, decimal days, DateTimeOffset now)
    {
        Guard.PositiveDays(days, "Accrued days");
        if (HasAccrued(month))
        {
            throw new BusinessRuleException(
                "already_accrued",
                $"Leave has already been accrued up to {LastAccruedMonth}; {month} cannot be accrued again.");
        }

        if (ClosedThroughYear >= month.Year)
        {
            throw new BusinessRuleException("year_closed", $"The year {month.Year} has been closed for this account.");
        }

        if (HasOpenYearBefore(month))
        {
            throw new BusinessRuleException(
                "previous_year_open",
                $"The year {LastAccruedMonth!.Value.Year} must be closed before {month} can be accrued.");
        }

        LastAccruedPeriod = month.Key;
        return Post(LedgerEntryKind.Accrual, days, month.LastDay, month, null, $"Accrual for {month}", now);
    }

    /// <summary>Holds days for a submitted request so that they cannot be requested twice.</summary>
    public void Reserve(decimal days)
    {
        Guard.PositiveDays(days, "Requested days");
        if (days > Available)
        {
            throw InsufficientBalance(days);
        }

        PendingDays += days;
    }

    /// <summary>Releases days held for a request that was rejected or cancelled before approval.</summary>
    public void Release(decimal days)
    {
        Guard.PositiveDays(days, "Released days");
        if (days > PendingDays)
        {
            throw new InvalidOperationException($"Cannot release {LeaveDays.Format(days)} days; only {LeaveDays.Format(PendingDays)} are pending.");
        }

        PendingDays -= days;
    }

    /// <summary>Books the days of an approved request against the balance.</summary>
    public LedgerEntry Take(int leaveRequestId, decimal days, DateOnly leaveStart, AccrualRules rules, DateTimeOffset now)
    {
        Guard.PositiveDays(days, "Taken days");
        if (days > PendingDays)
        {
            throw new InvalidOperationException($"Only {LeaveDays.Format(PendingDays)} days are pending; {LeaveDays.Format(days)} cannot be taken.");
        }

        if (days > Balance)
        {
            throw new BusinessRuleException(
                "insufficient_balance",
                $"{LeaveDays.Format(days)} days are needed but the balance is only {LeaveDays.Format(Balance)}.");
        }

        PendingDays -= days;
        var before = Balance;
        var entry = Post(LedgerEntryKind.Taken, -days, leaveStart, null, leaveRequestId, $"Leave request {leaveRequestId}", now);
        RaiseIfLow(before, rules, now);
        return entry;
    }

    /// <summary>Gives back the days of an approved request that was cancelled.</summary>
    public LedgerEntry Restore(int leaveRequestId, decimal days, DateOnly leaveStart, DateTimeOffset now)
    {
        Guard.PositiveDays(days, "Restored days");
        return Post(LedgerEntryKind.Restored, days, leaveStart, null, leaveRequestId, $"Leave request {leaveRequestId} cancelled", now);
    }

    /// <summary>Applies the carry-over limit at the end of <paramref name="year"/>.</summary>
    public CarryOverOutcome CloseYear(int year, AccrualRules rules, DateTimeOffset now)
    {
        if (!CanCloseYear(year))
        {
            throw new BusinessRuleException("year_already_closed", $"The year {year} cannot be closed for this account again.");
        }

        var before = Balance;
        var outcome = rules.CarryOver(year, Balance);
        if (outcome.Forfeited > 0m)
        {
            var december = new YearMonth(year, 12);
            Post(LedgerEntryKind.Forfeited, -outcome.Forfeited, december.LastDay, december, null, $"Above the carry-over limit at the end of {year}", now);
        }

        ClosedThroughYear = year;
        CarriedOverDays = outcome.Carried;
        CarryOverExpiresOn = outcome.ExpiresOn;
        RaiseIfLow(before, rules, now);
        return outcome;
    }

    /// <summary>
    /// Expires the carried-over days not used by the expiry date. Leave starting between 1 January and the
    /// expiry date counts as using carried-over days first. Needs the ledger entries to be loaded.
    /// </summary>
    public decimal ExpireCarryOver(DateOnly asOf, AccrualRules rules, DateTimeOffset now)
    {
        if (CarryOverExpiresOn is not { } expiresOn || expiresOn > asOf)
        {
            return 0m;
        }

        var yearStart = new DateOnly(expiresOn.Year, 1, 1);
        var used = -_entries
            .Where(e => e.IsLeaveMovement && e.EffectiveDate >= yearStart && e.EffectiveDate <= expiresOn)
            .Sum(e => e.Days);
        var expired = AccrualRules.ExpiringDays(CarriedOverDays, used, Balance);
        CarryOverExpiresOn = null;
        if (expired <= 0m)
        {
            return 0m;
        }

        var before = Balance;
        Post(
            LedgerEntryKind.Expired,
            -expired,
            expiresOn,
            YearMonth.Of(expiresOn),
            null,
            $"Carried-over days from {expiresOn.Year - 1} not used by {expiresOn:yyyy-MM-dd}",
            now);
        RaiseIfLow(before, rules, now);
        return expired;
    }

    private LedgerEntry Post(LedgerEntryKind kind, decimal days, DateOnly effectiveDate, YearMonth? period, int? requestId, string description, DateTimeOffset postedAt)
    {
        var entry = new LedgerEntry(kind, days, effectiveDate, period, requestId, description, postedAt);
        _entries.Add(entry);
        Balance += days;
        return entry;
    }

    private void RaiseIfLow(decimal before, AccrualRules rules, DateTimeOffset now)
    {
        if (rules.LowBalanceThreshold is not { } threshold || rules.IsLow(before) || !rules.IsLow(Balance))
        {
            return;
        }

        var (employeeId, leaveTypeId, balance) = (EmployeeId, LeaveTypeId, Balance);
        Raise(() => new LeaveBalanceLow(employeeId, leaveTypeId, balance, threshold, now));
    }

    private BusinessRuleException InsufficientBalance(decimal days) => new(
        "insufficient_balance",
        $"{LeaveDays.Format(days)} days are needed but only {LeaveDays.Format(Available)} are available.");
}
