using LeaveLedger.Domain.Common;
using LeaveLedger.Domain.Holidays;

namespace LeaveLedger.UnitTests.Domain;

public class YearMonthTests
{
    [Theory]
    [InlineData(1999, 1)]
    [InlineData(2101, 1)]
    [InlineData(2026, 0)]
    [InlineData(2026, 13)]
    public void Out_of_range_values_are_rejected(int year, int month)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new YearMonth(year, month));
    }

    [Fact]
    public void Gives_the_first_and_last_day_and_a_sortable_key()
    {
        var month = new YearMonth(2026, 3);

        Assert.Equal(new DateOnly(2026, 3, 1), month.FirstDay);
        Assert.Equal(new DateOnly(2026, 3, 31), month.LastDay);
        Assert.Equal(202603, month.Key);
        Assert.Equal("2026-03", month.ToString());
    }

    [Theory]
    [InlineData(2028, 29)]
    [InlineData(2026, 28)]
    public void February_length_follows_leap_years(int year, int days)
    {
        Assert.Equal(days, new YearMonth(year, 2).DaysInMonth);
        Assert.Equal(new DateOnly(year, 2, days), new YearMonth(year, 2).LastDay);
    }

    [Fact]
    public void Next_and_previous_cross_year_boundaries()
    {
        Assert.Equal(new YearMonth(2027, 1), new YearMonth(2026, 12).Next());
        Assert.Equal(new YearMonth(2025, 12), new YearMonth(2026, 1).Previous());
    }

    [Theory]
    [InlineData(2026, 3, 10, 2027, 1)]
    [InlineData(2026, 3, -3, 2025, 12)]
    [InlineData(2026, 3, -27, 2023, 12)]
    [InlineData(2026, 3, 0, 2026, 3)]
    public void Months_can_be_added_and_subtracted(int year, int month, int add, int expectedYear, int expectedMonth)
    {
        Assert.Equal(new YearMonth(expectedYear, expectedMonth), new YearMonth(year, month).AddMonths(add));
    }

    [Fact]
    public void Key_round_trips()
    {
        var month = YearMonth.Of(new DateOnly(2026, 11, 30));

        Assert.Equal(month, YearMonth.FromKey(month.Key));
        Assert.True(month.Contains(new DateOnly(2026, 11, 1)));
        Assert.False(month.Contains(new DateOnly(2026, 12, 1)));
    }

    [Theory]
    [InlineData("2026-03", 2026, 3)]
    [InlineData(" 2030-12 ", 2030, 12)]
    public void Parses_year_and_month(string text, int year, int month)
    {
        Assert.True(YearMonth.TryParse(text, out var parsed));
        Assert.Equal(new YearMonth(year, month), parsed);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("2026-13")]
    [InlineData("2026/03")]
    [InlineData("1999-12")]
    [InlineData("March")]
    public void Rejects_text_that_is_not_a_supported_month(string? text)
    {
        Assert.False(YearMonth.TryParse(text, out var parsed));
        Assert.Null(parsed);
    }

    [Fact]
    public void Months_compare_in_calendar_order()
    {
        var earlier = new YearMonth(2025, 12);
        var later = new YearMonth(2026, 1);

        Assert.True(earlier < later);
        Assert.True(later > earlier);
        Assert.True(earlier <= new YearMonth(2025, 12));
        Assert.True(later >= earlier);
        Assert.Equal(-1, earlier.CompareTo(later));
    }
}

public class WorkingDayCalendarTests
{
    private static readonly DateOnly Monday = new(2026, 4, 6);

    private static WorkingDayCalendar WithHolidays(params (DateOnly, string)[] holidays) => new(holidays);

    [Fact]
    public void A_full_week_has_five_working_days()
    {
        var breakdown = WorkingDayCalendar.WithoutHolidays.Breakdown(Monday, Monday.AddDays(6));

        Assert.Equal((7, 5, 2), (breakdown.CalendarDays, breakdown.WorkingDays, breakdown.WeekendDays));
        Assert.Empty(breakdown.Holidays);
    }

    [Fact]
    public void A_weekend_has_no_working_days()
    {
        Assert.Equal(0, WorkingDayCalendar.WithoutHolidays.CountWorkingDays(Monday.AddDays(5), Monday.AddDays(6)));
    }

    [Fact]
    public void A_single_weekday_is_one_working_day()
    {
        Assert.Equal(1, WorkingDayCalendar.WithoutHolidays.CountWorkingDays(Monday, Monday));
    }

    [Fact]
    public void Holidays_on_weekdays_are_excluded_and_listed()
    {
        var calendar = WithHolidays((Monday.AddDays(2), "Company Day"));

        var breakdown = calendar.Breakdown(Monday, Monday.AddDays(4));

        Assert.Equal(4, breakdown.WorkingDays);
        Assert.Equal(new HolidayInRange(Monday.AddDays(2), "Company Day"), Assert.Single(breakdown.Holidays));
    }

    [Fact]
    public void Holidays_on_weekends_are_not_counted_twice()
    {
        var calendar = WithHolidays((Monday.AddDays(5), "Saturday Holiday"));

        var breakdown = calendar.Breakdown(Monday, Monday.AddDays(6));

        Assert.Equal((5, 2), (breakdown.WorkingDays, breakdown.WeekendDays));
        Assert.Empty(breakdown.Holidays);
    }

    [Fact]
    public void Holidays_outside_the_range_do_not_matter()
    {
        var calendar = WithHolidays((Monday.AddDays(-7), "Earlier"), (Monday.AddDays(14), "Later"));

        Assert.Equal(5, calendar.CountWorkingDays(Monday, Monday.AddDays(4)));
    }

    [Fact]
    public void A_repeated_holiday_date_keeps_the_first_name()
    {
        var calendar = WithHolidays((Monday, "First"), (Monday, "Second"));

        Assert.Equal("First", Assert.Single(calendar.Breakdown(Monday, Monday).Holidays).Name);
    }

    [Fact]
    public void Working_day_checks_cover_weekends_and_holidays()
    {
        var calendar = WithHolidays((Monday, "Holiday"));

        Assert.False(calendar.IsWorkingDay(Monday));
        Assert.True(calendar.IsHoliday(Monday));
        Assert.True(calendar.IsWorkingDay(Monday.AddDays(1)));
        Assert.False(calendar.IsWorkingDay(Monday.AddDays(-1)));
        Assert.True(WorkingDayCalendar.IsWeekend(Monday.AddDays(-2)));
    }

    [Fact]
    public void Next_working_day_skips_weekends_and_holidays()
    {
        var calendar = WithHolidays((Monday, "Holiday"));

        Assert.Equal(Monday.AddDays(1), calendar.NextWorkingDay(Monday.AddDays(-2)));
        Assert.Equal(Monday.AddDays(1), calendar.NextWorkingDay(Monday.AddDays(1)));
    }

    [Fact]
    public void End_before_start_is_not_a_range()
    {
        Assert.Throws<ArgumentException>(() => WorkingDayCalendar.WithoutHolidays.Breakdown(Monday, Monday.AddDays(-1)));
    }

    [Fact]
    public void Ranges_are_limited_to_366_days()
    {
        var start = new DateOnly(2026, 1, 1);

        Assert.Equal(366, WorkingDayCalendar.WithoutHolidays.Breakdown(start, start.AddDays(365)).CalendarDays);
        Assert.Throws<ArgumentException>(() => WorkingDayCalendar.WithoutHolidays.Breakdown(start, start.AddDays(366)));
    }

    [Fact]
    public void A_year_has_the_expected_number_of_weekdays()
    {
        Assert.Equal(261, WorkingDayCalendar.WithoutHolidays.CountWorkingDays(new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31)));
    }
}
