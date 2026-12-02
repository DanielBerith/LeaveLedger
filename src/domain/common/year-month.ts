import { addDays, monthOf, yearOf, type DateOnly } from "./dates.js";

/** A calendar month, used for accrual periods. */
export class YearMonth {
  static readonly MinYear = 2000;
  static readonly MaxYear = 2100;

  readonly year: number;
  readonly month: number;

  constructor(year: number, month: number) {
    if (!Number.isInteger(year) || year < YearMonth.MinYear || year > YearMonth.MaxYear) {
      throw new RangeError(`Year must be between ${YearMonth.MinYear} and ${YearMonth.MaxYear}.`);
    }
    if (!Number.isInteger(month) || month < 1 || month > 12) {
      throw new RangeError("Month must be between 1 and 12.");
    }
    this.year = year;
    this.month = month;
  }

  static of(date: DateOnly): YearMonth {
    return new YearMonth(yearOf(date), monthOf(date));
  }

  static fromKey(key: number): YearMonth {
    return new YearMonth(Math.floor(key / 100), key % 100);
  }

  /** A sortable number such as 202603, stored in the database. */
  get key(): number {
    return this.year * 100 + this.month;
  }

  get firstDay(): DateOnly {
    return `${String(this.year).padStart(4, "0")}-${String(this.month).padStart(2, "0")}-01`;
  }

  get lastDay(): DateOnly {
    return addDays(this.next().firstDay, -1);
  }

  get daysInMonth(): number {
    return Number(this.lastDay.slice(8, 10));
  }

  next(): YearMonth {
    return this.addMonths(1);
  }

  previous(): YearMonth {
    return this.addMonths(-1);
  }

  addMonths(months: number): YearMonth {
    const index = this.year * 12 + (this.month - 1) + months;
    return new YearMonth(Math.floor(index / 12), (index % 12) + 1);
  }

  equals(other: YearMonth): boolean {
    return this.key === other.key;
  }

  toString(): string {
    return this.firstDay.slice(0, 7);
  }

  toJSON(): string {
    return this.toString();
  }
}
