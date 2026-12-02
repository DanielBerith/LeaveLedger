import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { createAccrualJob } from "../../src/infrastructure/jobs/accrual-job.js";
import { created, fieldErrors, ok, problem } from "./support/client.js";
import { startApp, type TestApp } from "./support/harness.js";

describe("accrual runs", () => {
  let t: TestApp;

  beforeEach(async () => {
    t = await startApp({ actor: "payroll1" });
  });

  afterEach(() => t.close());

  it("accrue each employee once for the month", async () => {
    const first = await t.api.createEmployee();
    const second = await t.api.createEmployee();
    const leaveType = await t.api.createLeaveType({ monthlyAccrualRate: 1.75 });

    const response = await t.api.runAccrual(2026, 2);
    const run = created(response);

    expect(response.location).toBe(`/api/accruals/runs/${run.id}`);
    expect(run).toMatchObject({ period: "2026-02", trigger: "Manual", runBy: "payroll1", ranAt: "2026-03-16T09:00:00.000Z", accountsAccrued: 2, daysAccrued: 3.5 });
    for (const employee of [first, second]) {
      expect(await t.api.balance(employee.id, leaveType.id)).toMatchObject({ balance: 1.75, lastAccruedMonth: "2026-02" });
    }
  });

  it("pick up new employees when a month is run again, without paying anyone twice", async () => {
    const first = await t.api.createEmployee();
    const leaveType = await t.api.createLeaveType();
    await t.api.accrue(2026, 2);
    const second = await t.api.createEmployee();

    const again = await t.api.accrue(2026, 2);

    expect([again.accountsAccrued, again.alreadyAccrued]).toEqual([1, 1]);
    expect((await t.api.balance(first.id, leaveType.id)).balance).toBe(2);
    expect((await t.api.balance(second.id, leaveType.id)).balance).toBe(2);
  });

  it("give employees who start mid-month a share", async () => {
    const employee = await t.api.createEmployee({ startDate: "2026-02-15" });
    const leaveType = await t.api.createLeaveType();
    await t.api.accrue(2026, 2);
    expect((await t.api.balance(employee.id, leaveType.id)).balance).toBe(1);
  });

  it("give nothing to later starters and inactive employees", async () => {
    await t.api.createEmployee({ startDate: "2026-03-01" });
    const inactive = await t.api.createEmployee();
    const leaveType = await t.api.createLeaveType();
    ok(await t.client.post(`/api/employees/${inactive.id}/deactivate`));

    const run = await t.api.accrue(2026, 2);

    expect([run.accountsAccrued, run.notStarted, run.employeesInactive]).toEqual([0, 1, 1]);
    expect((await t.api.balance(inactive.id, leaveType.id)).balance).toBe(0);
  });

  it("refuse a month that has not ended", async () => {
    const body = problem(await t.api.runAccrual(2026, 3), 422);
    expect(body).toMatchObject({ code: "month_not_ended", detail: "2026-03 has not ended yet. It can be run from 2026-04-01." });
    expect((await t.client.getOk("/api/accruals/runs")).totalCount).toBe(0);
  });

  it("run the previous month without a body", async () => {
    const run = created(await t.client.post("/api/accruals/run"));
    expect(run.period).toBe("2026-02");
  });

  it("need a year and a month together", async () => {
    const body = problem(await t.client.post("/api/accruals/run", { month: 2 }), 400);
    expect(fieldErrors(body, "year")).toEqual(["Required when month is given."]);
  });

  it("forfeit the days above the carry-over limit in December", async () => {
    const employee = await t.api.createEmployee();
    const leaveType = await t.api.createLeaveType({ monthlyAccrualRate: 10, carryOverLimit: 5 });
    await t.api.accrue(2025, 11);

    const december = await t.api.accrue(2025, 12);

    expect([december.accountsAccrued, december.accountsClosed, december.daysForfeited]).toEqual([1, 1, 15]);
    expect(await t.api.balance(employee.id, leaveType.id, 2025)).toMatchObject({
      balance: 5,
      carriedOver: 5,
      carryOverExpiresOn: "2026-03-31",
      accruedInYear: 20,
      forfeitedInYear: 15,
    });
  });

  it("expire unused carried-over days in the expiry month", async () => {
    const employee = await t.api.createEmployee();
    const leaveType = await t.api.createLeaveType({ carryOverExpiryMonths: 1 });
    await t.api.accrue(2025, 12);

    const january = await t.api.accrue(2026, 1);

    expect([january.carryOversExpired, january.daysExpired]).toEqual([1, 2]);
    expect(await t.api.balance(employee.id, leaveType.id)).toMatchObject({ balance: 2, expiredInYear: 2, carryOverExpiresOn: null });
  });

  it("count leave taken before the expiry as using the carry-over first", async () => {
    const employee = await t.api.createEmployee();
    const leaveType = await t.api.createLeaveType({ monthlyAccrualRate: 4, carryOverExpiryMonths: 2 });
    await t.api.accrue(2025, 12);
    await t.api.accrue(2026, 1);
    await t.api.approved(employee.id, leaveType.id, { startDate: "2026-02-02", endDate: "2026-02-03" });

    const february = await t.api.accrue(2026, 2);

    expect(february.daysExpired).toBe(2);
    expect((await t.api.balance(employee.id, leaveType.id)).balance).toBe(8);
  });

  it("wait for December before accruing a new year", async () => {
    const employee = await t.api.createEmployee();
    const leaveType = await t.api.createLeaveType();
    await t.api.accrue(2025, 11);

    const january = await t.api.accrue(2026, 1);

    expect([january.accountsAccrued, january.previousYearOpen]).toEqual([0, 1]);
    expect((await t.api.balance(employee.id, leaveType.id)).lastAccruedMonth).toBe("2025-11");
  });

  it("are listed newest first and filtered by year and trigger", async () => {
    await t.api.accrue(2025, 12);
    await t.api.accrue(2026, 1);
    await t.api.accrue(2026, 2);

    const periods = async (query: string) => (await t.client.getOk(`/api/accruals/runs?${query}`)).items.map((r: any) => r.period);
    expect(await periods("")).toEqual(["2026-02", "2026-01", "2025-12"]);
    expect(await periods("year=2026")).toEqual(["2026-02", "2026-01"]);
    expect(await periods("trigger=Scheduled")).toEqual([]);
    expect(await periods("trigger=manual&pageSize=1&page=3")).toEqual(["2025-12"]);
  });

  it("can be read one at a time", async () => {
    const run = await t.api.accrue(2026, 2);
    expect(await t.client.getOk(`/api/accruals/runs/${run.id}`)).toEqual(run);
    expect(problem(await t.client.get("/api/accruals/runs/99"), 404).detail).toBe("Accrual run 99 was not found.");
  });
});

describe("monthly accrual job", () => {
  let t: TestApp;

  beforeEach(async () => {
    t = await startApp();
  });

  afterEach(() => t.close());

  const hour = 60 * 60_000;

  it("runs the previous month on start-up, then each ended month once, catching up", async () => {
    const employee = await t.api.createEmployee();
    const leaveType = await t.api.createLeaveType();
    const messages: string[] = [];
    const job = createAccrualJob({
      accruals: t.app.services.accruals,
      clock: t.clock,
      intervalMs: hour,
      logger: { info: (message) => messages.push(message), error: (message) => messages.push(message) },
    });

    job.start();
    await t.clock.advance(0);
    await t.clock.advance(hour);
    t.clock.set(new Date("2026-05-02T09:00:00Z"));
    await t.clock.advance(hour);
    job.stop();

    const runs = (await t.client.getOk("/api/accruals/runs")).items;
    expect(runs.map((r: any) => [r.period, r.trigger, r.runBy])).toEqual([
      ["2026-04", "Scheduled", "system"],
      ["2026-03", "Scheduled", "system"],
      ["2026-02", "Scheduled", "system"],
    ]);
    expect((await t.api.balance(employee.id, leaveType.id)).balance).toBe(6);
    expect(messages).toContain("Ran month end for 2026-03: 1 accounts accrued 2 days.");
    expect(t.clock.pendingTimers).toBe(0);
  });

  it("keeps running after a failure", async () => {
    const errors: string[] = [];
    const job = createAccrualJob({
      accruals: t.app.services.accruals,
      clock: t.clock,
      intervalMs: hour,
      logger: { info: () => {}, error: (message) => errors.push(message) },
    });
    t.database.close();

    job.start();
    await t.clock.advance(0);

    expect(errors).toEqual(["Monthly accrual job failed; it will try again at its next run."]);
    expect(t.clock.pendingTimers).toBe(1);
    job.stop();
  });
});
