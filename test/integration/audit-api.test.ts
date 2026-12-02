import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { created, ok, problem } from "./support/client.js";
import { startApp, type TestApp } from "./support/harness.js";

describe("audit trail", () => {
  let t: TestApp;

  beforeEach(async () => {
    t = await startApp({ actor: "hr1" });
  });

  afterEach(() => t.close());

  it("records the creation of an employee with the actor and time", async () => {
    const employee = await t.api.createEmployee();
    const [entry] = await t.api.auditOf("Employee", employee.id);
    expect(entry).toMatchObject({
      entityType: "Employee",
      entityId: String(employee.id),
      action: "Created",
      summary: "Employee created",
      actor: "hr1",
      occurredAt: "2026-03-16T09:00:00.000Z",
    });
    expect(entry.changes).toMatchObject({ employeeNumber: employee.employeeNumber, startDate: "2025-01-01", isActive: true });
  });

  it("records every status change of a request", async () => {
    const { employee, leaveType } = await t.api.employeeWithBalance(10);
    const request = await t.api.submitted(employee.id, leaveType.id);
    ok(await t.client.as("manager1").post(`/api/leave-requests/${request.id}/approve`));
    ok(await t.client.as("employee1").post(`/api/leave-requests/${request.id}/cancel`));

    const entries = (await t.api.auditOf("LeaveRequest", request.id)).reverse();
    expect(entries.map((e) => [e.summary, e.actor])).toEqual([
      ["LeaveRequest created", "hr1"],
      ["Status changed from Submitted to Approved", "manager1"],
      ["Status changed from Approved to Cancelled", "employee1"],
    ]);
    expect(entries[1].changes.decidedBy).toEqual({ from: null, to: "manager1" });
  });

  it("records each ledger entry with its account", async () => {
    const { employee } = await t.api.employeeWithBalance(10);
    const [line] = (await t.api.ledger(employee.id)).entries.items;
    const [entry] = await t.api.auditOf("LedgerEntry", line.entryId);
    expect(entry).toMatchObject({ action: "Created", summary: "LedgerEntry created" });
    expect(entry.changes).toMatchObject({ kind: "Accrual", days: 10, period: 202602, effectiveDate: "2026-02-28" });
    expect(typeof entry.changes.leaveAccountId).toBe("number");
  });

  it("records the balance changes of an account", async () => {
    const { employee, leaveType } = await t.api.employeeWithBalance(10);
    await t.api.approved(employee.id, leaveType.id);
    const accountId = (await t.api.auditOf("LedgerEntry", (await t.api.ledger(employee.id)).entries.items[0].entryId))[0].changes.leaveAccountId;

    const entries = (await t.api.auditOf("LeaveAccount", accountId)).reverse();
    expect(entries.map((e) => e.summary)).toEqual(["LeaveAccount created", "Changed pendingDays", "Changed balance, pendingDays"]);
    expect(entries[2].changes).toEqual({ balance: { from: 10, to: 8 }, pendingDays: { from: 2, to: 0 } });
  });

  it("records accrual runs", async () => {
    const run = await t.api.accrue(2026, 2);
    const [entry] = await t.api.auditOf("AccrualRun", run.id);
    expect(entry).toMatchObject({ action: "Created", actor: "hr1" });
    expect(entry.changes).toMatchObject({ period: 202602, trigger: "Manual" });
  });

  it("records a deleted holiday", async () => {
    const holiday = created(await t.client.post("/api/holidays", { date: "2026-04-08", name: "Company Day" }));
    await t.client.delete(`/api/holidays/${holiday.id}`);
    const entries = await t.api.auditOf("PublicHoliday", holiday.id);
    expect(entries.map((e) => e.action)).toEqual(["Deleted", "Created"]);
    expect(entries[0].changes).toMatchObject({ date: "2026-04-08", name: "Company Day" });
  });

  it("records anonymous when no actor is given", async () => {
    const holiday = created(await t.client.as(" ").post("/api/holidays", { date: "2026-04-08", name: "Company Day" }));
    expect((await t.api.auditOf("PublicHoliday", holiday.id))[0].actor).toBe("anonymous");
  });

  it("records nothing for a refused request", async () => {
    const { employee, leaveType } = await t.api.employeeWithBalance(1);
    const before = (await t.client.getOk("/api/audit")).totalCount;
    problem(await t.api.submit(employee.id, leaveType.id), 422);
    expect((await t.client.getOk("/api/audit")).totalCount).toBe(before);
  });

  it("is filtered by action, actor and time, newest first", async () => {
    const employee = await t.api.createEmployee();
    t.clock.set(new Date("2026-03-18T09:00:00Z"));
    ok(await t.client.as("hr2").post(`/api/employees/${employee.id}/deactivate`));

    const summaries = async (query: string) => (await t.client.getOk(`/api/audit?${query}`)).items.map((e: any) => e.summary);
    expect(await summaries("entityType=employee")).toEqual(["Employee deactivated", "Employee created"]);
    expect(await summaries("action=Updated")).toEqual(["Employee deactivated"]);
    expect(await summaries("actor=HR2")).toEqual(["Employee deactivated"]);
    expect(await summaries("from=2026-03-17&to=2026-03-18")).toEqual(["Employee deactivated"]);
    expect(await summaries("to=2026-03-16")).toEqual(["Employee created"]);
    expect((await t.client.getOk("/api/audit?pageSize=1")).totalPages).toBe(2);
  });
});
