using LeaveLedger.Application.Abstractions;
using LeaveLedger.Application.Common;
using LeaveLedger.Domain.Holidays;
using Microsoft.EntityFrameworkCore;

namespace LeaveLedger.Application.Holidays;

public sealed class HolidayService(IAppDbContext db)
{
    public const string EntityName = "Holiday";

    public async Task<PagedResult<HolidayDto>> ListAsync(HolidayQuery query, CancellationToken cancellationToken)
    {
        HolidayValidator.Validate(query).ThrowIfInvalid();

        var holidays = db.Holidays.AsNoTracking();
        if (query.Year is { } year)
        {
            var first = new DateOnly(year, 1, 1);
            var last = new DateOnly(year, 12, 31);
            holidays = holidays.Where(h => h.Date >= first && h.Date <= last);
        }

        if (query.From is { } from)
        {
            holidays = holidays.Where(h => h.Date >= from);
        }

        if (query.To is { } to)
        {
            holidays = holidays.Where(h => h.Date <= to);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = SearchPattern.Contains(query.Search);
            holidays = holidays.Where(h => EF.Functions.Like(h.Name, pattern, SearchPattern.EscapeCharacter));
        }

        return await holidays
            .OrderBy(h => h.Date)
            .ToPagedResultAsync(query, HolidayDto.From, cancellationToken);
    }

    public async Task<HolidayDto> GetAsync(int id, CancellationToken cancellationToken) =>
        HolidayDto.From(await db.Holidays.AsNoTracking().FindRequiredAsync(id, EntityName, cancellationToken));

    /// <summary>Requests already submitted keep the working days counted when they were submitted.</summary>
    public async Task<HolidayDto> CreateAsync(HolidayRequest request, CancellationToken cancellationToken)
    {
        HolidayValidator.Validate(request).ThrowIfInvalid();

        var holiday = new PublicHoliday(request.Date!.Value, request.Name!);
        await EnsureDateIsFreeAsync(holiday.Date, null, cancellationToken);
        db.Holidays.Add(holiday);
        await db.SaveChangesAsync(cancellationToken);
        return HolidayDto.From(holiday);
    }

    public async Task<HolidayDto> UpdateAsync(int id, HolidayRequest request, CancellationToken cancellationToken)
    {
        HolidayValidator.Validate(request).ThrowIfInvalid();

        var holiday = await db.Holidays.FindRequiredAsync(id, EntityName, cancellationToken);
        holiday.Change(request.Date!.Value, request.Name!);
        await EnsureDateIsFreeAsync(holiday.Date, holiday.Id, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return HolidayDto.From(holiday);
    }

    public async Task DeleteAsync(int id, CancellationToken cancellationToken)
    {
        var holiday = await db.Holidays.FindRequiredAsync(id, EntityName, cancellationToken);
        db.Holidays.Remove(holiday);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<WorkingDaysDto> WorkingDaysAsync(WorkingDaysQuery query, CancellationToken cancellationToken)
    {
        HolidayValidator.Validate(query).ThrowIfInvalid();

        var (from, to) = (query.From!.Value, query.To!.Value);
        var calendar = await CalendarForAsync(db, from, to, cancellationToken);
        return WorkingDaysDto.Create(from, to, calendar.Breakdown(from, to));
    }

    /// <summary>Builds a working-day calendar holding the holidays between two dates.</summary>
    public static async Task<WorkingDayCalendar> CalendarForAsync(IAppDbContext db, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var holidays = await db.Holidays.AsNoTracking()
            .Where(h => h.Date >= from && h.Date <= to)
            .Select(h => new { h.Date, h.Name })
            .ToListAsync(cancellationToken);
        return new WorkingDayCalendar(holidays.Select(h => (h.Date, h.Name)));
    }

    private async Task EnsureDateIsFreeAsync(DateOnly date, int? exceptId, CancellationToken cancellationToken)
    {
        if (await db.Holidays.AnyAsync(h => h.Date == date && (exceptId == null || h.Id != exceptId), cancellationToken))
        {
            throw new ConflictException($"There is already a holiday on {date:yyyy-MM-dd}.");
        }
    }
}
