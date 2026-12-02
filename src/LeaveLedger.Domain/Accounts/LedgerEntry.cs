using LeaveLedger.Domain.Common;

namespace LeaveLedger.Domain.Accounts;

public enum LedgerEntryKind
{
    Accrual,
    Taken,
    Restored,
    Forfeited,
    Expired,
}

/// <summary>One movement on a leave account. Days are positive for credits and negative for debits.</summary>
public sealed class LedgerEntry : Entity
{
    public const int DescriptionMaxLength = 200;

    private LedgerEntry()
    {
    }

    internal LedgerEntry(
        LedgerEntryKind kind,
        decimal days,
        DateOnly effectiveDate,
        YearMonth? period,
        int? leaveRequestId,
        string description,
        DateTimeOffset postedAt)
    {
        Kind = kind;
        Days = days;
        EffectiveDate = effectiveDate;
        Period = period?.Key;
        LeaveRequestId = leaveRequestId;
        Description = Guard.Text(description, "Description", DescriptionMaxLength);
        PostedAt = postedAt;
    }

    public int LeaveAccountId { get; private set; }

    public LedgerEntryKind Kind { get; private set; }

    public decimal Days { get; private set; }

    /// <summary>The day the movement applies to: the end of an accrual month, or the first day of the leave.</summary>
    public DateOnly EffectiveDate { get; private set; }

    /// <summary>The month (as yyyyMM) for accruals, forfeits and expiries. A month is never booked twice for the same kind.</summary>
    public int? Period { get; private set; }

    public int? LeaveRequestId { get; private set; }

    public string Description { get; private set; } = string.Empty;

    public DateTimeOffset PostedAt { get; private set; }

    public bool IsLeaveMovement => Kind is LedgerEntryKind.Taken or LedgerEntryKind.Restored;
}
