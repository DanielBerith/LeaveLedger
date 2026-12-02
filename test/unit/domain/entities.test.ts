import { describe, expect, it } from "vitest";
import { BusinessRuleError } from "../../../src/domain/common/errors.js";
import { Employee } from "../../../src/domain/employees/employee.js";
import { PublicHoliday } from "../../../src/domain/holidays/public-holiday.js";
import { LeaveType } from "../../../src/domain/leave-types/leave-type.js";
import { caught, settings } from "../support/builders.js";

function codeOf(act: () => unknown): string {
  const error = caught(act);
  expect(error).toBeInstanceOf(BusinessRuleError);
  return (error as BusinessRuleError).code;
}

describe("employee", () => {
  const create = () => Employee.create(" e-001 ", " Employee 001 ", " User1@Example.com ", " Department A ", "2026-03-01");

  it("is created active with normalised details", () => {
    expect(create()).toMatchObject({
      id: 0,
      isNew: true,
      employeeNumber: "E-001",
      displayName: "Employee 001",
      email: "user1@example.com",
      department: "Department A",
      startDate: "2026-03-01",
      isActive: true,
    });
  });

  it("has started from the start date", () => {
    expect(create().hasStartedBy("2026-02-28")).toBe(false);
    expect(create().hasStartedBy("2026-03-01")).toBe(true);
  });

  it("checks its details", () => {
    expect(caught(() => Employee.create(" ", "Employee 001", "user1@example.com", "Department A", "2026-03-01")).message).toBe(
      "Employee number is required.",
    );
    expect(caught(() => Employee.create("E001", "x".repeat(101), "user1@example.com", "Department A", "2026-03-01")).message).toBe(
      "Display name must be at most 100 characters.",
    );
  });

  it("changes contact details but keeps its number, checking everything first", () => {
    const employee = create();
    employee.updateDetails("Employee 002", "USER2@example.com", "Department B");
    expect([employee.employeeNumber, employee.displayName, employee.email, employee.department]).toEqual([
      "E-001",
      "Employee 002",
      "user2@example.com",
      "Department B",
    ]);
    expect(codeOf(() => employee.updateDetails("Employee 003", "user3@example.com", " "))).toBe("required");
    expect(employee.displayName).toBe("Employee 002");
  });

  it("is deactivated and activated once each", () => {
    const employee = create();
    employee.deactivate();
    expect(employee.isActive).toBe(false);
    expect(caught(() => employee.deactivate()).message).toBe("Employee E-001 is already inactive.");
    expect(codeOf(() => employee.deactivate())).toBe("employee_already_inactive");
    employee.activate();
    expect(codeOf(() => employee.activate())).toBe("employee_already_active");
  });
});

describe("leave type", () => {
  it("is created active with an upper-case code", () => {
    const leaveType = LeaveType.create(" annual ", " Annual leave ", settings());
    expect([leaveType.code, leaveType.name, leaveType.isActive]).toEqual(["ANNUAL", "Annual leave", true]);
    expect(leaveType.rules.toSettings()).toEqual(settings());
  });

  it("refuses invalid rules on create", () => {
    expect(codeOf(() => LeaveType.create("ANNUAL", "Annual leave", settings({ monthlyAccrualRate: 0 })))).toBe("invalid_leave_type");
  });

  it("replaces its name and rules", () => {
    const leaveType = LeaveType.create("ANNUAL", "Annual leave", settings());
    leaveType.update("Annual leave 2", settings({ monthlyAccrualRate: 2.5, carryOverLimit: null }));
    expect(leaveType.name).toBe("Annual leave 2");
    expect(leaveType.rules.monthlyAccrualRate).toBe(2.5);
    expect(leaveType.rules.carryOverLimit).toBeNull();
  });

  it("stays unchanged when an update fails", () => {
    const leaveType = LeaveType.create("ANNUAL", "Annual leave", settings());
    expect(codeOf(() => leaveType.update("Renamed", settings({ carryOverExpiryMonths: 13 })))).toBe("invalid_leave_type");
    expect(codeOf(() => leaveType.update(" ", settings()))).toBe("required");
    expect(leaveType.name).toBe("Annual leave");
    expect(leaveType.rules.toSettings()).toEqual(settings());
  });

  it("is deactivated and activated once each", () => {
    const leaveType = LeaveType.create("LEGACY", "Legacy leave", settings());
    leaveType.deactivate();
    expect(caught(() => leaveType.deactivate()).message).toBe("Leave type LEGACY is already inactive.");
    leaveType.activate();
    expect(codeOf(() => leaveType.activate())).toBe("leave_type_already_active");
  });
});

describe("public holiday", () => {
  it("keeps a trimmed name", () => {
    const holiday = PublicHoliday.create("2026-12-25", " Christmas Day ");
    expect([holiday.date, holiday.name, holiday.fallsOnWeekend]).toEqual(["2026-12-25", "Christmas Day", false]);
  });

  it("knows when it falls on a weekend", () => {
    expect(PublicHoliday.create("2027-12-25", "Christmas Day").fallsOnWeekend).toBe(true);
  });

  it("can be moved and renamed", () => {
    const holiday = PublicHoliday.create("2026-04-08", "Company Day");
    holiday.change("2026-04-09", "Company Day 2");
    expect([holiday.date, holiday.name]).toEqual(["2026-04-09", "Company Day 2"]);
  });

  it("needs a name", () => {
    expect(caught(() => PublicHoliday.create("2026-04-08", " ")).message).toBe("Name is required.");
    const holiday = PublicHoliday.create("2026-04-08", "Company Day");
    expect(codeOf(() => holiday.change("2026-04-09", " "))).toBe("required");
    expect(holiday.date).toBe("2026-04-08");
  });
});
