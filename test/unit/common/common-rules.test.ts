import { describe, expect, it } from "vitest";
import { pageOf, paged } from "../../../src/application/common/paging.js";
import { readBoolean, readInteger, readText } from "../../../src/api/settings.js";
import { summarize } from "../../../src/domain/auditing/audit-entry.js";
import { addDays, dateOf, dayOfWeek, daysBetween, isDateOnly, isWeekend, monthOf, yearOf } from "../../../src/domain/common/dates.js";
import { BusinessRuleError, InvalidStatusTransitionError } from "../../../src/domain/common/errors.js";
import { Guard } from "../../../src/domain/common/guard.js";
import { LeaveDays } from "../../../src/domain/common/leave-days.js";
import { hasAtMostDecimals, round } from "../../../src/domain/common/numbers.js";
import { StatusTransitions } from "../../../src/domain/common/status-transitions.js";
import { YearMonth } from "../../../src/domain/common/year-month.js";
import { containsPattern, escapeLike } from "../../../src/infrastructure/persistence/repository.js";

describe("rounding", () => {
  it.each([
    [1.005, 2, 1.01],
    [2.675, 2, 2.68],
    [1.004, 2, 1],
    [-1.005, 2, -1.01],
    [0.125, 2, 0.13],
    [9.5238095, 2, 9.52],
    [97.895, 2, 97.9],
    [0.05, 1, 0.1],
    [-0.004, 2, 0],
  ])("rounds %d to %d decimals, half away from zero, as %d", (value, decimals, expected) => {
    expect(round(value, decimals)).toBe(expected);
  });

  it("keeps leave days to hundredths and writes them without trailing zeros", () => {
    expect(LeaveDays.round(1.75 * 17 / 31)).toBe(0.96);
    expect(LeaveDays.round(0.1 + 0.2)).toBe(0.3);
    expect(LeaveDays.hasValidScale(1.25)).toBe(true);
    expect(LeaveDays.hasValidScale(1.255)).toBe(false);
    expect([1.75, 1.5, 5, 0, -0.5].map((d) => LeaveDays.format(d))).toEqual(["1.75", "1.5", "5", "0", "-0.5"]);
    expect(LeaveDays.format(-0)).toBe("0");
  });

  it("counts decimals", () => {
    expect(hasAtMostDecimals(12.5, 2)).toBe(true);
    expect(hasAtMostDecimals(12.505, 2)).toBe(false);
    expect(hasAtMostDecimals(Number.NaN, 2)).toBe(false);
  });
});

describe("dates", () => {
  it("are checked as real calendar dates", () => {
    expect(isDateOnly("2028-02-29")).toBe(true);
    expect(isDateOnly("2026-02-29")).toBe(false);
    expect(isDateOnly("2026-3-1")).toBe(false);
  });

  it("move by days and count the days between them", () => {
    expect(addDays("2026-02-27", 3)).toBe("2026-03-02");
    expect(addDays("2026-01-01", -1)).toBe("2025-12-31");
    expect(daysBetween("2026-03-01", "2026-03-16")).toBe(15);
    expect(daysBetween("2026-03-16", "2026-03-01")).toBe(-15);
  });

  it("know the day of the week, year and month in UTC", () => {
    expect(dayOfWeek("2026-03-16")).toBe(1);
    expect(isWeekend("2026-03-14")).toBe(true);
    expect(isWeekend("2026-03-16")).toBe(false);
    expect(dateOf(new Date("2026-03-16T23:59:59.999Z"))).toBe("2026-03-16");
    expect([yearOf("2026-03-16"), monthOf("2026-03-16")]).toEqual([2026, 3]);
  });
});

describe("year and month", () => {
  it("has a sortable key and its first and last day", () => {
    const month = new YearMonth(2028, 2);
    expect(month.key).toBe(202802);
    expect([month.firstDay, month.lastDay, month.daysInMonth]).toEqual(["2028-02-01", "2028-02-29", 29]);
    expect(new YearMonth(2026, 2).daysInMonth).toBe(28);
    expect(String(new YearMonth(2026, 3))).toBe("2026-03");
    expect(JSON.stringify({ month: new YearMonth(2026, 3) })).toBe('{"month":"2026-03"}');
  });

  it("moves across year ends", () => {
    expect(String(new YearMonth(2025, 12).next())).toBe("2026-01");
    expect(String(new YearMonth(2026, 1).previous())).toBe("2025-12");
    expect(String(new YearMonth(2026, 2).addMonths(-14))).toBe("2024-12");
    expect(String(new YearMonth(2026, 11).addMonths(3))).toBe("2027-02");
  });

  it("is read from a date or a key", () => {
    expect(YearMonth.of("2026-03-16").equals(new YearMonth(2026, 3))).toBe(true);
    expect(YearMonth.fromKey(202512).equals(new YearMonth(2025, 12))).toBe(true);
    expect(YearMonth.of("2026-03-16").equals(new YearMonth(2026, 4))).toBe(false);
  });

  it.each([
    [1999, 1],
    [2101, 1],
    [2026, 0],
    [2026, 13],
    [2026, 1.5],
  ])("refuses %d-%d", (year, month) => {
    expect(() => new YearMonth(year, month)).toThrow(RangeError);
  });
});

describe("status transitions", () => {
  const statuses = ["Draft", "Open", "Closed", "Cancelled"] as const;
  const transitions = new StatusTransitions<(typeof statuses)[number]>("Order", statuses)
    .allow("Draft", "Open", "Cancelled")
    .allow("Open", "Closed", "Cancelled");

  it("list the allowed moves in declared order", () => {
    expect(transitions.allowedFrom("Draft")).toEqual(["Open", "Cancelled"]);
    expect(transitions.allowedFrom("Closed")).toEqual([]);
    expect(transitions.isFinal("Cancelled")).toBe(true);
  });

  it("reject any other move", () => {
    expect(() => transitions.ensureCanTransition("Draft", "Open")).not.toThrow();
    const error = (() => {
      try {
        transitions.ensureCanTransition("Closed", "Open");
      } catch (caught) {
        return caught;
      }
      return undefined;
    })();
    expect(error).toBeInstanceOf(InvalidStatusTransitionError);
    expect((error as InvalidStatusTransitionError).message).toBe("Order cannot move from Closed to Open.");
    expect((error as InvalidStatusTransitionError).code).toBe("invalid_status_transition");
  });
});

describe("guards", () => {
  it("trim text and turn blank optional text into null", () => {
    expect(Guard.text("  Leave type A ", "Name", 20)).toBe("Leave type A");
    expect(Guard.optionalText("   ", "Notes", 20)).toBeNull();
    expect(Guard.optionalText(undefined, "Notes", 20)).toBeNull();
    expect(Guard.positiveDays(1.25, "Days")).toBe(1.25);
  });

  it.each([
    [() => Guard.text(" ", "Name", 20), "required", "Name is required."],
    [() => Guard.text("x".repeat(21), "Name", 20), "too_long", "Name must be at most 20 characters."],
    [() => Guard.optionalText("x".repeat(21), "Notes", 20), "too_long", "Notes must be at most 20 characters."],
    [() => Guard.positiveDays(0, "Days"), "invalid_days", "Days must be greater than zero."],
    [() => Guard.positiveDays(-1, "Days"), "invalid_days", "Days must be greater than zero."],
    [() => Guard.positiveDays(Number.NaN, "Days"), "invalid_days", "Days must be greater than zero."],
    [() => Guard.positiveDays(1.005, "Days"), "invalid_days", "Days can have at most 2 decimals."],
  ])("raise a coded rule error %#", (act, code, message) => {
    expect(act).toThrow(BusinessRuleError);
    expect(act).toThrow(message);
    try {
      act();
    } catch (error) {
      expect((error as BusinessRuleError).code).toBe(code);
    }
  });
});

describe("settings", () => {
  it("fall back to the default when not set", () => {
    expect(readText({}, "HOST", "127.0.0.1")).toBe("127.0.0.1");
    expect(readBoolean({ SEED: " " }, "SEED", true)).toBe(true);
    expect(readInteger({}, "PORT", 5081, 1, 65535)).toBe(5081);
  });

  it("read the values given", () => {
    expect(readText({ HOST: " 0.0.0.0 " }, "HOST", "127.0.0.1")).toBe("0.0.0.0");
    expect(readBoolean({ SEED: "FALSE" }, "SEED", true)).toBe(false);
    expect(readBoolean({ SEED: "1" }, "SEED", false)).toBe(true);
    expect(readInteger({ INTERVAL: "15" }, "INTERVAL", 60, 1, 1440)).toBe(15);
  });

  it("refuse values that cannot be read", () => {
    expect(() => readBoolean({ SEED: "yes" }, "SEED", true)).toThrow('SEED must be true or false, not "yes".');
    expect(() => readInteger({ INTERVAL: "0" }, "INTERVAL", 60, 1, 1440)).toThrow('INTERVAL must be a whole number from 1 to 1440, not "0".');
    expect(() => readInteger({ INTERVAL: "1.5" }, "INTERVAL", 60, 1, 1440)).toThrow("INTERVAL must be a whole number");
  });
});

describe("paging and search", () => {
  it("works out the pages", () => {
    expect(paged([1, 2], 1, 2, 5)).toEqual({ items: [1, 2], page: 1, pageSize: 2, totalCount: 5, totalPages: 3, hasPreviousPage: false, hasNextPage: true });
    expect(paged([], 1, 20, 0)).toMatchObject({ totalPages: 0, hasNextPage: false });
  });

  it("pages a list in memory with the default page size", () => {
    const numbers = Array.from({ length: 45 }, (_, i) => i + 1);
    expect(pageOf(numbers, {}).items).toHaveLength(20);
    expect(pageOf(numbers, { page: 3 })).toMatchObject({ items: [41, 42, 43, 44, 45], totalPages: 3, hasNextPage: false, hasPreviousPage: true });
  });

  it("takes wildcards in a search literally", () => {
    expect(escapeLike("50%_off\\")).toBe("50\\%\\_off\\\\");
    expect(containsPattern("  chairs ")).toBe("%chairs%");
  });
});

describe("audit summaries", () => {
  it("describe what happened", () => {
    expect(summarize("Supplier", "Created", { code: "SUP-A" })).toBe("Supplier created");
    expect(summarize("Supplier", "Deleted", {})).toBe("Supplier deleted");
    expect(summarize("Tender", "Updated", { status: { from: "Draft", to: "Open" }, openedAt: { from: null, to: "x" } })).toBe(
      "Status changed from Draft to Open",
    );
    expect(summarize("Category", "Updated", { isActive: { from: true, to: false } })).toBe("Category deactivated");
    expect(summarize("Tender", "Updated", { deadline: { from: 1, to: 2 }, deadlineExtensions: { from: 0, to: 1 } })).toBe(
      "Changed deadline, deadlineExtensions",
    );
  });
});
