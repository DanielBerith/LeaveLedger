import { describe, expect, it } from "vitest";
import type { z } from "zod";
import { accrualRunQuery, runAccrualRequest, yearAndMonthTogether } from "../../../src/application/accruals/accrual-service.js";
import { auditQuery } from "../../../src/application/audit/audit-service.js";
import { balanceQuery, ledgerQuery } from "../../../src/application/balances/balance-service.js";
import { RequestValidationError } from "../../../src/application/common/errors.js";
import { parse, type CrossCheck } from "../../../src/application/common/validation.js";
import { createEmployeeRequest, employeeQuery, updateEmployeeRequest } from "../../../src/application/employees/employee-service.js";
import { holidayQuery, holidayRequest, workingDaysQuery } from "../../../src/application/holidays/holiday-service.js";
import {
  createLeaveTypeRequest,
  expiryNeedsLimit,
  leaveTypeQuery,
  updateLeaveTypeRequest,
} from "../../../src/application/leave-types/leave-type-service.js";
import {
  approveLeaveRequest,
  cancelLeaveRequest,
  leaveQuoteQuery,
  leaveRequestQuery,
  rejectLeaveRequest,
  submitLeaveRequest,
} from "../../../src/application/requests/leave-request-contracts.js";

function errorsOf(schema: z.ZodType, input: unknown, crossCheck?: CrossCheck): Record<string, string[]> {
  try {
    parse(schema, input, crossCheck);
    return {};
  } catch (error) {
    expect(error).toBeInstanceOf(RequestValidationError);
    return (error as RequestValidationError).errors;
  }
}

describe("employee requests", () => {
  const create = createEmployeeRequest("2027-03-17");
  const valid = { employeeNumber: "E-010", displayName: "Employee 010", email: "user10@example.com", department: "Department A", startDate: "2026-03-01" };

  it("accept a complete request", () => {
    expect(parse(create, valid)).toEqual(valid);
  });

  it("report every missing field", () => {
    expect(errorsOf(create, {})).toEqual({
      employeeNumber: ["Required."],
      displayName: ["Required."],
      email: ["Required."],
      department: ["Required."],
      startDate: ["Required."],
    });
  });

  it("allow letters, digits and dashes in the employee number", () => {
    expect(errorsOf(create, { ...valid, employeeNumber: "E 010" })).toEqual({ employeeNumber: ["Can only contain letters, digits and dashes."] });
    expect(errorsOf(create, { ...valid, employeeNumber: "x".repeat(21) })).toEqual({ employeeNumber: ["Must be at most 20 characters."] });
  });

  it("need a plain email address", () => {
    expect(errorsOf(create, { ...valid, email: "user10" })).toEqual({ email: ["Must be a valid email address."] });
    expect(errorsOf(create, { ...valid, email: "User 10 <user10@example.com>" })).toEqual({ email: ["Must be a valid email address."] });
  });

  it("refuse a start date too far ahead or outside the supported years", () => {
    expect(errorsOf(create, { ...valid, startDate: "2027-03-18" })).toEqual({ startDate: ["Must be on or before 2027-03-17."] });
    expect(errorsOf(create, { ...valid, startDate: "2027-03-17" })).toEqual({});
    expect(errorsOf(create, { ...valid, startDate: "1999-12-31" })).toEqual({ startDate: ["Must be between 2000-01-01 and 2100-12-31."] });
    expect(errorsOf(create, { ...valid, startDate: "2026-02-30" })).toEqual({ startDate: ["Must be a date in the form yyyy-mm-dd."] });
  });

  it("check name, email and department on update", () => {
    expect(errorsOf(updateEmployeeRequest, { displayName: " ", email: "x", department: "y".repeat(101) })).toEqual({
      displayName: ["Required."],
      email: ["Must be a valid email address."],
      department: ["Must be at most 100 characters."],
    });
  });

  it("check the start date range and paging of the list", () => {
    expect(errorsOf(employeeQuery, { startedFrom: "2026-03-01", startedTo: "2026-02-01", pageSize: "500" })).toEqual({
      startedTo: ["Must be on or after startedFrom."],
      pageSize: ["Must be between 1 and 100."],
    });
    expect(parse(employeeQuery, { isActive: "false", department: " Department A " })).toEqual({ isActive: false, department: "Department A" });
  });
});

describe("leave type requests", () => {
  const valid = { code: "ANNUAL", name: "Annual leave", monthlyAccrualRate: 1.75, carryOverLimit: 5, carryOverExpiryMonths: 3, lowBalanceThreshold: 3 };

  it("accept a complete request, with the optional rules left out", () => {
    expect(parse(createLeaveTypeRequest, valid, expiryNeedsLimit)).toEqual(valid);
    expect(parse(createLeaveTypeRequest, { code: "SICK", name: "Sick leave", monthlyAccrualRate: 1 })).toEqual({
      code: "SICK",
      name: "Sick leave",
      monthlyAccrualRate: 1,
      carryOverLimit: null,
      carryOverExpiryMonths: null,
      lowBalanceThreshold: null,
    });
  });

  it("need a code, a name and a rate", () => {
    expect(errorsOf(createLeaveTypeRequest, {})).toEqual({ code: ["Required."], name: ["Required."], monthlyAccrualRate: ["Required."] });
  });

  it("enforce the code pattern", () => {
    const message = "Must be at least 2 characters: letters, digits, dashes or underscores.";
    expect(errorsOf(createLeaveTypeRequest, { ...valid, code: "A" })).toEqual({ code: [message] });
    expect(errorsOf(createLeaveTypeRequest, { ...valid, code: "PAID LEAVE" })).toEqual({ code: [message] });
    expect(errorsOf(createLeaveTypeRequest, { ...valid, code: "paid_leave-2" })).toEqual({});
  });

  it("check the rate", () => {
    expect(errorsOf(createLeaveTypeRequest, { ...valid, monthlyAccrualRate: 0 })).toEqual({ monthlyAccrualRate: ["Must be greater than 0."] });
    expect(errorsOf(createLeaveTypeRequest, { ...valid, monthlyAccrualRate: 10.5 })).toEqual({ monthlyAccrualRate: ["Must be at most 10."] });
    expect(errorsOf(createLeaveTypeRequest, { ...valid, monthlyAccrualRate: 1.755 })).toEqual({ monthlyAccrualRate: ["Can have at most 2 decimals."] });
    expect(errorsOf(createLeaveTypeRequest, { ...valid, monthlyAccrualRate: "2" })).toEqual({ monthlyAccrualRate: ["Must be a number."] });
  });

  it("allow a zero limit and threshold but nothing negative", () => {
    expect(errorsOf(createLeaveTypeRequest, { ...valid, carryOverLimit: 0, carryOverExpiryMonths: null, lowBalanceThreshold: 0 })).toEqual({});
    expect(errorsOf(createLeaveTypeRequest, { ...valid, carryOverLimit: -1, lowBalanceThreshold: 367 })).toEqual({
      carryOverLimit: ["Must be at least 0."],
      lowBalanceThreshold: ["Must be at most 366."],
    });
  });

  it("limit the expiry to 1 to 12 whole months", () => {
    expect(errorsOf(createLeaveTypeRequest, { ...valid, carryOverExpiryMonths: 13 })).toEqual({ carryOverExpiryMonths: ["Must be between 1 and 12."] });
    expect(errorsOf(createLeaveTypeRequest, { ...valid, carryOverExpiryMonths: 1.5 })).toEqual({ carryOverExpiryMonths: ["Must be a whole number."] });
  });

  it("need a limit above zero for an expiry, even when other fields are wrong", () => {
    expect(errorsOf(createLeaveTypeRequest, { ...valid, carryOverLimit: 0 }, expiryNeedsLimit)).toEqual({
      carryOverExpiryMonths: ["Needs a carry-over limit above zero."],
    });
    expect(errorsOf(createLeaveTypeRequest, { ...valid, code: 5, carryOverLimit: 0 }, expiryNeedsLimit)).toEqual({
      code: ["Must be text."],
      carryOverExpiryMonths: ["Needs a carry-over limit above zero."],
    });
  });

  it("use the same rules on update, without a code", () => {
    const { code: _code, ...update } = valid;
    expect(parse(updateLeaveTypeRequest, { ...update, code: "IGNORED" })).toEqual(update);
    expect(errorsOf(updateLeaveTypeRequest, { name: " ", monthlyAccrualRate: 0 })).toEqual({
      name: ["Required."],
      monthlyAccrualRate: ["Must be greater than 0."],
    });
    expect(errorsOf(leaveTypeQuery, { search: "x".repeat(101), isActive: "maybe" })).toEqual({
      search: ["Must be at most 100 characters."],
      isActive: ["Must be true or false."],
    });
  });
});

describe("holiday requests", () => {
  it("need a date and a name", () => {
    expect(errorsOf(holidayRequest, {})).toEqual({ date: ["Required."], name: ["Required."] });
    expect(errorsOf(holidayRequest, { date: "2026-04-08", name: "x".repeat(101) })).toEqual({ name: ["Must be at most 100 characters."] });
    expect(parse(holidayRequest, { date: "2026-04-08", name: " Company Day " })).toEqual({ date: "2026-04-08", name: "Company Day" });
  });

  it("check the year and range of the list", () => {
    expect(errorsOf(holidayQuery, { year: "1999", from: "2026-05-01", to: "2026-04-01" })).toEqual({
      year: ["Must be between 2000 and 2100."],
      to: ["Must be on or after from."],
    });
  });

  it("need both dates for working days", () => {
    expect(errorsOf(workingDaysQuery, {})).toEqual({ from: ["Required."], to: ["Required."] });
    expect(errorsOf(workingDaysQuery, { from: "2026-04-01", to: "2026-03-01" })).toEqual({ to: ["Must be on or after from."] });
  });

  it("limit working days to 366 days", () => {
    expect(errorsOf(workingDaysQuery, { from: "2026-01-01", to: "2027-01-01" })).toEqual({});
    expect(errorsOf(workingDaysQuery, { from: "2026-01-01", to: "2027-01-02" })).toEqual({ to: ["The range can cover at most 366 days."] });
  });
});

describe("leave requests", () => {
  const valid = { employeeId: 1, leaveTypeId: 2, startDate: "2026-03-23", endDate: "2026-03-24", reason: "Holiday" };

  it("accept a complete request", () => {
    expect(parse(submitLeaveRequest, valid)).toEqual(valid);
    expect(parse(submitLeaveRequest, { ...valid, reason: " " }).reason).toBeNull();
  });

  it("need the employee, leave type and dates", () => {
    expect(errorsOf(submitLeaveRequest, { employeeId: 0 })).toEqual({
      employeeId: ["Must be a positive number."],
      leaveTypeId: ["Required."],
      startDate: ["Required."],
      endDate: ["Required."],
    });
  });

  it("refuse an end before the start", () => {
    expect(errorsOf(submitLeaveRequest, { ...valid, endDate: "2026-03-22" })).toEqual({ endDate: ["Must be on or after startDate."] });
  });

  it("cover at most 366 days", () => {
    expect(errorsOf(submitLeaveRequest, { ...valid, endDate: "2027-03-24" })).toEqual({ endDate: ["The range can cover at most 366 days."] });
  });

  it("limit the reason", () => {
    expect(errorsOf(submitLeaveRequest, { ...valid, reason: "x".repeat(501) })).toEqual({ reason: ["Must be at most 500 characters."] });
  });

  it("use the same checks for a quote, read from the query string", () => {
    expect(parse(leaveQuoteQuery, { employeeId: "1", leaveTypeId: "2", startDate: "2026-03-23", endDate: "2026-03-24" })).toEqual({
      employeeId: 1,
      leaveTypeId: 2,
      startDate: "2026-03-23",
      endDate: "2026-03-24",
    });
    expect(errorsOf(leaveQuoteQuery, {})).toEqual({
      employeeId: ["Required."],
      leaveTypeId: ["Required."],
      startDate: ["Required."],
      endDate: ["Required."],
    });
    expect(errorsOf(leaveQuoteQuery, { employeeId: "0", leaveTypeId: "2", startDate: "2026-03-23", endDate: "2026-03-20" })).toEqual({
      employeeId: ["Must be a positive number."],
      endDate: ["Must be on or after startDate."],
    });
  });

  it("need a reason to reject and limit comments", () => {
    expect(errorsOf(rejectLeaveRequest, {})).toEqual({ reason: ["Required."] });
    expect(errorsOf(approveLeaveRequest, { comment: "x".repeat(501) })).toEqual({ comment: ["Must be at most 500 characters."] });
    expect(parse(approveLeaveRequest, undefined)).toEqual({ comment: null });
    expect(parse(cancelLeaveRequest, { reason: " Plans changed " })).toEqual({ reason: "Plans changed" });
  });

  it("check the ids, status, dates and paging of the list", () => {
    expect(errorsOf(leaveRequestQuery, { employeeId: "-1", leaveTypeId: "1.5", status: "Pending", from: "2026-04-01", to: "2026-03-01", page: "0" })).toEqual({
      employeeId: ["Must be a positive number."],
      leaveTypeId: ["Must be a whole number."],
      status: ["Must be one of: Submitted, Approved, Rejected, Cancelled."],
      page: ["Must be between 1 and 100000."],
    });
    expect(parse(leaveRequestQuery, { status: "approved" })).toEqual({ status: "Approved" });
  });
});

describe("balance and ledger queries", () => {
  it("limit the year", () => {
    expect(errorsOf(balanceQuery, { year: "2101" })).toEqual({ year: ["Must be between 2000 and 2100."] });
    expect(parse(balanceQuery, { year: "2025" })).toEqual({ year: 2025 });
  });

  it("check the ledger filters", () => {
    expect(errorsOf(ledgerQuery, { leaveTypeId: "0", kind: "Bonus", from: "2026-02-01", to: "2026-01-01" })).toEqual({
      leaveTypeId: ["Must be a positive number."],
      kind: ["Must be one of: Accrual, Taken, Restored, Forfeited, Expired."],
    });
    expect(errorsOf(ledgerQuery, { from: "2026-02-01", to: "2026-01-01" })).toEqual({ to: ["Must be on or after from."] });
  });
});

describe("accrual requests", () => {
  it("take a year and a month together, or neither", () => {
    expect(parse(runAccrualRequest, undefined, yearAndMonthTogether)).toEqual({});
    expect(parse(runAccrualRequest, { year: 2026, month: 2 }, yearAndMonthTogether)).toEqual({ year: 2026, month: 2 });
    expect(errorsOf(runAccrualRequest, { month: 2 }, yearAndMonthTogether)).toEqual({ year: ["Required when month is given."] });
    expect(errorsOf(runAccrualRequest, { year: 2026, month: null }, yearAndMonthTogether)).toEqual({ month: ["Required when year is given."] });
  });

  it("check the ranges", () => {
    expect(errorsOf(runAccrualRequest, { year: 1999, month: 13 }, yearAndMonthTogether)).toEqual({
      year: ["Must be between 2000 and 2100."],
      month: ["Must be between 1 and 12."],
    });
  });

  it("check the year, trigger and paging of the list", () => {
    expect(errorsOf(accrualRunQuery, { year: "20x6", trigger: "Nightly", pageSize: "0" })).toEqual({
      year: ["Must be a number."],
      trigger: ["Must be one of: Manual, Scheduled."],
      pageSize: ["Must be between 1 and 100."],
    });
    expect(parse(accrualRunQuery, { trigger: "scheduled" })).toEqual({ trigger: "Scheduled" });
  });
});

describe("audit query", () => {
  it("checks its date range and paging", () => {
    expect(errorsOf(auditQuery, { from: "2026-03-16", to: "2026-03-01", page: "0" })).toEqual({
      to: ["Must be on or after from."],
      page: ["Must be between 1 and 100000."],
    });
    expect(errorsOf(auditQuery, { action: "Moved" })).toEqual({ action: ["Must be one of: Created, Updated, Deleted."] });
  });
});
