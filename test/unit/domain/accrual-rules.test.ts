import { describe, expect, it } from "vitest";
import { YearMonth } from "../../../src/domain/common/year-month.js";
import { BusinessRuleError } from "../../../src/domain/common/errors.js";
import { AccrualRules } from "../../../src/domain/leave-types/accrual-rules.js";
import { caught, February, March, rules, settings } from "../support/builders.js";

describe("accrual settings", () => {
  it("are kept as given", () => {
    expect(rules().toSettings()).toEqual(settings());
    expect(rules({ carryOverLimit: null, carryOverExpiryMonths: null, lowBalanceThreshold: null }).toSettings()).toEqual({
      monthlyAccrualRate: 2,
      carryOverLimit: null,
      carryOverExpiryMonths: null,
      lowBalanceThreshold: null,
    });
  });

  it.each([
    [{ monthlyAccrualRate: 0 }, "The monthly accrual rate must be greater than zero and at most 10 days."],
    [{ monthlyAccrualRate: -1 }, "The monthly accrual rate must be greater than zero and at most 10 days."],
    [{ monthlyAccrualRate: 10.01 }, "The monthly accrual rate must be greater than zero and at most 10 days."],
    [{ monthlyAccrualRate: Number.NaN }, "The monthly accrual rate must be greater than zero and at most 10 days."],
    [{ monthlyAccrualRate: 1.755 }, "The monthly accrual rate can have at most 2 decimals."],
    [{ carryOverLimit: -1 }, "The carry-over limit must be between 0 and 366 days."],
    [{ carryOverLimit: 367 }, "The carry-over limit must be between 0 and 366 days."],
    [{ carryOverLimit: 2.501 }, "The carry-over limit can have at most 2 decimals."],
    [{ carryOverExpiryMonths: 0 }, "Carried-over days must expire after 1 to 12 months."],
    [{ carryOverExpiryMonths: 13 }, "Carried-over days must expire after 1 to 12 months."],
    [{ carryOverExpiryMonths: 2.5 }, "Carried-over days must expire after 1 to 12 months."],
    [{ carryOverLimit: 0, carryOverExpiryMonths: 3 }, "An expiry period needs a carry-over limit above zero, because nothing carries over."],
    [{ lowBalanceThreshold: -0.5 }, "The low balance threshold must be between 0 and 366 days."],
    [{ lowBalanceThreshold: 400 }, "The low balance threshold must be between 0 and 366 days."],
    [{ lowBalanceThreshold: 0.125 }, "The low balance threshold can have at most 2 decimals."],
  ])("refuse %o", (overrides, message) => {
    const error = caught(() => rules(overrides));
    expect(error).toBeInstanceOf(BusinessRuleError);
    expect(error.message).toBe(message);
    expect((error as BusinessRuleError).code).toBe("invalid_leave_type");
  });

  it("accept the bounds", () => {
    expect(() => rules({ monthlyAccrualRate: 10, carryOverLimit: 366, lowBalanceThreshold: 0 })).not.toThrow();
    expect(() => rules({ monthlyAccrualRate: 0.01, carryOverLimit: 0, carryOverExpiryMonths: null, lowBalanceThreshold: 366 })).not.toThrow();
    expect(() => rules({ carryOverLimit: null, carryOverExpiryMonths: 12 })).not.toThrow();
  });
});

describe("monthly accrual", () => {
  const annual = rules({ monthlyAccrualRate: 1.75 });

  it("gives the full rate to employees who started before or on the first of the month", () => {
    expect(annual.accrualFor(March, "2020-06-15")).toBe(1.75);
    expect(annual.accrualFor(March, "2026-03-01")).toBe(1.75);
  });

  it("gives a share by calendar days to employees who started during the month", () => {
    // 17 of 31 days: 1.75 * 17 / 31 = 0.9597
    expect(annual.accrualFor(new YearMonth(2025, 12), "2025-12-15")).toBe(0.96);
    expect(annual.accrualFor(March, "2026-03-31")).toBe(0.06);
  });

  it("uses the length of the month for the share", () => {
    // 14 of 28 days in February, 14 of 30 in April.
    expect(rules().accrualFor(February, "2026-02-15")).toBe(1);
    expect(rules().accrualFor(new YearMonth(2026, 4), "2026-04-17")).toBe(0.93);
  });

  it("gives nothing to employees who start after the month", () => {
    expect(annual.accrualFor(March, "2026-04-01")).toBe(0);
  });
});

describe("carry-over at the end of the year", () => {
  it("carries a balance within the limit in full, expiring in the next year", () => {
    expect(rules().carryOver(2025, 4.5)).toEqual({ carried: 4.5, forfeited: 0, expiresOn: "2026-03-31" });
  });

  it("forfeits the days above the limit", () => {
    expect(rules().carryOver(2025, 21)).toEqual({ carried: 5, forfeited: 16, expiresOn: "2026-03-31" });
    expect(rules({ carryOverLimit: 5.25 }).carryOver(2025, 6.1)).toEqual({ carried: 5.25, forfeited: 0.85, expiresOn: "2026-03-31" });
  });

  it("carries everything without a limit, and never expires without an expiry period", () => {
    expect(rules({ carryOverLimit: null, carryOverExpiryMonths: null }).carryOver(2025, 30)).toEqual({ carried: 30, forfeited: 0, expiresOn: null });
  });

  it("forfeits everything with a zero limit", () => {
    expect(rules({ carryOverLimit: 0, carryOverExpiryMonths: null }).carryOver(2025, 6)).toEqual({ carried: 0, forfeited: 6, expiresOn: null });
  });

  it("carries nothing from an empty or negative balance", () => {
    expect(rules().carryOver(2025, 0)).toEqual({ carried: 0, forfeited: 0, expiresOn: null });
    expect(rules().carryOver(2025, -2)).toEqual({ carried: 0, forfeited: 0, expiresOn: null });
  });

  it("sets the expiry to the end of the month in the next year", () => {
    expect(rules({ carryOverExpiryMonths: 2 }).carryOver(2027, 3).expiresOn).toBe("2028-02-29");
    expect(rules({ carryOverExpiryMonths: 12 }).carryOver(2025, 3).expiresOn).toBe("2026-12-31");
  });
});

describe("expiring days", () => {
  it.each([
    [5, 0, 10, 5],
    [5, 2, 10, 3],
    [5, 7, 10, 0],
    [5, -1, 10, 5],
    [5, 1, 2.5, 2.5],
    [5, 0, 0, 0],
  ])("of %d carried, %d used, balance %d, are %d", (carried, used, balance, expected) => {
    expect(AccrualRules.expiringDays(carried, used, balance)).toBe(expected);
  });
});

describe("low balance", () => {
  it("is below the threshold, not at it", () => {
    expect(rules().isLow(2.99)).toBe(true);
    expect(rules().isLow(3)).toBe(false);
    expect(rules({ lowBalanceThreshold: null }).isLow(-5)).toBe(false);
  });
});
