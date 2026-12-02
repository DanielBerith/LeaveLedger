using System.Net;
using LeaveLedger.Application.Common;
using LeaveLedger.Application.Holidays;
using LeaveLedger.IntegrationTests.Infrastructure;

namespace LeaveLedger.IntegrationTests;

public class HolidayApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api();

    [Fact]
    public async Task Created_holiday_reports_its_weekday()
    {
        var holiday = await _api.CreateHolidayAsync(new DateOnly(2030, 12, 25), "Christmas Day");

        Assert.Equal((DayOfWeek.Wednesday, false), (holiday.DayOfWeek, holiday.FallsOnWeekend));
        Assert.Equal(holiday, await _api.Client.GetOkAsync<HolidayDto>($"/api/holidays/{holiday.Id}"));
    }

    [Fact]
    public async Task Weekend_holidays_are_flagged()
    {
        var holiday = await _api.CreateHolidayAsync(new DateOnly(2030, 12, 28), "Saturday Holiday");

        Assert.True(holiday.FallsOnWeekend);
    }

    [Fact]
    public async Task Only_one_holiday_per_date()
    {
        await _api.CreateHolidayAsync(new DateOnly(2031, 1, 1), "New Year's Day");

        var response = await _api.Client.PostJsonAsync("/api/holidays", new HolidayRequest(new DateOnly(2031, 1, 1), "Duplicate"));

        var problem = await response.ProblemAsync(HttpStatusCode.Conflict);
        Assert.Equal("There is already a holiday on 2031-01-01.", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Moving_a_holiday_onto_another_is_refused()
    {
        await _api.CreateHolidayAsync(new DateOnly(2031, 5, 1));
        var other = await _api.CreateHolidayAsync(new DateOnly(2031, 5, 2));

        var response = await _api.Client.PutJsonAsync($"/api/holidays/{other.Id}", new HolidayRequest(new DateOnly(2031, 5, 1), "Moved"));

        await response.ProblemAsync(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Holiday_can_be_moved_and_renamed()
    {
        var holiday = await _api.CreateHolidayAsync(new DateOnly(2031, 6, 2));

        var moved = await (await _api.Client.PutJsonAsync($"/api/holidays/{holiday.Id}", new HolidayRequest(new DateOnly(2031, 6, 3), "Moved Day")))
            .ReadAsync<HolidayDto>();

        Assert.Equal((new DateOnly(2031, 6, 3), "Moved Day"), (moved.Date, moved.Name));
    }

    [Fact]
    public async Task Deleted_holiday_is_gone()
    {
        var holiday = await _api.CreateHolidayAsync(new DateOnly(2031, 7, 1));

        var deleted = await _api.Client.DeleteAsync($"/api/holidays/{holiday.Id}");

        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        await (await _api.Client.GetAsync($"/api/holidays/{holiday.Id}")).ProblemAsync(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task List_by_year_is_in_date_order()
    {
        var later = await _api.CreateHolidayAsync(new DateOnly(2032, 9, 1), "Later");
        var earlier = await _api.CreateHolidayAsync(new DateOnly(2032, 2, 1), "Earlier");
        await _api.CreateHolidayAsync(new DateOnly(2033, 1, 3), "Next year");

        var result = await _api.Client.GetOkAsync<PagedResult<HolidayDto>>("/api/holidays?year=2032");

        Assert.Equal([earlier.Id, later.Id], result.Items.Select(h => h.Id));
    }

    [Fact]
    public async Task List_filters_by_range_and_name()
    {
        var match = await _api.CreateHolidayAsync(new DateOnly(2034, 3, 1), "Harvest Day");
        await _api.CreateHolidayAsync(new DateOnly(2034, 3, 2), "Other Day");
        await _api.CreateHolidayAsync(new DateOnly(2034, 6, 1), "Harvest Day Two");

        var result = await _api.Client.GetOkAsync<PagedResult<HolidayDto>>("/api/holidays?from=2034-01-01&to=2034-03-31&search=harvest");

        Assert.Equal(match.Id, Assert.Single(result.Items).Id);
    }

    [Fact]
    public async Task Working_days_exclude_weekends_and_holidays()
    {
        await _api.CreateHolidayAsync(new DateOnly(2035, 4, 4), "Mid-week Holiday");

        var result = await _api.Client.GetOkAsync<WorkingDaysDto>("/api/holidays/working-days?from=2035-04-02&to=2035-04-15");

        Assert.Equal((14, 9, 4), (result.CalendarDays, result.WorkingDays, result.WeekendDays));
        Assert.Equal(new HolidayInRangeDto(new DateOnly(2035, 4, 4), "Mid-week Holiday"), Assert.Single(result.Holidays));
    }

    [Fact]
    public async Task Working_days_need_a_bounded_range()
    {
        var tooLong = await (await _api.Client.GetAsync("/api/holidays/working-days?from=2026-01-01&to=2027-01-02")).ProblemAsync(HttpStatusCode.BadRequest);
        var missing = await (await _api.Client.GetAsync("/api/holidays/working-days?from=2026-01-01")).ProblemAsync(HttpStatusCode.BadRequest);

        Assert.NotEmpty(tooLong.FieldErrors("to"));
        Assert.Equal(["Required."], missing.FieldErrors("to"));
    }

    [Fact]
    public async Task Holiday_needs_a_date_and_name()
    {
        var problem = await (await _api.Client.PostJsonAsync("/api/holidays", new HolidayRequest(null, " "))).ProblemAsync(HttpStatusCode.BadRequest);

        Assert.NotEmpty(problem.FieldErrors("date"));
        Assert.NotEmpty(problem.FieldErrors("name"));
    }
}
