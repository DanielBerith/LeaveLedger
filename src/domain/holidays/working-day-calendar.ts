import { addDays, daysBetween, isWeekend, type DateOnly } from "../common/dates.js";

export interface HolidayInRange {
  date: DateOnly;
  name: string;
}

export interface DayBreakdown {
  calendarDays: number;
  workingDays: number;
  weekendDays: number;
  holidays: HolidayInRange[];
}

/** Counts working days: Monday to Friday, excluding the holidays the calendar was built with. */
export class WorkingDayCalendar {
  static readonly MaxRangeDays = 366;
  static readonly withoutHolidays = new WorkingDayCalendar([]);

  readonly #holidays = new Map<DateOnly, string>();

  constructor(holidays: Iterable<HolidayInRange>) {
    for (const { date, name } of holidays) {
      if (!this.#holidays.has(date)) {
        this.#holidays.set(date, name);
      }
    }
  }

  isHoliday(date: DateOnly): boolean {
    return this.#holidays.has(date);
  }

  isWorkingDay(date: DateOnly): boolean {
    return !isWeekend(date) && !this.isHoliday(date);
  }

  countWorkingDays(start: DateOnly, end: DateOnly): number {
    return this.breakdown(start, end).workingDays;
  }

  breakdown(start: DateOnly, end: DateOnly): DayBreakdown {
    const calendarDays = rangeLength(start, end);
    let workingDays = 0;
    let weekendDays = 0;
    const holidays: HolidayInRange[] = [];
    for (let date = start; date <= end; date = addDays(date, 1)) {
      const holiday = this.#holidays.get(date);
      if (isWeekend(date)) {
        weekendDays++;
      } else if (holiday !== undefined) {
        holidays.push({ date, name: holiday });
      } else {
        workingDays++;
      }
    }
    return { calendarDays, workingDays, weekendDays, holidays };
  }

  nextWorkingDay(date: DateOnly): DateOnly {
    let candidate = date;
    for (let i = 0; i < WorkingDayCalendar.MaxRangeDays && !this.isWorkingDay(candidate); i++) {
      candidate = addDays(candidate, 1);
    }
    return candidate;
  }
}

function rangeLength(start: DateOnly, end: DateOnly): number {
  if (end < start) {
    throw new RangeError("The end date is before the start date.");
  }
  const days = daysBetween(start, end) + 1;
  if (days > WorkingDayCalendar.MaxRangeDays) {
    throw new RangeError(`A range can cover at most ${WorkingDayCalendar.MaxRangeDays} days.`);
  }
  return days;
}
