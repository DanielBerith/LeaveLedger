using LeaveLedger.Application.Accruals;
using LeaveLedger.Application.Common;
using LeaveLedger.Application.Employees;
using LeaveLedger.Application.Holidays;
using LeaveLedger.Application.LeaveTypes;
using LeaveLedger.Application.Requests;
using LeaveLedger.Domain.Common;
using LeaveLedger.Domain.Holidays;
using LeaveLedger.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LeaveLedger.Infrastructure.Seeding;

/// <summary>
/// Loads sample data through the application services, so it passes the same rules as real requests.
/// Dates are relative to today. The accrual history starts in the January before the latest March
/// that has ended, so it always includes a year end with forfeited days and an expiry of carried-over days.
/// </summary>
public sealed class DataSeeder(
    AppDbContext db,
    TimeProvider timeProvider,
    EmployeeService employees,
    LeaveTypeService leaveTypes,
    HolidayService holidays,
    AccrualService accruals,
    LeaveRequestService requests)
{
    public const string CompanyDayName = "Company Day";

    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        if (await db.Employees.AnyAsync(cancellationToken))
        {
            return;
        }

        var today = timeProvider.Today();
        var previousMonth = YearMonth.Of(today).Previous();
        var lastMarch = previousMonth.Month >= 3 ? new YearMonth(previousMonth.Year, 3) : new YearMonth(previousMonth.Year - 1, 3);
        var firstMonth = new YearMonth(lastMarch.Year - 1, 1);
        var nextMonth = YearMonth.Of(today).Next();

        var companyDay = FirstWednesdayOnOrAfter(nextMonth.FirstDay.AddDays(7));
        await SeedHolidaysAsync(firstMonth.Year, nextMonth.Year + 1, companyDay, cancellationToken);

        var annual = await leaveTypes.CreateAsync(new CreateLeaveTypeRequest("ANNUAL", "Annual leave", 1.75m, 5m, 3, 3m), cancellationToken);
        var sick = await leaveTypes.CreateAsync(new CreateLeaveTypeRequest("SICK", "Sick leave", 1m, null, null, null), cancellationToken);
        await leaveTypes.CreateAsync(new CreateLeaveTypeRequest("STUDY", "Study leave", 0.5m, 0m, null, null), cancellationToken);
        var legacy = await leaveTypes.CreateAsync(new CreateLeaveTypeRequest("LEGACY", "Legacy leave", 1m, null, null, null), cancellationToken);

        var e001 = await AddEmployeeAsync(1, "Department A", new DateOnly(firstMonth.Year - 2, 1, 10), cancellationToken);
        var e002 = await AddEmployeeAsync(2, "Department A", YearMonth.Of(today).AddMonths(-3).FirstDay.AddDays(14), cancellationToken);
        await AddEmployeeAsync(3, "Department B", YearMonth.Of(today).FirstDay, cancellationToken);
        var e004 = await AddEmployeeAsync(4, "Department B", new DateOnly(firstMonth.Year - 1, 6, 1), cancellationToken);
        await AddEmployeeAsync(5, "Department B", nextMonth.FirstDay, cancellationToken);

        for (var month = firstMonth; month <= previousMonth; month = month.Next())
        {
            if (month == previousMonth)
            {
                // The last run shows an inactive employee and leaves an account on an inactive leave type.
                await employees.DeactivateAsync(e004.Id, cancellationToken);
                await leaveTypes.DeactivateAsync(legacy.Id, cancellationToken);
            }

            await accruals.RunAsync(new RunAccrualRequest(month.Year, month.Month), cancellationToken);

            if (month == new YearMonth(lastMarch.Year - 1, 12))
            {
                // Uses part of the carried-over days before they expire at the end of March.
                var start = WorkingDayCalendar.WithoutHolidays.NextWorkingDay(new DateOnly(lastMarch.Year, 2, 2));
                var end = WorkingDayCalendar.WithoutHolidays.NextWorkingDay(start.AddDays(1));
                await ApprovedAsync(e001.Id, annual.Id, start, end, "Winter break", cancellationToken);
            }
        }

        var lastMonthDay = WorkingDayCalendar.WithoutHolidays.NextWorkingDay(previousMonth.FirstDay.AddDays(3));
        await ApprovedAsync(e001.Id, sick.Id, lastMonthDay, lastMonthDay, null, cancellationToken);

        // A week with the company day in it: five weekdays, four working days.
        var monday = companyDay.AddDays(-2);
        await ApprovedAsync(e001.Id, annual.Id, monday, monday.AddDays(4), "Family visit", cancellationToken);
        await SubmitAsync(e001.Id, annual.Id, monday.AddDays(14), monday.AddDays(15), "Short break", cancellationToken);

        var cancelled = await ApprovedAsync(e002.Id, annual.Id, monday, monday, "Appointment", cancellationToken);
        await requests.CancelAsync(cancelled.Id, new CancelLeaveRequest("Appointment moved"), cancellationToken);

        // Takes the balance below the low balance threshold of 3 days.
        await ApprovedAsync(e002.Id, annual.Id, monday.AddDays(7), monday.AddDays(8), "Course", cancellationToken);

        var rejected = await SubmitAsync(e002.Id, sick.Id, monday.AddDays(14), monday.AddDays(14), null, cancellationToken);
        await requests.RejectAsync(rejected.Id, new RejectLeaveRequest("Sick leave cannot be booked ahead"), cancellationToken);
    }

    private static DateOnly FirstWednesdayOnOrAfter(DateOnly date)
    {
        while (date.DayOfWeek != DayOfWeek.Wednesday)
        {
            date = date.AddDays(1);
        }

        return date;
    }

    private async Task SeedHolidaysAsync(int firstYear, int lastYear, DateOnly companyDay, CancellationToken cancellationToken)
    {
        for (var year = firstYear; year <= lastYear; year++)
        {
            await holidays.CreateAsync(new HolidayRequest(new DateOnly(year, 1, 1), "New Year's Day"), cancellationToken);
            await holidays.CreateAsync(new HolidayRequest(new DateOnly(year, 12, 25), "Christmas Day"), cancellationToken);
            await holidays.CreateAsync(new HolidayRequest(new DateOnly(year, 12, 26), "Day after Christmas"), cancellationToken);
        }

        await holidays.CreateAsync(new HolidayRequest(companyDay, CompanyDayName), cancellationToken);
    }

    private Task<EmployeeDto> AddEmployeeAsync(int number, string department, DateOnly startDate, CancellationToken cancellationToken) =>
        employees.CreateAsync(
            new CreateEmployeeRequest($"E{number:000}", $"Employee {number:000}", $"user{number}@example.com", department, startDate),
            cancellationToken);

    private Task<LeaveRequestDto> SubmitAsync(int employeeId, int leaveTypeId, DateOnly start, DateOnly end, string? reason, CancellationToken cancellationToken) =>
        requests.SubmitAsync(new SubmitLeaveRequest(employeeId, leaveTypeId, start, end, reason), cancellationToken);

    private async Task<LeaveRequestDto> ApprovedAsync(int employeeId, int leaveTypeId, DateOnly start, DateOnly end, string? reason, CancellationToken cancellationToken)
    {
        var submitted = await SubmitAsync(employeeId, leaveTypeId, start, end, reason, cancellationToken);
        return await requests.ApproveAsync(submitted.Id, new ApproveLeaveRequest(null), cancellationToken);
    }
}
