import { describe, expect, it } from "vitest";
import { LeaveAccount } from "../../../src/domain/accounts/leave-account.js";
import { AccrualRun } from "../../../src/domain/accruals/accrual-run.js";
import { AccrualSchedule } from "../../../src/domain/accruals/accrual-schedule.js";
import { MonthEndProcessor } from "../../../src/domain/accruals/month-end-processor.js";
import { YearMonth } from "../../../src/domain/common/year-month.js";
import { employee, February, leaveType, March, Now } from "../support/builders.js";

const processor = new MonthEndProcessor();
const december = new YearMonth(2025, 12);
const january = new YearMonth(2026, 1);

function accountOf(accounts: LeaveAccount[], employeeId: number, leaveTypeId: number): LeaveAccount | undefined {
  return accounts.find((a) => a.employeeId === employeeId && a.leaveTypeId === leaveTypeId);
}

describe("month-end plan", () => {
  it("accrues every active leave type for every active employee", () => {
    const plan = processor.plan(March, [employee(1), employee(2)], [leaveType(1), leaveType(2, { monthlyAccrualRate: 1 })], []);
    expect(plan).toEqual([
      { employeeId: 1, leaveTypeId: 1, decision: "Accrue", days: 2 },
      { employeeId: 1, leaveTypeId: 2, decision: "Accrue", days: 1 },
      { employeeId: 2, leaveTypeId: 1, decision: "Accrue", days: 2 },
      { employeeId: 2, leaveTypeId: 2, decision: "Accrue", days: 1 },
    ]);
  });

  it("leaves out inactive leave types", () => {
    const plan = processor.plan(March, [employee(1)], [leaveType(1), leaveType(2, {}, false)], []);
    expect(plan.map((p) => p.leaveTypeId)).toEqual([1]);
  });

  it("skips inactive employees and those who start later", () => {
    const plan = processor.plan(March, [employee(1, "2020-01-01", false), employee(2, "2026-04-01")], [leaveType(1)], []);
    expect(plan.map((p) => [p.decision, p.days])).toEqual([
      ["EmployeeInactive", 0],
      ["NotStarted", 0],
    ]);
  });

  it("gives a share to employees who start during the month", () => {
    const [item] = processor.plan(February, [employee(1, "2026-02-15")], [leaveType(1)], []);
    expect(item).toEqual({ employeeId: 1, leaveTypeId: 1, decision: "Accrue", days: 1 });
  });

  it("lists employees and leave types in id order", () => {
    const plan = processor.plan(March, [employee(3), employee(1)], [leaveType(5), leaveType(2)], []);
    expect(plan.map((p) => `${p.employeeId}/${p.leaveTypeId}`)).toEqual(["1/2", "1/5", "3/2", "3/5"]);
  });
});

describe("month-end processing", () => {
  it("opens accounts on the way and accrues them", () => {
    const accounts: LeaveAccount[] = [];
    const result = processor.process(March, [employee(1)], [leaveType(1)], accounts, Now);

    expect(accounts).toHaveLength(1);
    expect(result.newAccounts).toEqual(accounts);
    expect(accounts[0]?.balance).toBe(2);
    expect([result.accrued, result.daysAccrued]).toEqual([1, 2]);
  });

  it("accrues nothing twice when a month is run again", () => {
    const accounts: LeaveAccount[] = [];
    processor.process(March, [employee(1)], [leaveType(1)], accounts, Now);
    const again = processor.process(March, [employee(1)], [leaveType(1)], accounts, Now);

    expect(again.accrued).toBe(0);
    expect(again.count("AlreadyAccrued")).toBe(1);
    expect(again.newAccounts).toEqual([]);
    expect(accounts[0]?.balance).toBe(2);
  });

  it("picks up employees added since the last run", () => {
    const accounts: LeaveAccount[] = [];
    processor.process(March, [employee(1)], [leaveType(1)], accounts, Now);
    const again = processor.process(March, [employee(1), employee(2)], [leaveType(1)], accounts, Now);

    expect(again.accrued).toBe(1);
    expect(again.newAccounts.map((a) => a.employeeId)).toEqual([2]);
  });

  it("waits for the previous year to close before accruing a new one", () => {
    const accounts = [LeaveAccount.open(1, 1)];
    accounts[0]?.accrue(new YearMonth(2025, 11), 2, Now);
    const result = processor.process(january, [employee(1)], [leaveType(1)], accounts, Now);

    expect(result.count("PreviousYearOpen")).toBe(1);
    expect(accounts[0]?.balance).toBe(2);
  });

  it("accrues December and then closes the year", () => {
    const accounts = [LeaveAccount.open(1, 1)];
    accounts[0]?.accrue(new YearMonth(2025, 11), 20, Now);
    const result = processor.process(december, [employee(1)], [leaveType(1)], accounts, Now);

    expect(result.accrued).toBe(1);
    expect([result.accountsClosed, result.daysForfeited]).toEqual([1, 17]);
    expect(accounts[0]?.entries.map((e) => [e.kind, e.days])).toEqual([
      ["Accrual", 20],
      ["Accrual", 2],
      ["Forfeited", -17],
    ]);
    expect(accounts[0]?.closedThroughYear).toBe(2025);
  });

  it("still closes the accounts of inactive employees and leave types", () => {
    const accounts = [LeaveAccount.open(1, 1), LeaveAccount.open(2, 2)];
    accounts[0]?.accrue(new YearMonth(2025, 11), 8, Now);
    accounts[1]?.accrue(new YearMonth(2025, 11), 8, Now);
    const result = processor.process(december, [employee(1), employee(2, "2020-01-01", false)], [leaveType(1), leaveType(2, {}, false)], accounts, Now);

    expect(result.accountsClosed).toBe(2);
    expect(accounts.map((a) => a.balance)).toEqual([5, 5]);
  });

  it("closes nothing in other months, and nothing twice in December", () => {
    const accounts = [LeaveAccount.open(1, 1)];
    expect(processor.process(new YearMonth(2025, 11), [employee(1)], [leaveType(1)], accounts, Now).accountsClosed).toBe(0);
    expect(processor.process(december, [employee(1)], [leaveType(1)], accounts, Now).accountsClosed).toBe(1);
    expect(processor.process(december, [employee(1)], [leaveType(1)], accounts, Now).accountsClosed).toBe(0);
  });

  it("expires carried-over days in the month of their expiry date", () => {
    const accounts: LeaveAccount[] = [];
    processor.process(december, [employee(1)], [leaveType(1)], accounts, Now);
    processor.process(january, [employee(1)], [leaveType(1)], accounts, Now);
    expect(processor.process(February, [employee(1)], [leaveType(1)], accounts, Now).carryOversExpired).toBe(0);

    const march = processor.process(March, [employee(1)], [leaveType(1)], accounts, Now);
    expect([march.carryOversExpired, march.daysExpired]).toEqual([1, 2]);
    expect(accountOf(accounts, 1, 1)?.balance).toBe(6);
  });

  it("catches up a missed expiry in a later month", () => {
    const accounts: LeaveAccount[] = [];
    processor.process(december, [employee(1)], [leaveType(1)], accounts, Now);
    const april = processor.process(new YearMonth(2026, 4), [employee(1)], [leaveType(1)], accounts, Now);
    expect(april.daysExpired).toBe(2);
    expect(april.count("PreviousYearOpen")).toBe(0);
  });
});

describe("accrual schedule", () => {
  it("lets a month run once it has ended", () => {
    expect(AccrualSchedule.hasEnded(February, "2026-03-01")).toBe(true);
    expect(AccrualSchedule.hasEnded(February, "2026-02-28")).toBe(false);
  });

  it("is due for the previous month only without earlier runs", () => {
    expect(AccrualSchedule.dueMonths("2026-03-16", null).map(String)).toEqual(["2026-02"]);
  });

  it("has nothing due once the previous month has run", () => {
    expect(AccrualSchedule.dueMonths("2026-03-16", February)).toEqual([]);
    expect(AccrualSchedule.dueMonths("2026-03-16", March)).toEqual([]);
  });

  it("catches up missed months oldest first", () => {
    expect(AccrualSchedule.dueMonths("2026-03-01", new YearMonth(2025, 11)).map(String)).toEqual(["2025-12", "2026-01", "2026-02"]);
  });

  it("catches up at most twelve months", () => {
    const due = AccrualSchedule.dueMonths("2026-03-16", new YearMonth(2023, 1));
    expect(due).toHaveLength(12);
    expect([String(due[0]), String(due.at(-1))]).toEqual(["2025-03", "2026-02"]);
  });
});

describe("accrual run record", () => {
  it("counts what the month end did", () => {
    const accounts: LeaveAccount[] = [];
    processor.process(new YearMonth(2025, 11), [employee(1)], [leaveType(1)], accounts, Now);
    const result = processor.process(
      december,
      [employee(1), employee(2, "2026-01-05"), employee(3, "2020-01-01", false)],
      [leaveType(1)],
      accounts,
      Now,
    );
    const run = AccrualRun.record(result, "Scheduled", "system", Now);

    expect([run.period, String(run.month), run.trigger, run.runBy, run.ranAt]).toEqual([202512, "2025-12", "Scheduled", "system", Now]);
    expect(run.counts).toEqual({
      accountsAccrued: 1,
      daysAccrued: 2,
      alreadyAccrued: 0,
      notStarted: 1,
      employeesInactive: 1,
      previousYearOpen: 0,
      accountsClosed: 1,
      daysForfeited: 0,
      carryOversExpired: 0,
      daysExpired: 0,
    });
  });
});
