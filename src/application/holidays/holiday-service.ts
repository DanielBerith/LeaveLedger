import { z } from "zod";
import { daysBetween, dayOfWeek, isDateOnly, type DateOnly } from "../../domain/common/dates.js";
import { YearMonth } from "../../domain/common/year-month.js";
import { PublicHoliday } from "../../domain/holidays/public-holiday.js";
import { WorkingDayCalendar, type HolidayInRange } from "../../domain/holidays/working-day-calendar.js";
import { ConflictError } from "../common/errors.js";
import { mapPage, type Paged } from "../common/paging.js";
import { checkDateRange, date, object, pagingShape, parse, query, text } from "../common/validation.js";
import { found, type AppUnitOfWork, type HolidayRepository } from "../repositories.js";

const dayNames = ["Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday"] as const;

export interface HolidayDto {
  id: number;
  date: DateOnly;
  name: string;
  dayOfWeek: string;
  fallsOnWeekend: boolean;
}

export interface WorkingDaysDto {
  from: DateOnly;
  to: DateOnly;
  calendarDays: number;
  workingDays: number;
  weekendDays: number;
  holidays: HolidayInRange[];
}

export function toHolidayDto(holiday: PublicHoliday): HolidayDto {
  return {
    id: holiday.id,
    date: holiday.date,
    name: holiday.name,
    dayOfWeek: dayNames[dayOfWeek(holiday.date)] ?? "",
    fallsOnWeekend: holiday.fallsOnWeekend,
  };
}

interface IssueSink {
  addIssue(issue: { code: "custom"; message: string; path: PropertyKey[] }): void;
}

/** Limits a range to what the working-day calendar will count. */
export function checkSpan(from: DateOnly | undefined, to: DateOnly | undefined, ctx: IssueSink, toField: string): void {
  if (from && to && isDateOnly(from) && isDateOnly(to) && daysBetween(from, to) + 1 > WorkingDayCalendar.MaxRangeDays) {
    ctx.addIssue({ code: "custom", message: `The range can cover at most ${WorkingDayCalendar.MaxRangeDays} days.`, path: [toField] });
  }
}

export const holidayRequest = object({ date: date(), name: text(PublicHoliday.NameMaxLength) });

export const holidayQuery = z
  .object({
    year: query.integer(YearMonth.MinYear, YearMonth.MaxYear),
    from: query.date(),
    to: query.date(),
    search: query.text(100),
    ...pagingShape,
  })
  .superRefine((value, ctx) => checkDateRange(value.from, value.to, ctx, "to", "from"));

export const workingDaysQuery = z
  .object({ from: query.requiredDate(), to: query.requiredDate() })
  .superRefine((value, ctx) => {
    checkDateRange(value.from, value.to, ctx, "to", "from");
    checkSpan(value.from, value.to, ctx, "to");
  });

/** Builds a working-day calendar holding the holidays between two dates. */
export function calendarFor(holidays: HolidayRepository, from: DateOnly, to: DateOnly): WorkingDayCalendar {
  return new WorkingDayCalendar(holidays.between(from, to));
}

const entityName = "Holiday";

export class HolidayService {
  readonly #uow: AppUnitOfWork;

  constructor(uow: AppUnitOfWork) {
    this.#uow = uow;
  }

  list(input: unknown): Paged<HolidayDto> {
    const filter = parse(holidayQuery, input);
    return this.#uow.read((tx) => mapPage(tx.holidays.list(filter), toHolidayDto));
  }

  get(id: number): HolidayDto {
    return this.#uow.read((tx) => toHolidayDto(found(tx.holidays.get(id), entityName, id)));
  }

  /** Requests already submitted keep the working days counted when they were submitted. */
  create(actor: string, input: unknown): Promise<HolidayDto> {
    const request = parse(holidayRequest, input);
    return this.#uow.write(actor, (tx) => {
      const holiday = PublicHoliday.create(request.date, request.name);
      ensureDateIsFree(tx.holidays, holiday.date, null);
      tx.holidays.add(holiday);
      tx.save();
      return toHolidayDto(holiday);
    });
  }

  update(actor: string, id: number, input: unknown): Promise<HolidayDto> {
    const request = parse(holidayRequest, input);
    return this.#uow.write(actor, (tx) => {
      const holiday = found(tx.holidays.get(id), entityName, id);
      holiday.change(request.date, request.name);
      ensureDateIsFree(tx.holidays, holiday.date, holiday.id);
      return toHolidayDto(holiday);
    });
  }

  delete(actor: string, id: number): Promise<void> {
    return this.#uow.write(actor, (tx) => {
      tx.holidays.remove(found(tx.holidays.get(id), entityName, id));
    });
  }

  workingDays(input: unknown): WorkingDaysDto {
    const { from, to } = parse(workingDaysQuery, input);
    return this.#uow.read((tx) => ({ from, to, ...calendarFor(tx.holidays, from, to).breakdown(from, to) }));
  }
}

function ensureDateIsFree(holidays: HolidayRepository, date: DateOnly, exceptId: number | null): void {
  if (holidays.dateTaken(date, exceptId)) {
    throw new ConflictError(`There is already a holiday on ${date}.`);
  }
}
