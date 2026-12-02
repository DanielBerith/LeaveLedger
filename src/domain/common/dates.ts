/** A calendar date without a time, written yyyy-mm-dd. Compares correctly as a string. */
export type DateOnly = string;

const datePattern = /^(\d{4})-(\d{2})-(\d{2})$/;
const dayMs = 86_400_000;

export function isDateOnly(value: string): boolean {
  const match = datePattern.exec(value);
  if (!match) {
    return false;
  }
  const [year, month, day] = [Number(match[1]), Number(match[2]), Number(match[3])];
  const date = new Date(Date.UTC(year, month - 1, day));
  return date.getUTCFullYear() === year && date.getUTCMonth() === month - 1 && date.getUTCDate() === day;
}

function parts(date: DateOnly): [number, number, number] {
  const match = datePattern.exec(date);
  if (!match) {
    throw new RangeError(`${date} is not a date in the form yyyy-mm-dd.`);
  }
  return [Number(match[1]), Number(match[2]), Number(match[3])];
}

function format(date: Date): DateOnly {
  return date.toISOString().slice(0, 10);
}

/** The UTC calendar date of a moment. */
export function dateOf(moment: Date): DateOnly {
  return format(moment);
}

export function startOfDay(date: DateOnly): Date {
  const [year, month, day] = parts(date);
  return new Date(Date.UTC(year, month - 1, day));
}

export function addDays(date: DateOnly, days: number): DateOnly {
  return format(new Date(startOfDay(date).getTime() + days * dayMs));
}

/** Whole days from <from> to <to>; negative when <to> is earlier. */
export function daysBetween(from: DateOnly, to: DateOnly): number {
  return Math.round((startOfDay(to).getTime() - startOfDay(from).getTime()) / dayMs);
}

/** 0 for Sunday to 6 for Saturday. */
export function dayOfWeek(date: DateOnly): number {
  return startOfDay(date).getUTCDay();
}

export function isWeekend(date: DateOnly): boolean {
  const day = dayOfWeek(date);
  return day === 0 || day === 6;
}

export function yearOf(date: DateOnly): number {
  return parts(date)[0];
}

export function monthOf(date: DateOnly): number {
  return parts(date)[1];
}
