using LeaveLedger.Application.Common;
using LeaveLedger.Domain.Holidays;

namespace LeaveLedger.Application.Holidays;

public static class HolidayValidator
{
    public const int SearchMaxLength = 100;

    public static ValidationResult Validate(HolidayRequest request) => new ValidationBuilder()
        .Required(request.Date, "date")
        .Date(request.Date, "date")
        .Required(request.Name, "name", PublicHoliday.NameMaxLength)
        .Build();

    public static ValidationResult Validate(HolidayQuery query) => new ValidationBuilder()
        .Range(query.Year, "year", DateRules.Earliest.Year, DateRules.Latest.Year)
        .Date(query.From, "from")
        .Date(query.To, "to")
        .DateRange(query.From, query.To, "to", "from")
        .Optional(query.Search, "search", SearchMaxLength)
        .Paging(query)
        .Build();

    public static ValidationResult Validate(WorkingDaysQuery query) => new ValidationBuilder()
        .Required(query.From, "from")
        .Required(query.To, "to")
        .Date(query.From, "from")
        .Date(query.To, "to")
        .DateRange(query.From, query.To, "to", "from")
        .Span(query.From, query.To, "to")
        .Build();

    /// <summary>Limits a date range to what the working-day calendar will count.</summary>
    public static ValidationBuilder Span(this ValidationBuilder builder, DateOnly? from, DateOnly? to, string field) =>
        from is { } start && to is { } end && end.DayNumber - start.DayNumber + 1 > WorkingDayCalendar.MaxRangeDays
            ? builder.AddError(field, $"The range can cover at most {WorkingDayCalendar.MaxRangeDays} days.")
            : builder;
}
