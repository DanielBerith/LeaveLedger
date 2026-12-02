import { afterAll, beforeAll, describe, expect, it } from "vitest";
import { LeaveRequestStatuses } from "../../src/domain/requests/leave-request.js";
import { CompanyDayName, seedSampleData } from "../../src/infrastructure/seeding/sample-data.js";
import { startApp, type TestApp } from "./support/harness.js";

describe("seed data at 16 March 2026", () => {
  let t: TestApp;

  beforeAll(async () => {
    t = await startApp({ seed: true });
  });

  afterAll(() => t.close());

  const employee = async (number: string) => (await t.client.getOk(`/api/employees?search=${number}`)).items[0];
  const leaveType = async (code: string) => (await t.client.getOk(`/api/leave-types?search=${code}`)).items[0];
  const requests = async () => (await t.client.getOk("/api/leave-requests?pageSize=100")).items;

  it("has a request in every status", async () => {
    const all = await requests();
    expect(all).toHaveLength(7);
    expect(new Set(all.map((r: any) => r.status))).toEqual(new Set(LeaveRequestStatuses));
  });

  it("shows the carry-over and pending days of employee 001's annual leave", async () => {
    const e001 = await employee("E001");
    const annual = await leaveType("ANNUAL");
    const balance = await t.api.balance(e001.id, annual.id);
    expect(balance).toMatchObject({
      balance: 4.5,
      pending: 2,
      available: 2.5,
      carriedOver: 5,
      carryOverExpiresOn: "2026-03-31",
      accruedInYear: 3.5,
      takenInYear: 4,
      lastAccruedMonth: "2026-02",
      isLow: false,
    });
  });

  it("has forfeits at each year end and an expiry in the ledger", async () => {
    const e001 = await employee("E001");
    const annual = await leaveType("ANNUAL");
    const forfeits = await t.api.ledger(e001.id, `leaveTypeId=${annual.id}&kind=Forfeited`);
    const expiries = await t.api.ledger(e001.id, `leaveTypeId=${annual.id}&kind=Expired`);

    expect(forfeits.entries.items.map((e: any) => [e.effectiveDate, e.days])).toEqual([
      ["2024-12-31", -16],
      ["2025-12-31", -16],
    ]);
    expect(expiries.entries.items.map((e: any) => [e.effectiveDate, e.days])).toEqual([["2025-03-31", -3]]);
  });

  it("forfeits all study leave at each year end", async () => {
    const e001 = await employee("E001");
    const study = await leaveType("STUDY");
    const forfeits = await t.api.ledger(e001.id, `leaveTypeId=${study.id}&kind=Forfeited`);
    expect(forfeits.entries.items.map((e: any) => e.days)).toEqual([-6, -6]);
    expect((await t.api.balance(e001.id, study.id)).balance).toBe(1);
  });

  it("has employee 002 starting mid-month and below the low-balance threshold", async () => {
    const e002 = await employee("E002");
    const annual = await leaveType("ANNUAL");
    const balance = await t.api.balance(e002.id, annual.id);
    const ledger = await t.api.ledger(e002.id, `leaveTypeId=${annual.id}`);

    expect(e002.startDate).toBe("2025-12-15");
    expect([balance.balance, balance.isLow]).toEqual([2.46, true]);
    expect(ledger.entries.items[0].days).toBe(0.96);
    expect(ledger.entries.items.some((e: any) => e.kind === "Restored")).toBe(true);
  });

  it("has employee 003 without a balance yet", async () => {
    const e003 = await employee("E003");
    const annual = await leaveType("ANNUAL");
    const quote = await t.api.quote(e003.id, annual.id, "2026-03-23", "2026-03-24");
    expect(quote.problems.map((p: any) => p.code)).toEqual(["insufficient_balance"]);
  });

  it("does not count the company day, and its week is taken", async () => {
    const e001 = await employee("E001");
    const annual = await leaveType("ANNUAL");
    const [holiday] = (await t.client.getOk(`/api/holidays?search=${encodeURIComponent(CompanyDayName)}`)).items;
    const week = (await requests()).find((r: any) => r.employeeId === e001.id && r.startDate <= holiday.date && r.endDate >= holiday.date);
    const quote = await t.api.quote(e001.id, annual.id, holiday.date, "2026-04-09");

    expect([holiday.date, holiday.dayOfWeek, week.workingDays, week.status]).toEqual(["2026-04-08", "Wednesday", 4, "Approved"]);
    expect(quote.problems.find((p: any) => p.code === "overlapping_request").requestIds).toEqual([week.id]);
  });

  it("has an inactive employee and an inactive leave type that still holds a balance", async () => {
    const inactiveEmployees = (await t.client.getOk("/api/employees?isActive=false")).items;
    const inactiveTypes = (await t.client.getOk("/api/leave-types?isActive=false")).items;
    const e001 = await employee("E001");

    expect(inactiveEmployees.map((e: any) => e.employeeNumber)).toEqual(["E004"]);
    expect(inactiveTypes.map((type: any) => type.code)).toEqual(["LEGACY"]);
    expect((await t.api.balance(e001.id, inactiveTypes[0].id)).balance).toBe(25);
  });

  it("ends with a run that skips new starters and the inactive employee", async () => {
    const runs = await t.client.getOk("/api/accruals/runs?pageSize=1");
    expect(runs.totalCount).toBe(26);
    expect(runs.items[0]).toMatchObject({ period: "2026-02", accountsAccrued: 6, notStarted: 6, employeesInactive: 3, runBy: "system" });
  });

  it("is not added twice", async () => {
    const before = (await requests()).length;
    expect(await seedSampleData(t.app.services, t.clock)).toBe(false);
    expect(await requests()).toHaveLength(before);
  });

  it("uses placeholder contact details only", async () => {
    const employees = await t.client.getOk("/api/employees?pageSize=100");
    expect(employees.totalCount).toBe(5);
    for (const e of employees.items) {
      expect(e.email).toMatch(/^user\d+@example\.com$/);
      expect(e.displayName).toMatch(/^Employee \d{3}$/);
    }
  });
});
