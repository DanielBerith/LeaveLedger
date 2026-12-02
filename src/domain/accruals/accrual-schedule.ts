import type { DateOnly } from "../common/dates.js";
import { YearMonth } from "../common/year-month.js";

export const AccrualSchedule = {
  maxCatchUpMonths: 12,

  hasEnded(month: YearMonth, today: DateOnly): boolean {
    return month.lastDay < today;
  },

  /** Ended months after the last processed one, oldest first and at most twelve. */
  dueMonths(today: DateOnly, lastProcessed: YearMonth | null): YearMonth[] {
    const previous = YearMonth.of(today).previous();
    const earliest = previous.addMonths(-(AccrualSchedule.maxCatchUpMonths - 1));
    let first = lastProcessed === null ? previous : lastProcessed.next();
    if (first.key < earliest.key) {
      first = earliest;
    }
    const months: YearMonth[] = [];
    for (let month = first; month.key <= previous.key; month = month.next()) {
      months.push(month);
    }
    return months;
  },
};
