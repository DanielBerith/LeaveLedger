import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { created, fieldErrors, ok, problem } from "./support/client.js";
import { startApp, type TestApp } from "./support/harness.js";

const annual = {
  code: "annual",
  name: "Annual leave",
  monthlyAccrualRate: 1.75,
  carryOverLimit: 5,
  carryOverExpiryMonths: 3,
  lowBalanceThreshold: 3,
};

describe("leave types", () => {
  let t: TestApp;

  beforeEach(async () => {
    t = await startApp();
  });

  afterEach(() => t.close());

  it("are created with their rules", async () => {
    const response = await t.client.post("/api/leave-types", annual);
    const leaveType = created(response);
    expect(response.location).toBe(`/api/leave-types/${leaveType.id}`);
    expect(leaveType).toEqual({ id: leaveType.id, ...annual, code: "ANNUAL", isActive: true });
    expect(await t.client.getOk(`/api/leave-types/${leaveType.id}`)).toEqual(leaveType);
  });

  it("have unique codes", async () => {
    created(await t.client.post("/api/leave-types", annual));
    expect(problem(await t.client.post("/api/leave-types", { ...annual, code: "ANNUAL" }), 409).detail).toBe("Leave type code ANNUAL is already in use.");
  });

  it("report invalid rules as field errors", async () => {
    const response = problem(await t.client.post("/api/leave-types", { ...annual, monthlyAccrualRate: 12, carryOverLimit: 0 }), 400);
    expect(response.errors).toEqual({
      monthlyAccrualRate: ["Must be at most 10."],
      carryOverExpiryMonths: ["Needs a carry-over limit above zero."],
    });
  });

  it("can be renamed and given new rules", async () => {
    const leaveType = created(await t.client.post("/api/leave-types", annual));
    const updated = ok(
      await t.client.put(`/api/leave-types/${leaveType.id}`, {
        name: "Annual leave 2",
        monthlyAccrualRate: 2,
        carryOverLimit: null,
        carryOverExpiryMonths: null,
        lowBalanceThreshold: null,
      }),
    );
    expect(updated).toMatchObject({ code: "ANNUAL", name: "Annual leave 2", monthlyAccrualRate: 2, carryOverLimit: null, lowBalanceThreshold: null });
  });

  it("apply a new rate from the next accrual only", async () => {
    const employee = await t.api.createEmployee();
    const leaveType = created(await t.client.post("/api/leave-types", annual));
    await t.api.accrue(2026, 1);
    ok(await t.client.put(`/api/leave-types/${leaveType.id}`, { ...annual, monthlyAccrualRate: 2.5 }));
    await t.api.accrue(2026, 2);

    const ledger = await t.api.ledger(employee.id);
    expect(ledger.entries.items.map((e: any) => e.days)).toEqual([1.75, 2.5]);
  });

  it("are deactivated and activated once each", async () => {
    const leaveType = created(await t.client.post("/api/leave-types", annual));
    expect(ok(await t.client.post(`/api/leave-types/${leaveType.id}/deactivate`)).isActive).toBe(false);
    expect(problem(await t.client.post(`/api/leave-types/${leaveType.id}/deactivate`), 422)).toMatchObject({
      code: "leave_type_already_inactive",
      detail: "Leave type ANNUAL is already inactive.",
    });
    expect(ok(await t.client.post(`/api/leave-types/${leaveType.id}/activate`)).isActive).toBe(true);
  });

  it("are listed by code and filtered by search and activity", async () => {
    const study = created(await t.client.post("/api/leave-types", { ...annual, code: "STUDY", name: "Study leave" }));
    const sick = created(await t.client.post("/api/leave-types", { ...annual, code: "SICK", name: "Sick leave" }));
    const legacy = created(await t.client.post("/api/leave-types", { ...annual, code: "LEGACY", name: "Old annual" }));
    ok(await t.client.post(`/api/leave-types/${legacy.id}/deactivate`));

    const codes = async (query: string) => (await t.client.getOk(`/api/leave-types?${query}`)).items.map((x: any) => x.code);
    expect(await codes("")).toEqual(["LEGACY", "SICK", "STUDY"]);
    expect(await codes("search=leave&isActive=true")).toEqual(["SICK", "STUDY"]);
    expect(await codes("search=annual")).toEqual(["LEGACY"]);
    expect(study.id).not.toBe(sick.id);
  });

  it("answer 404 for an unknown id", async () => {
    expect(problem(await t.client.get("/api/leave-types/7"), 404).detail).toBe("Leave type 7 was not found.");
  });
});

describe("holidays", () => {
  let t: TestApp;

  beforeEach(async () => {
    t = await startApp();
  });

  afterEach(() => t.close());

  const add = async (date: string, name: string) => created(await t.client.post("/api/holidays", { date, name }));

  it("are created with their weekday", async () => {
    const response = await t.client.post("/api/holidays", { date: "2026-04-08", name: " Company Day " });
    const holiday = created(response);
    expect(response.location).toBe(`/api/holidays/${holiday.id}`);
    expect(holiday).toEqual({ id: holiday.id, date: "2026-04-08", name: "Company Day", dayOfWeek: "Wednesday", fallsOnWeekend: false });
  });

  it("are flagged when they fall on a weekend", async () => {
    expect(await add("2027-12-25", "Christmas Day")).toMatchObject({ dayOfWeek: "Saturday", fallsOnWeekend: true });
  });

  it("are one per date, also when moved", async () => {
    await add("2026-12-25", "Christmas Day");
    const other = await add("2026-12-26", "Day after Christmas");
    expect(problem(await t.client.post("/api/holidays", { date: "2026-12-25", name: "Duplicate" }), 409).detail).toBe(
      "There is already a holiday on 2026-12-25.",
    );
    expect(problem(await t.client.put(`/api/holidays/${other.id}`, { date: "2026-12-25", name: "Moved" }), 409).title).toBe("Conflict.");
  });

  it("can be moved and renamed", async () => {
    const holiday = await add("2026-04-08", "Company Day");
    const moved = ok(await t.client.put(`/api/holidays/${holiday.id}`, { date: "2026-04-10", name: "Company Day (moved)" }));
    expect(moved).toMatchObject({ date: "2026-04-10", name: "Company Day (moved)", dayOfWeek: "Friday" });
  });

  it("can be removed", async () => {
    const holiday = await add("2026-04-08", "Company Day");
    expect((await t.client.delete(`/api/holidays/${holiday.id}`)).status).toBe(204);
    expect((await t.client.get(`/api/holidays/${holiday.id}`)).status).toBe(404);
    expect((await t.client.delete(`/api/holidays/${holiday.id}`)).status).toBe(404);
  });

  it("are listed by date and filtered by year, range and name", async () => {
    await add("2027-01-01", "New Year's Day");
    await add("2026-12-25", "Christmas Day");
    await add("2026-01-01", "New Year's Day");
    await add("2026-04-08", "Company Day");

    const dates = async (query: string) => (await t.client.getOk(`/api/holidays?${query}`)).items.map((h: any) => h.date);
    expect(await dates("year=2026")).toEqual(["2026-01-01", "2026-04-08", "2026-12-25"]);
    expect(await dates("from=2026-04-01&to=2027-01-01")).toEqual(["2026-04-08", "2026-12-25", "2027-01-01"]);
    expect(await dates("search=new year")).toEqual(["2026-01-01", "2027-01-01"]);
  });

  it("are not counted as working days", async () => {
    await add("2026-04-08", "Company Day");
    await add("2026-04-11", "Saturday Fair");
    const result = await t.client.getOk("/api/holidays/working-days?from=2026-04-06&to=2026-04-12");
    expect(result).toEqual({
      from: "2026-04-06",
      to: "2026-04-12",
      calendarDays: 7,
      workingDays: 4,
      weekendDays: 2,
      holidays: [{ date: "2026-04-08", name: "Company Day" }],
    });
  });

  it("count working days in a bounded range only", async () => {
    expect(problem(await t.client.get("/api/holidays/working-days"), 400).errors).toEqual({ from: ["Required."], to: ["Required."] });
    const tooLong = problem(await t.client.get("/api/holidays/working-days?from=2026-01-01&to=2027-01-02"), 400);
    expect(fieldErrors(tooLong, "to")).toEqual(["The range can cover at most 366 days."]);
  });

  it("need a date and a name", async () => {
    expect(problem(await t.client.post("/api/holidays", { name: " " }), 400).errors).toEqual({ date: ["Required."], name: ["Required."] });
  });
});
