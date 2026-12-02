import { SystemActor, type Clock } from "../../application/common/ports.js";
import type { LeaveRequestDto } from "../../application/requests/leave-request-contracts.js";
import type { Services } from "../../application/services.js";
import { addDays, dateOf, dayOfWeek, type DateOnly } from "../../domain/common/dates.js";
import { YearMonth } from "../../domain/common/year-month.js";
import { WorkingDayCalendar } from "../../domain/holidays/working-day-calendar.js";

export const CompanyDayName = "Company Day";

function firstWednesdayOnOrAfter(date: DateOnly): DateOnly {
  let day = date;
  while (dayOfWeek(day) !== 3) {
    day = addDays(day, 1);
  }
  return day;
}

/** Adds sample data relative to today. Returns false when data is already present. */
export async function seedSampleData(services: Services, clock: Clock): Promise<boolean> {
  if (services.employees.list({ pageSize: "1" }).totalCount > 0) {
    return false;
  }
  const actor = SystemActor;
  const today = dateOf(clock.now());
  const thisMonth = YearMonth.of(today);
  const previousMonth = thisMonth.previous();
  const lastMarch = new YearMonth(previousMonth.month >= 3 ? previousMonth.year : previousMonth.year - 1, 3);
  const firstMonth = new YearMonth(lastMarch.year - 1, 1);
  const nextMonth = thisMonth.next();
  const companyDay = firstWednesdayOnOrAfter(addDays(nextMonth.firstDay, 7));

  for (let year = firstMonth.year; year <= nextMonth.year + 1; year++) {
    await services.holidays.create(actor, { date: `${year}-01-01`, name: "New Year's Day" });
    await services.holidays.create(actor, { date: `${year}-12-25`, name: "Christmas Day" });
    await services.holidays.create(actor, { date: `${year}-12-26`, name: "Day after Christmas" });
  }
  await services.holidays.create(actor, { date: companyDay, name: CompanyDayName });

  const leaveType = async (code: string, name: string, rate: number, limit: number | null, expiry: number | null, threshold: number | null) =>
    (
      await services.leaveTypes.create(actor, {
        code,
        name,
        monthlyAccrualRate: rate,
        carryOverLimit: limit,
        carryOverExpiryMonths: expiry,
        lowBalanceThreshold: threshold,
      })
    ).id;
  const annual = await leaveType("ANNUAL", "Annual leave", 1.75, 5, 3, 3);
  const sick = await leaveType("SICK", "Sick leave", 1, null, null, null);
  await leaveType("STUDY", "Study leave", 0.5, 0, null, null);
  const legacy = await leaveType("LEGACY", "Legacy leave", 1, null, null, null);

  const employee = async (index: number, department: string, startDate: DateOnly) => {
    const number = String(index).padStart(3, "0");
    const created = await services.employees.create(actor, {
      employeeNumber: `E${number}`,
      displayName: `Employee ${number}`,
      email: `user${index}@example.com`,
      department,
      startDate,
    });
    return created.id;
  };
  const e001 = await employee(1, "Department A", `${firstMonth.year - 2}-01-10`);
  const e002 = await employee(2, "Department A", addDays(thisMonth.addMonths(-3).firstDay, 14));
  await employee(3, "Department B", thisMonth.firstDay);
  const e004 = await employee(4, "Department B", `${firstMonth.year - 1}-06-01`);
  await employee(5, "Department B", nextMonth.firstDay);

  const submit = (employeeId: number, leaveTypeId: number, startDate: DateOnly, endDate: DateOnly, reason: string | null) =>
    services.requests.submit(actor, { employeeId, leaveTypeId, startDate, endDate, reason });
  const approved = async (employeeId: number, leaveTypeId: number, startDate: DateOnly, endDate: DateOnly, reason: string | null): Promise<LeaveRequestDto> => {
    const submitted = await submit(employeeId, leaveTypeId, startDate, endDate, reason);
    return services.requests.approve(actor, submitted.id, {});
  };
  const weekday = (date: DateOnly) => WorkingDayCalendar.withoutHolidays.nextWorkingDay(date);

  const lastDecember = new YearMonth(lastMarch.year - 1, 12);
  for (let month = firstMonth; month.key <= previousMonth.key; month = month.next()) {
    if (month.equals(previousMonth)) {
      // The last run shows an inactive employee and leaves an account on an inactive leave type.
      await services.employees.deactivate(actor, e004);
      await services.leaveTypes.deactivate(actor, legacy);
    }
    await services.accruals.run(actor, { year: month.year, month: month.month });
    if (month.equals(lastDecember)) {
      // Uses part of the carried-over days before they expire at the end of March.
      const start = weekday(`${lastMarch.year}-02-02`);
      await approved(e001, annual, start, weekday(addDays(start, 1)), "Winter break");
    }
  }

  const lastMonthDay = weekday(addDays(previousMonth.firstDay, 3));
  await approved(e001, sick, lastMonthDay, lastMonthDay, null);

  // A week with the company day in it: five weekdays, four working days.
  const monday = addDays(companyDay, -2);
  await approved(e001, annual, monday, addDays(monday, 4), "Family visit");
  await submit(e001, annual, addDays(monday, 14), addDays(monday, 15), "Short break");
  const cancelled = await approved(e002, annual, monday, monday, "Appointment");
  await services.requests.cancel(actor, cancelled.id, { reason: "Appointment moved" });
  // Takes the balance below the low balance threshold of 3 days.
  await approved(e002, annual, addDays(monday, 7), addDays(monday, 8), "Course");
  const rejected = await submit(e002, sick, addDays(monday, 14), addDays(monday, 14), null);
  await services.requests.reject(actor, rejected.id, { reason: "Sick leave cannot be booked ahead" });
  return true;
}
