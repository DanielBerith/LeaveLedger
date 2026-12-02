namespace LeaveLedger.Domain.Holidays;

/// <summary>Counts working days: Monday to Friday, excluding the holidays the calendar was built with.</summary>
public sealed class WorkingDayCalendar
{
    /// <summary>Longest range the calendar will count, to keep requests and previews bounded.</summary>
    public const int MaxRangeDays = 366;

    private readonly Dictionary<DateOnly, string> _holidays;

    public WorkingDayCalendar(IEnumerable<(DateOnly Date, string Name)> holidays)
    {
        _holidays = [];
        foreach (var (date, name) in holidays)
        {
            _holidays.TryAdd(date, name);
        }
    }

    public static WorkingDayCalendar WithoutHolidays { get; } = new([]);

    public static bool IsWeekend(DateOnly date) => date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;

    public bool IsHoliday(DateOnly date) => _holidays.ContainsKey(date);

    public bool IsWorkingDay(DateOnly date) => !IsWeekend(date) && !IsHoliday(date);

    public int CountWorkingDays(DateOnly start, DateOnly end) => Breakdown(start, end).WorkingDays;

    public DayBreakdown Breakdown(DateOnly start, DateOnly end)
    {
        EnsureRange(start, end);
        var working = 0;
        var weekend = 0;
        var holidays = new List<HolidayInRange>();
        for (var date = start; date <= end; date = date.AddDays(1))
        {
            if (IsWeekend(date))
            {
                weekend++;
            }
            else if (_holidays.TryGetValue(date, out var name))
            {
                holidays.Add(new HolidayInRange(date, name));
            }
            else
            {
                working++;
            }
        }

        return new DayBreakdown(end.DayNumber - start.DayNumber + 1, working, weekend, holidays);
    }

    /// <summary>The first working day on or after <paramref name="date"/>.</summary>
    public DateOnly NextWorkingDay(DateOnly date)
    {
        var candidate = date;
        for (var i = 0; i < MaxRangeDays && !IsWorkingDay(candidate); i++)
        {
            candidate = candidate.AddDays(1);
        }

        return candidate;
    }

    private static void EnsureRange(DateOnly start, DateOnly end)
    {
        if (end < start)
        {
            throw new ArgumentException("The end date is before the start date.", nameof(end));
        }

        if (end.DayNumber - start.DayNumber + 1 > MaxRangeDays)
        {
            throw new ArgumentException($"A range can cover at most {MaxRangeDays} days.", nameof(end));
        }
    }
}

/// <summary>A holiday on a weekday inside a counted range.</summary>
public sealed record HolidayInRange(DateOnly Date, string Name);

public sealed record DayBreakdown(int CalendarDays, int WorkingDays, int WeekendDays, IReadOnlyList<HolidayInRange> Holidays);
