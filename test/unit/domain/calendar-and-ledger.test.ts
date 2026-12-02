import { describe, expect, it } from "vitest";
import { LedgerEntry, type LedgerEntryKind } from "../../../src/domain/accounts/ledger-entry.js";
import { LedgerStatement } from "../../../src/domain/accounts/ledger-statement.js";
import { WorkingDayCalendar } from "../../../src/domain/holidays/working-day-calendar.js";

const calendar = new WorkingDayCalendar([
  { date: "2026-04-08", name: "Company Day" },
  { date: "2026-04-11", name: "Saturday Fair" },
  { date: "2026-04-08", name: "Duplicate" },
]);

describe("working-day calendar", () => {
  it("counts weekdays that are not holidays", () => {
    expect(calendar.breakdown("2026-04-06", "2026-04-12")).toEqual({
      calendarDays: 7,
      workingDays: 4,
      weekendDays: 2,
      holidays: [{ date: "2026-04-08", name: "Company Day" }],
    });
  });

  it("does not count a holiday on a weekend twice", () => {
    expect(calendar.breakdown("2026-04-11", "2026-04-11")).toEqual({ calendarDays: 1, workingDays: 0, weekendDays: 1, holidays: [] });
  });

  it("knows working days and holidays", () => {
    expect(calendar.isHoliday("2026-04-08")).toBe(true);
    expect(calendar.isWorkingDay("2026-04-08")).toBe(false);
    expect(calendar.isWorkingDay("2026-04-12")).toBe(false);
    expect(calendar.isWorkingDay("2026-04-09")).toBe(true);
    expect(WorkingDayCalendar.withoutHolidays.countWorkingDays("2026-03-16", "2026-03-31")).toBe(12);
  });

  it("finds the next working day", () => {
    expect(calendar.nextWorkingDay("2026-04-08")).toBe("2026-04-09");
    expect(calendar.nextWorkingDay("2026-04-10")).toBe("2026-04-10");
    expect(calendar.nextWorkingDay("2026-04-11")).toBe("2026-04-13");
  });

  it("counts a range of up to 366 days", () => {
    expect(WorkingDayCalendar.withoutHolidays.breakdown("2028-01-01", "2028-12-31").calendarDays).toBe(366);
    expect(() => WorkingDayCalendar.withoutHolidays.breakdown("2026-01-01", "2027-01-02")).toThrow("A range can cover at most 366 days.");
    expect(() => calendar.breakdown("2026-04-10", "2026-04-09")).toThrow("The end date is before the start date.");
  });
});

let nextId = 1;

function entry(kind: LedgerEntryKind, days: number, effectiveDate: string, postedAt = "2026-03-16T09:00:00Z"): LedgerEntry {
  return LedgerEntry.restore({
    id: nextId++,
    kind,
    days,
    effectiveDate,
    period: null,
    leaveRequestId: null,
    description: `${kind} ${days}`,
    postedAt: new Date(postedAt),
  });
}

describe("ledger statement", () => {
  const entries = [
    entry("Taken", -2, "2026-02-02"),
    entry("Accrual", 2, "2026-01-31"),
    entry("Accrual", 2, "2026-02-28"),
    entry("Accrual", 2, "2025-12-31"),
    entry("Forfeited", -0.5, "2025-12-31", "2026-03-17T00:00:00Z"),
  ];

  it("lists entries in date order with a running balance", () => {
    const statement = LedgerStatement.build(entries);
    expect(statement.lines.map((l) => [l.entry.effectiveDate, l.entry.kind, l.runningBalance])).toEqual([
      ["2025-12-31", "Accrual", 2],
      ["2025-12-31", "Forfeited", 1.5],
      ["2026-01-31", "Accrual", 3.5],
      ["2026-02-02", "Taken", 1.5],
      ["2026-02-28", "Accrual", 3.5],
    ]);
    expect([statement.openingBalance, statement.closingBalance]).toEqual([0, 3.5]);
  });

  it("opens with the balance before the start of the range", () => {
    const statement = LedgerStatement.build(entries, { from: "2026-01-01" });
    expect(statement.openingBalance).toBe(1.5);
    expect(statement.lines).toHaveLength(3);
  });

  it("closes with the balance at the end of the range", () => {
    const statement = LedgerStatement.build(entries, { from: "2026-01-01", to: "2026-02-15" });
    expect(statement.lines.map((l) => l.entry.kind)).toEqual(["Accrual", "Taken"]);
    expect([statement.openingBalance, statement.closingBalance]).toEqual([1.5, 1.5]);
  });

  it("hides other kinds but keeps them in the running balance", () => {
    const statement = LedgerStatement.build(entries, { kind: "Accrual" });
    expect(statement.lines.map((l) => l.runningBalance)).toEqual([2, 3.5, 3.5]);
    expect(statement.closingBalance).toBe(3.5);
  });

  it("keeps the posting order of entries on the same day", () => {
    const sameDay = [entry("Restored", 1, "2026-03-02", "2026-03-10T10:00:00Z"), entry("Taken", -1, "2026-03-02", "2026-03-01T10:00:00Z")];
    expect(LedgerStatement.build(sameDay).lines.map((l) => [l.entry.kind, l.runningBalance])).toEqual([
      ["Taken", -1],
      ["Restored", 0],
    ]);
  });

  it("is empty for an empty ledger", () => {
    expect(LedgerStatement.build([])).toEqual({ openingBalance: 0, closingBalance: 0, lines: [] });
  });
});

describe("yearly totals", () => {
  it("net cancelled leave and show debits as positive numbers", () => {
    const entries = [
      entry("Accrual", 1.75, "2026-01-31"),
      entry("Accrual", 1.75, "2026-02-28"),
      entry("Taken", -3, "2026-02-02"),
      entry("Restored", 1, "2026-02-02"),
      entry("Expired", -1.5, "2026-03-31"),
      entry("Forfeited", -4, "2025-12-31"),
    ];
    expect(LedgerStatement.totalsFor(entries, 2026)).toEqual({ year: 2026, accrued: 3.5, taken: 2, forfeited: 0, expired: 1.5 });
    expect(LedgerStatement.totalsFor(entries, 2025)).toEqual({ year: 2025, accrued: 0, taken: 0, forfeited: 4, expired: 0 });
  });
});
