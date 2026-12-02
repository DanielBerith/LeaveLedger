import type { DateOnly } from "../common/dates.js";
import { LeaveDays } from "../common/leave-days.js";
import type { LedgerEntry, LedgerEntryKind } from "./ledger-entry.js";

export interface StatementLine {
  entry: LedgerEntry;
  runningBalance: number;
}

export interface Statement {
  openingBalance: number;
  closingBalance: number;
  lines: StatementLine[];
}

export interface YearTotals {
  year: number;
  accrued: number;
  taken: number;
  forfeited: number;
  expired: number;
}

export interface StatementFilter {
  from?: DateOnly | undefined;
  to?: DateOnly | undefined;
  kind?: LedgerEntryKind | undefined;
}

/** Date order, then posting order within a day. */
export function compareEntries(a: LedgerEntry, b: LedgerEntry): number {
  if (a.effectiveDate !== b.effectiveDate) {
    return a.effectiveDate < b.effectiveDate ? -1 : 1;
  }
  return a.postedAt.getTime() - b.postedAt.getTime() || a.id - b.id;
}

export const LedgerStatement = {
  /** The kind filter only hides lines; the running balance counts every entry. */
  build(entries: readonly LedgerEntry[], filter: StatementFilter = {}): Statement {
    let opening = 0;
    let running = 0;
    const lines: StatementLine[] = [];
    for (const entry of [...entries].sort(compareEntries)) {
      if (filter.to !== undefined && entry.effectiveDate > filter.to) {
        break;
      }
      running = LeaveDays.round(running + entry.days);
      if (filter.from !== undefined && entry.effectiveDate < filter.from) {
        opening = running;
        continue;
      }
      if (filter.kind === undefined || entry.kind === filter.kind) {
        lines.push({ entry, runningBalance: running });
      }
    }
    return { openingBalance: opening, closingBalance: running, lines };
  },

  /** Totals by the year of the effective date. Taken is net of cancelled leave and shown as a positive number. */
  totalsFor(entries: readonly LedgerEntry[], year: number): YearTotals {
    const prefix = `${year}-`;
    const inYear = entries.filter((e) => e.effectiveDate.startsWith(prefix));
    const total = (...kinds: LedgerEntryKind[]) =>
      inYear.filter((e) => kinds.includes(e.kind)).reduce((sum, e) => LeaveDays.round(sum + e.days), 0);
    return {
      year,
      accrued: total("Accrual"),
      taken: 0 - total("Taken", "Restored"),
      forfeited: 0 - total("Forfeited"),
      expired: 0 - total("Expired"),
    };
  },
};
