using LeaveLedger.Domain.Common;

namespace LeaveLedger.Domain.Accruals;

public enum AccrualTrigger
{
    Manual,
    Scheduled,
}

/// <summary>A record of one month-end run and what it did.</summary>
public sealed class AccrualRun : AggregateRoot
{
    public const int RunByMaxLength = 100;

    private AccrualRun()
    {
    }

    public AccrualRun(MonthEndResult result, AccrualTrigger trigger, string runBy, DateTimeOffset now)
    {
        Period = result.Month.Key;
        Trigger = trigger;
        RunBy = Guard.Text(runBy, "Run by", RunByMaxLength);
        RanAt = now;
        AccountsAccrued = result.Accrued;
        DaysAccrued = result.DaysAccrued;
        AlreadyAccrued = result.Count(AccrualDecision.AlreadyAccrued);
        NotStarted = result.Count(AccrualDecision.NotStarted);
        EmployeesInactive = result.Count(AccrualDecision.EmployeeInactive);
        PreviousYearOpen = result.Count(AccrualDecision.PreviousYearOpen);
        AccountsClosed = result.AccountsClosed;
        DaysForfeited = result.DaysForfeited;
        CarryOversExpired = result.CarryOversExpired;
        DaysExpired = result.DaysExpired;
    }

    /// <summary>The processed month as yyyyMM.</summary>
    public int Period { get; private set; }

    public YearMonth Month => YearMonth.FromKey(Period);

    public AccrualTrigger Trigger { get; private set; }

    public string RunBy { get; private set; } = string.Empty;

    public DateTimeOffset RanAt { get; private set; }

    public int AccountsAccrued { get; private set; }

    public decimal DaysAccrued { get; private set; }

    public int AlreadyAccrued { get; private set; }

    public int NotStarted { get; private set; }

    public int EmployeesInactive { get; private set; }

    public int PreviousYearOpen { get; private set; }

    public int AccountsClosed { get; private set; }

    public decimal DaysForfeited { get; private set; }

    public int CarryOversExpired { get; private set; }

    public decimal DaysExpired { get; private set; }
}
