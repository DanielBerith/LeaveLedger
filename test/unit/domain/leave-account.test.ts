import { describe, expect, it } from "vitest";
import { LeaveAccount, type LeaveBalanceLow } from "../../../src/domain/accounts/leave-account.js";
import { BusinessRuleError } from "../../../src/domain/common/errors.js";
import { YearMonth } from "../../../src/domain/common/year-month.js";
import { accountWith, carriedOver, caught, February, January, March, Now, rules } from "../support/builders.js";

function codeOf(act: () => unknown): string {
  const error = caught(act);
  expect(error).toBeInstanceOf(BusinessRuleError);
  return (error as BusinessRuleError).code;
}

describe("accrual", () => {
  it("posts an entry at the end of the month and remembers the month", () => {
    const account = LeaveAccount.open(1, 2);
    const entry = account.accrue(March, 1.75, Now);

    expect(entry).toMatchObject({ kind: "Accrual", days: 1.75, effectiveDate: "2026-03-31", period: 202603, leaveRequestId: null });
    expect(entry.description).toBe("Accrual for 2026-03");
    expect(entry.postedAt).toBe(Now);
    expect(account.balance).toBe(1.75);
    expect(account.lastAccruedPeriod).toBe(202603);
    expect(String(account.lastAccruedMonth)).toBe("2026-03");
    expect(account.entries).toEqual([entry]);
  });

  it("never accrues the same month twice", () => {
    const account = LeaveAccount.open(1, 1);
    account.accrue(February, 2, Now);
    const error = caught(() => account.accrue(February, 2, Now));
    expect(error.message).toBe("Leave has already been accrued up to 2026-02; 2026-02 cannot be accrued again.");
    expect((error as BusinessRuleError).code).toBe("already_accrued");
    expect(account.balance).toBe(2);
  });

  it("does not accrue an earlier month after a later one", () => {
    const account = LeaveAccount.open(1, 1);
    account.accrue(February, 2, Now);
    expect(codeOf(() => account.accrue(January, 2, Now))).toBe("already_accrued");
    expect(account.hasAccrued(January)).toBe(true);
    expect(account.hasAccrued(March)).toBe(false);
  });

  it("takes positive days in hundredths only", () => {
    const account = LeaveAccount.open(1, 1);
    expect(codeOf(() => account.accrue(March, 0, Now))).toBe("invalid_days");
    expect(codeOf(() => account.accrue(March, 1.005, Now))).toBe("invalid_days");
    expect(account.entries).toHaveLength(0);
  });

  it("waits for the previous year to be closed before a new year accrues", () => {
    const account = accountWith(2);
    expect(account.hasOpenYearBefore(January)).toBe(true);
    const error = caught(() => account.accrue(January, 2, Now));
    expect(error.message).toBe("The year 2025 must be closed before 2026-01 can be accrued.");
    expect((error as BusinessRuleError).code).toBe("previous_year_open");
  });

  it("accrues the next year once the previous one is closed", () => {
    const account = accountWith(2);
    account.closeYear(2025, rules(), Now);
    account.accrue(January, 2, Now);
    expect(account.balance).toBe(4);
    expect(account.hasOpenYearBefore(February)).toBe(false);
  });

  it("does not accrue in a closed year", () => {
    const account = LeaveAccount.open(1, 1);
    account.accrue(new YearMonth(2025, 11), 2, Now);
    account.closeYear(2025, rules(), Now);
    const error = caught(() => account.accrue(new YearMonth(2025, 12), 2, Now));
    expect(error.message).toBe("The year 2025 has been closed for this account.");
    expect((error as BusinessRuleError).code).toBe("year_closed");
  });
});

describe("pending days", () => {
  it("are held without touching the balance", () => {
    const account = accountWith(10);
    account.reserve(3);
    expect([account.balance, account.pendingDays, account.available]).toEqual([10, 3, 7]);
  });

  it("cannot be more than is available", () => {
    const account = accountWith(10);
    account.reserve(8);
    const error = caught(() => account.reserve(2.5));
    expect(error.message).toBe("2.5 days are needed but only 2 are available.");
    expect((error as BusinessRuleError).code).toBe("insufficient_balance");
    expect(account.pendingDays).toBe(8);
  });

  it("can use every available day", () => {
    const account = accountWith(4.5);
    account.reserve(4.5);
    expect(account.available).toBe(0);
  });

  it("are given back on release", () => {
    const account = accountWith(10);
    account.reserve(3);
    account.release(1.5);
    expect([account.pendingDays, account.available]).toEqual([1.5, 8.5]);
    expect(() => account.release(2)).toThrow("Cannot release 2 days; only 1.5 are pending.");
  });

  it("add up without binary noise", () => {
    const account = accountWith(10);
    account.reserve(0.1);
    account.reserve(0.2);
    expect(account.pendingDays).toBe(0.3);
    expect(account.available).toBe(9.7);
  });
});

describe("taking leave", () => {
  it("moves the days from pending to the ledger", () => {
    const account = accountWith(10);
    account.reserve(3);
    const entry = account.take(7, 3, "2026-03-23", rules(), Now);

    expect(entry).toMatchObject({ kind: "Taken", days: -3, effectiveDate: "2026-03-23", period: null, leaveRequestId: 7 });
    expect(entry.description).toBe("Leave request 7");
    expect([account.balance, account.pendingDays, account.available]).toEqual([7, 0, 7]);
  });

  it("needs the days to have been reserved first", () => {
    const account = accountWith(10);
    expect(() => account.take(7, 3, "2026-03-23", rules(), Now)).toThrow("Only 0 days are pending; 3 cannot be taken.");
  });

  it("refuses more than the balance and changes nothing", () => {
    const expired = LeaveAccount.restore(
      {
        id: 1,
        version: 1,
        employeeId: 1,
        leaveTypeId: 1,
        balance: 2,
        pendingDays: 4,
        lastAccruedPeriod: 202512,
        closedThroughYear: 2025,
        carriedOverDays: 0,
        carryOverExpiresOn: null,
      },
      [],
    );
    const error = caught(() => expired.take(7, 4, "2026-03-23", rules(), Now));
    expect(error.message).toBe("4 days are needed but the balance is only 2.");
    expect((error as BusinessRuleError).code).toBe("insufficient_balance");
    expect([expired.balance, expired.pendingDays, expired.entries.length]).toEqual([2, 4, 0]);
  });

  it("restores cancelled leave as a credit", () => {
    const account = accountWith(10);
    account.reserve(3);
    account.take(7, 3, "2026-03-23", rules(), Now);
    const entry = account.restoreDays(7, 3, "2026-03-23", Now);
    expect(entry).toMatchObject({ kind: "Restored", days: 3, leaveRequestId: 7, description: "Leave request 7 cancelled" });
    expect(account.balance).toBe(10);
  });
});

describe("low balance", () => {
  it("is raised once when the balance falls below the threshold", () => {
    const account = accountWith(5, 4, 9);
    account.reserve(3);
    account.take(7, 1, "2026-03-23", rules(), Now);
    expect(account.hasEvents).toBe(false);

    account.take(8, 1.5, "2026-03-24", rules(), Now);
    const events = account.dequeueEvents() as LeaveBalanceLow[];
    expect(events).toEqual([{ type: "LeaveBalanceLow", employeeId: 4, leaveTypeId: 9, balance: 2.5, threshold: 3, occurredAt: Now }]);

    account.take(9, 0.5, "2026-03-25", rules(), Now);
    expect(account.hasEvents).toBe(false);
  });

  it("is not raised when the balance reaches the threshold exactly", () => {
    const account = accountWith(5);
    account.reserve(2);
    account.take(7, 2, "2026-03-23", rules(), Now);
    expect(account.balance).toBe(3);
    expect(account.hasEvents).toBe(false);
  });

  it("is not raised without a threshold", () => {
    const account = accountWith(5);
    account.reserve(5);
    account.take(7, 5, "2026-03-23", rules({ lowBalanceThreshold: null }), Now);
    expect(account.hasEvents).toBe(false);
  });

  it("is removed once dequeued", () => {
    const account = accountWith(4);
    account.reserve(2);
    account.take(7, 2, "2026-03-23", rules(), Now);
    expect(account.dequeueEvents()).toHaveLength(1);
    expect(account.dequeueEvents()).toHaveLength(0);
  });
});

describe("closing a year", () => {
  it("forfeits the days above the limit on 31 December", () => {
    const account = accountWith(21);
    const outcome = account.closeYear(2025, rules(), Now);

    expect(outcome).toEqual({ carried: 5, forfeited: 16, expiresOn: "2026-03-31" });
    expect(account.entries.at(-1)).toMatchObject({
      kind: "Forfeited",
      days: -16,
      effectiveDate: "2025-12-31",
      period: 202512,
      description: "Above the carry-over limit at the end of 2025",
    });
    expect([account.balance, account.closedThroughYear, account.carriedOverDays, account.carryOverExpiresOn]).toEqual([5, 2025, 5, "2026-03-31"]);
  });

  it("posts nothing when the balance is within the limit", () => {
    const account = accountWith(4);
    account.closeYear(2025, rules(), Now);
    expect(account.entries.map((e) => e.kind)).toEqual(["Accrual"]);
    expect(account.carriedOverDays).toBe(4);
  });

  it("happens once per year", () => {
    const account = accountWith(4);
    account.closeYear(2025, rules(), Now);
    expect(account.canCloseYear(2025)).toBe(false);
    const error = caught(() => account.closeYear(2025, rules(), Now));
    expect(error.message).toBe("The year 2025 cannot be closed for this account again.");
    expect((error as BusinessRuleError).code).toBe("year_already_closed");
  });

  it("cannot happen after a later year has accrued", () => {
    const account = LeaveAccount.open(1, 1);
    account.accrue(January, 2, Now);
    expect(account.canCloseYear(2025)).toBe(false);
    expect(account.canCloseYear(2026)).toBe(true);
  });

  it("raises low balance when the forfeit takes the balance below the threshold", () => {
    const account = accountWith(10);
    account.closeYear(2025, rules({ carryOverLimit: 2, lowBalanceThreshold: 3 }), Now);
    expect(account.dequeueEvents()).toEqual([expect.objectContaining({ type: "LeaveBalanceLow", balance: 2, threshold: 3 })]);
  });
});

describe("expiry of carried-over days", () => {
  it("does nothing before the expiry date", () => {
    const account = carriedOver(5);
    expect(account.expireCarryOver("2026-03-30", rules(), Now)).toBe(0);
    expect(account.carryOverExpiresOn).toBe("2026-03-31");
  });

  it("expires the unused carry-over on the expiry date", () => {
    const account = carriedOver(5);
    account.accrue(January, 2, Now);
    expect(account.expireCarryOver("2026-03-31", rules(), Now)).toBe(5);
    expect(account.entries.at(-1)).toMatchObject({
      kind: "Expired",
      days: -5,
      effectiveDate: "2026-03-31",
      period: 202603,
      description: "Carried-over days from 2025 not used by 2026-03-31",
    });
    expect([account.balance, account.carryOverExpiresOn]).toEqual([2, null]);
  });

  it("counts leave taken before the expiry as using the carry-over first", () => {
    const account = carriedOver(5);
    account.accrue(January, 2, Now);
    account.reserve(2);
    account.take(7, 2, "2026-02-02", rules(), Now);
    expect(account.expireCarryOver("2026-03-31", rules(), Now)).toBe(3);
    expect(account.balance).toBe(2);
  });

  it("does not count leave after the expiry date", () => {
    const account = carriedOver(5);
    account.accrue(January, 2, Now);
    account.reserve(2);
    account.take(7, 2, "2026-04-06", rules(), Now);
    expect(account.expireCarryOver("2026-03-31", rules(), Now)).toBe(5);
  });

  it("does not count leave that was cancelled", () => {
    const account = carriedOver(5);
    account.accrue(January, 2, Now);
    account.reserve(2);
    account.take(7, 2, "2026-02-02", rules(), Now);
    account.restoreDays(7, 2, "2026-02-02", Now);
    expect(account.expireCarryOver("2026-03-31", rules(), Now)).toBe(5);
  });

  it("never expires more than the balance", () => {
    const account = LeaveAccount.restore(
      {
        id: 1,
        version: 3,
        employeeId: 1,
        leaveTypeId: 1,
        balance: 1.5,
        pendingDays: 0,
        lastAccruedPeriod: 202512,
        closedThroughYear: 2025,
        carriedOverDays: 5,
        carryOverExpiresOn: "2026-03-31",
      },
      [],
    );
    expect(account.expireCarryOver("2026-03-31", rules(), Now)).toBe(1.5);
    expect(account.balance).toBe(0);
  });

  it("is processed once", () => {
    const account = carriedOver(5);
    account.expireCarryOver("2026-03-31", rules(), Now);
    expect(account.expireCarryOver("2026-04-30", rules(), Now)).toBe(0);
    expect(account.entries.filter((e) => e.kind === "Expired")).toHaveLength(1);
  });

  it("clears the expiry without an entry when the carry-over was used up", () => {
    const account = carriedOver(2);
    account.accrue(January, 2, Now);
    account.reserve(2);
    account.take(7, 2, "2026-01-12", rules(), Now);
    expect(account.expireCarryOver("2026-03-31", rules(), Now)).toBe(0);
    expect(account.carryOverExpiresOn).toBeNull();
    expect(account.entries.some((e) => e.kind === "Expired")).toBe(false);
  });

  it("raises low balance when the expiry takes the balance below the threshold", () => {
    const account = carriedOver(5);
    account.accrue(January, 2, Now);
    account.expireCarryOver("2026-03-31", rules(), Now);
    expect(account.dequeueEvents()).toEqual([expect.objectContaining({ type: "LeaveBalanceLow", balance: 2 })]);
  });
});
