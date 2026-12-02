using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace LeaveLedger.Domain.Common;

/// <summary>A calendar month, used for accrual periods.</summary>
public readonly record struct YearMonth : IComparable<YearMonth>
{
    public const int MinYear = 2000;
    public const int MaxYear = 2100;

    public YearMonth(int year, int month)
    {
        if (year is < MinYear or > MaxYear)
        {
            throw new ArgumentOutOfRangeException(nameof(year), year, $"Year must be between {MinYear} and {MaxYear}.");
        }

        if (month is < 1 or > 12)
        {
            throw new ArgumentOutOfRangeException(nameof(month), month, "Month must be between 1 and 12.");
        }

        Year = year;
        Month = month;
    }

    public int Year { get; }

    public int Month { get; }

    /// <summary>A sortable number such as 202603, used as a database key.</summary>
    public int Key => (Year * 100) + Month;

    public DateOnly FirstDay => new(Year, Month, 1);

    public DateOnly LastDay => new(Year, Month, DaysInMonth);

    public int DaysInMonth => DateTime.DaysInMonth(Year, Month);

    public static YearMonth Of(DateOnly date) => new(date.Year, date.Month);

    public static YearMonth FromKey(int key) => new(key / 100, key % 100);

    public static bool TryParse(string? text, [NotNullWhen(true)] out YearMonth? value)
    {
        value = null;
        if (DateOnly.TryParseExact(text?.Trim(), "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            && date.Year is >= MinYear and <= MaxYear)
        {
            value = Of(date);
            return true;
        }

        return false;
    }

    public YearMonth Next() => Month == 12 ? new YearMonth(Year + 1, 1) : new YearMonth(Year, Month + 1);

    public YearMonth Previous() => Month == 1 ? new YearMonth(Year - 1, 12) : new YearMonth(Year, Month - 1);

    public YearMonth AddMonths(int months)
    {
        var index = (Year * 12) + (Month - 1) + months;
        return new YearMonth(index / 12, (index % 12) + 1);
    }

    public bool Contains(DateOnly date) => date.Year == Year && date.Month == Month;

    public int CompareTo(YearMonth other) => Key.CompareTo(other.Key);

    public static bool operator <(YearMonth left, YearMonth right) => left.Key < right.Key;

    public static bool operator >(YearMonth left, YearMonth right) => left.Key > right.Key;

    public static bool operator <=(YearMonth left, YearMonth right) => left.Key <= right.Key;

    public static bool operator >=(YearMonth left, YearMonth right) => left.Key >= right.Key;

    public override string ToString() => FormattableString.Invariant($"{Year:0000}-{Month:00}");
}
