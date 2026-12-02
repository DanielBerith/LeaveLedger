using LeaveLedger.Domain.Common;

namespace LeaveLedger.Domain.LeaveTypes;

/// <summary>The values a leave type is created or changed with.</summary>
public sealed record AccrualSettings(
    decimal MonthlyAccrualRate,
    decimal? CarryOverLimit,
    int? CarryOverExpiryMonths,
    decimal? LowBalanceThreshold);

/// <summary>What happens to a balance at the end of a leave year.</summary>
public sealed record CarryOverOutcome(decimal Carried, decimal Forfeited, DateOnly? ExpiresOn);

/// <summary>
/// How a leave type accrues and carries over. A null carry-over limit means the whole balance carries
/// over; a null expiry means carried-over days never expire.
/// </summary>
public sealed class AccrualRules
{
    public const decimal MaxMonthlyRate = 10m;
    public const decimal MaxDays = 366m;
    public const int MaxExpiryMonths = 12;

    private AccrualRules()
    {
    }

    public decimal MonthlyAccrualRate { get; private set; }

    public decimal? CarryOverLimit { get; private set; }

    public int? CarryOverExpiryMonths { get; private set; }

    public decimal? LowBalanceThreshold { get; private set; }

    public static AccrualRules Create(AccrualSettings settings)
    {
        if (settings.MonthlyAccrualRate <= 0m || settings.MonthlyAccrualRate > MaxMonthlyRate)
        {
            throw Invalid($"The monthly accrual rate must be greater than zero and at most {LeaveDays.Format(MaxMonthlyRate)} days.");
        }

        RequireDays(settings.MonthlyAccrualRate, "The monthly accrual rate");

        if (settings.CarryOverLimit is { } limit)
        {
            if (limit is < 0m or > MaxDays)
            {
                throw Invalid($"The carry-over limit must be between 0 and {LeaveDays.Format(MaxDays)} days.");
            }

            RequireDays(limit, "The carry-over limit");
        }

        if (settings.CarryOverExpiryMonths is { } months)
        {
            if (months is < 1 or > MaxExpiryMonths)
            {
                throw Invalid($"Carried-over days must expire after 1 to {MaxExpiryMonths} months.");
            }

            if (settings.CarryOverLimit == 0m)
            {
                throw Invalid("An expiry period needs a carry-over limit above zero, because nothing carries over.");
            }
        }

        if (settings.LowBalanceThreshold is { } threshold)
        {
            if (threshold is < 0m or > MaxDays)
            {
                throw Invalid($"The low balance threshold must be between 0 and {LeaveDays.Format(MaxDays)} days.");
            }

            RequireDays(threshold, "The low balance threshold");
        }

        return new AccrualRules
        {
            MonthlyAccrualRate = settings.MonthlyAccrualRate,
            CarryOverLimit = settings.CarryOverLimit,
            CarryOverExpiryMonths = settings.CarryOverExpiryMonths,
            LowBalanceThreshold = settings.LowBalanceThreshold,
        };
    }

    public AccrualSettings ToSettings() => new(MonthlyAccrualRate, CarryOverLimit, CarryOverExpiryMonths, LowBalanceThreshold);

    /// <summary>
    /// Days accrued for one month. An employee who starts during the month gets a share in proportion
    /// to the calendar days employed; one who starts after it gets nothing.
    /// </summary>
    public decimal AccrualFor(YearMonth month, DateOnly employeeStartDate)
    {
        if (employeeStartDate > month.LastDay)
        {
            return 0m;
        }

        if (employeeStartDate <= month.FirstDay)
        {
            return MonthlyAccrualRate;
        }

        var daysEmployed = month.LastDay.DayNumber - employeeStartDate.DayNumber + 1;
        return LeaveDays.Round(MonthlyAccrualRate * daysEmployed / month.DaysInMonth);
    }

    /// <summary>Applies the carry-over limit to the balance left at the end of <paramref name="year"/>.</summary>
    public CarryOverOutcome CarryOver(int year, decimal balance)
    {
        if (balance <= 0m)
        {
            return new CarryOverOutcome(0m, 0m, null);
        }

        var carried = CarryOverLimit is { } limit ? Math.Min(balance, limit) : balance;
        var expiresOn = carried > 0m && CarryOverExpiryMonths is { } months
            ? new YearMonth(year + 1, months).LastDay
            : (DateOnly?)null;
        return new CarryOverOutcome(carried, balance - carried, expiresOn);
    }

    /// <summary>
    /// Days of a carry-over that expire unused. Leave taken before the expiry date uses carried-over
    /// days first. No more than the current balance expires, so the balance never turns negative.
    /// </summary>
    public static decimal ExpiringDays(decimal carried, decimal usedBeforeExpiry, decimal balance)
    {
        var unused = carried - Math.Max(0m, usedBeforeExpiry);
        return Math.Max(0m, Math.Min(unused, balance));
    }

    public bool IsLow(decimal balance) => LowBalanceThreshold is { } threshold && balance < threshold;

    private static void RequireDays(decimal value, string name)
    {
        if (!LeaveDays.HasValidScale(value))
        {
            throw Invalid($"{name} can have at most {LeaveDays.Decimals} decimals.");
        }
    }

    private static BusinessRuleException Invalid(string message) => new("invalid_leave_type", message);
}
