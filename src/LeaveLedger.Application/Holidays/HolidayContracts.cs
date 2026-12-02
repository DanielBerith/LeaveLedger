using LeaveLedger.Application.Common;
using LeaveLedger.Domain.Holidays;

namespace LeaveLedger.Application.Holidays;

public sealed record HolidayDto(int Id, DateOnly Date, string Name, DayOfWeek DayOfWeek, bool FallsOnWeekend)
{
    public static HolidayDto From(PublicHoliday holiday) =>
        new(holiday.Id, holiday.Date, holiday.Name, holiday.Date.DayOfWeek, holiday.FallsOnWeekend);
}

public sealed record HolidayRequest(DateOnly? Date, string? Name);

public sealed record HolidayQuery(
    int? Year = null,
    DateOnly? From = null,
    DateOnly? To = null,
    string? Search = null,
    int? Page = null,
    int? PageSize = null) : IPagedQuery;

public sealed record WorkingDaysQuery(DateOnly? From = null, DateOnly? To = null);

public sealed record HolidayInRangeDto(DateOnly Date, string Name);

public sealed record WorkingDaysDto(
    DateOnly From,
    DateOnly To,
    int CalendarDays,
    int WorkingDays,
    int WeekendDays,
    IReadOnlyList<HolidayInRangeDto> Holidays)
{
    public static WorkingDaysDto Create(DateOnly from, DateOnly to, DayBreakdown breakdown) => new(
        from,
        to,
        breakdown.CalendarDays,
        breakdown.WorkingDays,
        breakdown.WeekendDays,
        breakdown.Holidays.Select(h => new HolidayInRangeDto(h.Date, h.Name)).ToList());
}
