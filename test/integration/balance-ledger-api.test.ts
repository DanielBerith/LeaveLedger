import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { fieldErrors, ok, problem } from "./support/client.js";
import { startApp, type TestApp } from "./support/harness.js";

describe("balances and ledger", () => {
  let t: TestApp;

  beforeEach(async () => {
    t = await startApp();
  });

  afterEach(() => t.close());

  it("show zero balances for a new employee on every active leave type", async () => {
    const employee = await t.api.createEmployee();
    const leaveType = await t.api.createLeaveType({ lowBalanceThreshold: null });
    const balances = await t.client.getOk(`/api/employees/${employee.id}/balances`);

    expect(balances).toMatchObject({ employeeId: employee.id, employeeNumber: employee.employeeNumber, asOf: "2026-03-16", year: 2026 });
    expect(balances.balances).toEqual([
      {
        leaveTypeId: leaveType.id,
        leaveTypeCode: leaveType.code,
        leaveTypeName: leaveType.name,
        balance: 0,
        pending: 0,
        available: 0,
        accruedInYear: 0,
        takenInYear: 0,
        forfeitedInYear: 0,
        expiredInYear: 0,
        carriedOver: 0,
        carryOverExpiresOn: null,
        lastAccruedMonth: null,
        isLow: false,
      },
    ]);
  });

  it("show the year so far and flag a low balance", async () => {
    const employee = await t.api.createEmployee();
    const leaveType = await t.api.createLeaveType({ monthlyAccrualRate: 2, lowBalanceThreshold: 3 });
    await t.api.accrue(2025, 12);
    await t.api.accrue(2026, 1);
    await t.api.accrue(2026, 2);
    await t.api.approved(employee.id, leaveType.id, { startDate: "2026-03-23", endDate: "2026-03-26" });

    expect(await t.api.balance(employee.id, leaveType.id)).toMatchObject({
      balance: 2,
      accruedInYear: 4,
      takenInYear: 4,
      carriedOver: 2,
      lastAccruedMonth: "2026-02",
      isLow: true,
    });
  });

  it("give the yearly figures of the requested year", async () => {
    const employee = await t.api.createEmployee();
    const leaveType = await t.api.createLeaveType();
    await t.api.accrue(2025, 11);
    await t.api.accrue(2025, 12);
    await t.api.accrue(2026, 1);

    expect((await t.api.balance(employee.id, leaveType.id, 2025)).accruedInYear).toBe(4);
    expect((await t.api.balance(employee.id, leaveType.id, 2026)).accruedInYear).toBe(2);
    const balances = await t.client.getOk(`/api/employees/${employee.id}/balances?year=2024`);
    expect([balances.year, balances.balances[0].accruedInYear, balances.balances[0].balance]).toEqual([2024, 0, 6]);
  });

  it("still show an inactive leave type that holds a balance", async () => {
    const employee = await t.api.createEmployee();
    const held = await t.api.createLeaveType();
    const empty = await t.api.createLeaveType();
    await t.api.accrue(2026, 1);
    ok(await t.client.post(`/api/leave-types/${held.id}/deactivate`));
    const unused = await t.api.createLeaveType();
    ok(await t.client.post(`/api/leave-types/${unused.id}/deactivate`));

    const balances = (await t.client.getOk(`/api/employees/${employee.id}/balances`)).balances;
    expect(balances.map((b: any) => b.leaveTypeId).sort()).toEqual([held.id, empty.id].sort());
    expect(balances.find((b: any) => b.leaveTypeId === held.id).balance).toBe(2);
  });

  it("list the ledger in date order with a running balance", async () => {
    const { employee, leaveType } = await t.api.employeeWithBalance(5);
    await t.api.approved(employee.id, leaveType.id, { startDate: "2026-03-23", endDate: "2026-03-24" });
    const cancelled = await t.api.approved(employee.id, leaveType.id, { startDate: "2026-03-17", endDate: "2026-03-17" });
    ok(await t.api.cancel(cancelled.id));

    const ledger = await t.api.ledger(employee.id, `leaveTypeId=${leaveType.id}`);

    expect(ledger.entries.items.map((e: any) => [e.effectiveDate, e.kind, e.days, e.runningBalance])).toEqual([
      ["2026-02-28", "Accrual", 5, 5],
      ["2026-03-17", "Taken", -1, 4],
      ["2026-03-17", "Restored", 1, 5],
      ["2026-03-23", "Taken", -2, 3],
    ]);
    expect(ledger.entries.items[0]).toMatchObject({ period: "2026-02", leaveTypeCode: leaveType.code, description: "Accrual for 2026-02", leaveRequestId: null });
    expect(ledger.accounts).toEqual([{ leaveTypeId: leaveType.id, leaveTypeCode: leaveType.code, openingBalance: 0, closingBalance: 3 }]);
  });

  it("give the opening and closing balance of a date range", async () => {
    const { employee, leaveType } = await t.api.employeeWithBalance(5);
    await t.api.approved(employee.id, leaveType.id, { startDate: "2026-03-23", endDate: "2026-03-24" });
    await t.api.approved(employee.id, leaveType.id, { startDate: "2026-04-06", endDate: "2026-04-06" });

    const ledger = await t.api.ledger(employee.id, "from=2026-03-01&to=2026-03-31");

    expect([ledger.from, ledger.to]).toEqual(["2026-03-01", "2026-03-31"]);
    expect(ledger.accounts[0]).toMatchObject({ openingBalance: 5, closingBalance: 3 });
    expect(ledger.entries.items.map((e: any) => e.effectiveDate)).toEqual(["2026-03-23"]);
  });

  it("filter by kind and page the lines", async () => {
    const employee = await t.api.createEmployee();
    const leaveType = await t.api.createLeaveType({ carryOverLimit: null });
    for (const month of [10, 11, 12]) {
      await t.api.accrue(2025, month);
    }
    await t.api.accrue(2026, 1);
    await t.api.approved(employee.id, leaveType.id, { startDate: "2026-03-23", endDate: "2026-03-23" });

    const accruals = await t.api.ledger(employee.id, "kind=Accrual&pageSize=2&page=2");
    expect(accruals.entries).toMatchObject({ totalCount: 4, totalPages: 2, hasPreviousPage: true, hasNextPage: false });
    expect(accruals.entries.items.map((e: any) => [e.period, e.runningBalance])).toEqual([
      ["2025-12", 6],
      ["2026-01", 8],
    ]);
  });

  it("cover every account without a leave type, ordered by code", async () => {
    const employee = await t.api.createEmployee();
    const first = await t.api.createLeaveType();
    const second = await t.api.createLeaveType({ monthlyAccrualRate: 1 });
    await t.api.accrue(2026, 2);

    const ledger = await t.api.ledger(employee.id);
    const codes = [first.code, second.code].sort();
    expect(ledger.accounts.map((a: any) => a.leaveTypeCode)).toEqual(codes);
    expect(ledger.entries.totalCount).toBe(2);
  });

  it("need a known employee and leave type", async () => {
    const employee = await t.api.createEmployee();
    expect(problem(await t.client.get("/api/employees/999/balances"), 404).detail).toBe("Employee 999 was not found.");
    expect(problem(await t.client.get("/api/employees/999/ledger"), 404).detail).toBe("Employee 999 was not found.");
    expect(problem(await t.client.get(`/api/employees/${employee.id}/ledger?leaveTypeId=999`), 404).detail).toBe("Leave type 999 was not found.");
  });

  it("report an invalid query as field errors", async () => {
    const employee = await t.api.createEmployee();
    const ledger = problem(await t.client.get(`/api/employees/${employee.id}/ledger?kind=Bonus`), 400);
    expect(fieldErrors(ledger, "kind")).toEqual(["Must be one of: Accrual, Taken, Restored, Forfeited, Expired."]);
    const balances = problem(await t.client.get(`/api/employees/${employee.id}/balances?year=1999`), 400);
    expect(fieldErrors(balances, "year")).toEqual(["Must be between 2000 and 2100."]);
  });
});
