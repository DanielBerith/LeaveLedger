import { LeaveAccount } from "../../../src/domain/accounts/leave-account.js";
import type { DateOnly } from "../../../src/domain/common/dates.js";
import { YearMonth } from "../../../src/domain/common/year-month.js";
import { Employee } from "../../../src/domain/employees/employee.js";
import type { DayBreakdown } from "../../../src/domain/holidays/working-day-calendar.js";
import { AccrualRules, type AccrualSettings } from "../../../src/domain/leave-types/accrual-rules.js";
import { LeaveType } from "../../../src/domain/leave-types/leave-type.js";
import { LeaveRequest, type NewLeaveRequest } from "../../../src/domain/requests/leave-request.js";
import type { LeaveRequestCheckInput } from "../../../src/domain/requests/leave-request-evaluator.js";

export const Now = new Date("2026-03-16T09:00:00Z");
export const Today: DateOnly = "2026-03-16";

export const January = new YearMonth(2026, 1);
export const February = new YearMonth(2026, 2);
export const March = new YearMonth(2026, 3);

/** ANNUAL-like rules: 2 days a month, 5 carry over and expire after 3 months, low below 3. */
export function settings(overrides: Partial<AccrualSettings> = {}): AccrualSettings {
  return { monthlyAccrualRate: 2, carryOverLimit: 5, carryOverExpiryMonths: 3, lowBalanceThreshold: 3, ...overrides };
}

export function rules(overrides: Partial<AccrualSettings> = {}): AccrualRules {
  return AccrualRules.create(settings(overrides));
}

export function employee(id: number, startDate: DateOnly = "2020-01-01", isActive = true): Employee {
  const number = `E${String(id).padStart(3, "0")}`;
  return Employee.restore({
    id,
    version: 1,
    employeeNumber: number,
    displayName: `Employee ${number}`,
    email: `user${id}@example.com`,
    department: "Department A",
    startDate,
    isActive,
  });
}

export function leaveType(id: number, overrides: Partial<AccrualSettings> = {}, isActive = true): LeaveType {
  return LeaveType.restore({ id, version: 1, code: `TYPE${id}`, name: `Leave type ${id}`, rules: settings(overrides), isActive });
}

/** An account that has accrued <days> in December 2025 and closed nothing yet. */
export function accountWith(days: number, employeeId = 1, leaveTypeId = 1): LeaveAccount {
  const account = LeaveAccount.open(employeeId, leaveTypeId);
  if (days > 0) {
    account.accrue(new YearMonth(2025, 12), days, Now);
  }
  return account;
}

/** An account with a closed 2025: <carried> days carried over, expiring at the end of March 2026. */
export function carriedOver(carried: number, limitRules = rules()): LeaveAccount {
  const account = accountWith(carried);
  account.closeYear(2025, limitRules, Now);
  account.dequeueEvents();
  return account;
}

export function newRequest(overrides: Partial<NewLeaveRequest> = {}): NewLeaveRequest {
  return { employeeId: 1, leaveTypeId: 1, startDate: "2026-03-23", endDate: "2026-03-24", workingDays: 2, reason: "Holiday", ...overrides };
}

/** A submitted request that has been saved as id 12, with its submitted event taken. */
export function submitted(overrides: Partial<NewLeaveRequest> = {}): LeaveRequest {
  const request = LeaveRequest.submit(newRequest(overrides), "employee1", Now);
  request.assignId(12);
  request.dequeueEvents();
  return request;
}

export function days(workingDays: number, weekendDays = 0, holidays: DayBreakdown["holidays"] = []): DayBreakdown {
  return { calendarDays: workingDays + weekendDays + holidays.length, workingDays, weekendDays, holidays };
}

export function checkInput(overrides: Partial<LeaveRequestCheckInput> = {}): LeaveRequestCheckInput {
  return {
    employeeIsActive: true,
    employeeStartDate: "2020-01-01",
    leaveTypeIsActive: true,
    leaveTypeCode: "ANNUAL",
    startDate: "2026-03-23",
    endDate: "2026-03-24",
    days: days(2),
    available: 10,
    otherRequests: [],
    ...overrides,
  };
}

export function caught(act: () => unknown): Error {
  try {
    act();
  } catch (error) {
    return error as Error;
  }
  throw new Error("Expected an error, but none was thrown.");
}
