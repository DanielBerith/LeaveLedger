using LeaveLedger.Domain.Common;

namespace LeaveLedger.Domain.Holidays;

/// <summary>A day in the holiday calendar. Holidays are not counted as working days.</summary>
public sealed class PublicHoliday : AggregateRoot
{
    public const int NameMaxLength = 100;

    private PublicHoliday()
    {
    }

    public PublicHoliday(DateOnly date, string name)
    {
        Date = date;
        Name = Guard.Text(name, "Name", NameMaxLength);
    }

    public DateOnly Date { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public bool FallsOnWeekend => WorkingDayCalendar.IsWeekend(Date);

    public void Change(DateOnly date, string name)
    {
        Date = date;
        Name = Guard.Text(name, "Name", NameMaxLength);
    }
}
