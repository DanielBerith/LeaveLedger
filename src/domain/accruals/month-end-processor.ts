import { LeaveAccount } from "../accounts/leave-account.js";
import { LeaveDays } from "../common/leave-days.js";
import type { YearMonth } from "../common/year-month.js";
import type { Employee } from "../employees/employee.js";
import type { AccrualRules } from "../leave-types/accrual-rules.js";
import type { LeaveType } from "../leave-types/leave-type.js";

export const AccrualDecisions = ["Accrue", "AlreadyAccrued", "NotStarted", "EmployeeInactive", "PreviousYearOpen"] as const;
export type AccrualDecision = (typeof AccrualDecisions)[number];

export interface PlannedAccrual {
  employeeId: number;
  leaveTypeId: number;
  decision: AccrualDecision;
  days: number;
}

export class MonthEndResult {
  readonly month: YearMonth;
  readonly plan: readonly PlannedAccrual[];
  readonly newAccounts: readonly LeaveAccount[];
  readonly accountsClosed: number;
  readonly daysForfeited: number;
  readonly carryOversExpired: number;
  readonly daysExpired: number;

  constructor(values: Omit<MonthEndResult, "accrued" | "daysAccrued" | "count">) {
    this.month = values.month;
    this.plan = values.plan;
    this.newAccounts = values.newAccounts;
    this.accountsClosed = values.accountsClosed;
    this.daysForfeited = values.daysForfeited;
    this.carryOversExpired = values.carryOversExpired;
    this.daysExpired = values.daysExpired;
  }

  get accrued(): number {
    return this.count("Accrue");
  }

  get daysAccrued(): number {
    return this.plan.filter((p) => p.decision === "Accrue").reduce((total, p) => LeaveDays.round(total + p.days), 0);
  }

  count(decision: AccrualDecision): number {
    return this.plan.filter((p) => p.decision === decision).length;
  }
}

const keyOf = (employeeId: number, leaveTypeId: number) => `${employeeId}:${leaveTypeId}`;

function decide(month: YearMonth, employee: Employee, account: LeaveAccount | undefined, days: number): AccrualDecision {
  if (!employee.isActive) {
    return "EmployeeInactive";
  }
  if (days <= 0) {
    return "NotStarted";
  }
  if (account === undefined) {
    return "Accrue";
  }
  if (account.hasAccrued(month) || account.isYearClosed(month.year)) {
    return "AlreadyAccrued";
  }
  return account.hasOpenYearBefore(month) ? "PreviousYearOpen" : "Accrue";
}

/** Accrual, carry-over after December and expiry of carried-over days. */
export class MonthEndProcessor {
  plan(month: YearMonth, employees: readonly Employee[], leaveTypes: readonly LeaveType[], accounts: readonly LeaveAccount[]): PlannedAccrual[] {
    const byKey = new Map(accounts.map((a) => [keyOf(a.employeeId, a.leaveTypeId), a]));
    const plan: PlannedAccrual[] = [];
    for (const employee of [...employees].sort((a, b) => a.id - b.id)) {
      for (const leaveType of leaveTypes.filter((t) => t.isActive).sort((a, b) => a.id - b.id)) {
        const account = byKey.get(keyOf(employee.id, leaveType.id));
        const days = leaveType.rules.accrualFor(month, employee.startDate);
        const decision = decide(month, employee, account, days);
        plan.push({ employeeId: employee.id, leaveTypeId: leaveType.id, decision, days: decision === "Accrue" ? days : 0 });
      }
    }
    return plan;
  }

  /** Applies the month end to <accounts>. Accounts opened on the way are added to it and listed in the result. */
  process(month: YearMonth, employees: readonly Employee[], leaveTypes: readonly LeaveType[], accounts: LeaveAccount[], now: Date): MonthEndResult {
    const plan = this.plan(month, employees, leaveTypes, accounts);
    const byKey = new Map(accounts.map((a) => [keyOf(a.employeeId, a.leaveTypeId), a]));
    const newAccounts: LeaveAccount[] = [];
    for (const item of plan.filter((p) => p.decision === "Accrue")) {
      const key = keyOf(item.employeeId, item.leaveTypeId);
      let account = byKey.get(key);
      if (account === undefined) {
        account = LeaveAccount.open(item.employeeId, item.leaveTypeId);
        byKey.set(key, account);
        accounts.push(account);
        newAccounts.push(account);
      }
      account.accrue(month, item.days, now);
    }

    const rulesByType = new Map<number, AccrualRules>(leaveTypes.map((t) => [t.id, t.rules]));
    let accountsClosed = 0;
    let daysForfeited = 0;
    if (month.month === 12) {
      for (const account of accounts) {
        const rules = rulesByType.get(account.leaveTypeId);
        if (rules && account.canCloseYear(month.year)) {
          daysForfeited = LeaveDays.round(daysForfeited + account.closeYear(month.year, rules, now).forfeited);
          accountsClosed++;
        }
      }
    }

    let carryOversExpired = 0;
    let daysExpired = 0;
    for (const account of accounts) {
      const rules = rulesByType.get(account.leaveTypeId);
      const expiresOn = account.carryOverExpiresOn;
      if (rules && expiresOn !== null && expiresOn <= month.lastDay) {
        const expired = account.expireCarryOver(month.lastDay, rules, now);
        if (expired > 0) {
          carryOversExpired++;
          daysExpired = LeaveDays.round(daysExpired + expired);
        }
      }
    }
    return new MonthEndResult({ month, plan, newAccounts, accountsClosed, daysForfeited, carryOversExpired, daysExpired });
  }
}
