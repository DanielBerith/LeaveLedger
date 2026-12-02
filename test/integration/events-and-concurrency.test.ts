import { and, count, eq } from "drizzle-orm";
import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { ConflictError } from "../../src/application/common/errors.js";
import type { Repositories } from "../../src/application/repositories.js";
import type { LeaveBalanceLow } from "../../src/domain/accounts/leave-account.js";
import { LeaveAccount } from "../../src/domain/accounts/leave-account.js";
import type { LeaveRequestApproved, LeaveRequestSubmitted } from "../../src/domain/requests/leave-request.js";
import { EventDispatcher } from "../../src/infrastructure/events/event-dispatcher.js";
import { ChangeTracker } from "../../src/infrastructure/persistence/change-tracker.js";
import { createRepositories } from "../../src/infrastructure/persistence/repositories.js";
import { leaveAccounts, ledgerEntries } from "../../src/infrastructure/persistence/schema.js";
import { SqliteUnitOfWork } from "../../src/infrastructure/persistence/unit-of-work.js";
import { ok, problem } from "./support/client.js";
import { startApp, type TestApp } from "./support/harness.js";

describe("domain events", () => {
  let t: TestApp;

  beforeEach(async () => {
    t = await startApp({ actor: "employee1" });
  });

  afterEach(() => t.close());

  it("publish LeaveRequestSubmitted with the new request id", async () => {
    const { employee, leaveType } = await t.api.employeeWithBalance(10);
    const request = await t.api.submitted(employee.id, leaveType.id);
    expect(t.events.received<LeaveRequestSubmitted>("LeaveRequestSubmitted")).toEqual([
      {
        type: "LeaveRequestSubmitted",
        requestId: request.id,
        employeeId: employee.id,
        leaveTypeId: leaveType.id,
        startDate: "2026-03-23",
        endDate: "2026-03-24",
        workingDays: 2,
        occurredAt: t.clock.now(),
      },
    ]);
  });

  it("publish LeaveRequestApproved with the approver", async () => {
    const { employee, leaveType } = await t.api.employeeWithBalance(10);
    const request = await t.api.submitted(employee.id, leaveType.id);
    ok(await t.client.as("manager1").post(`/api/leave-requests/${request.id}/approve`));
    const [event] = t.events.received<LeaveRequestApproved>("LeaveRequestApproved");
    expect(event).toMatchObject({ requestId: request.id, approvedBy: "manager1", workingDays: 2 });
  });

  it("publish LeaveBalanceLow when approved leave takes the balance below the threshold", async () => {
    const { employee, leaveType } = await t.api.employeeWithBalance(4, { lowBalanceThreshold: 3 });
    await t.api.approved(employee.id, leaveType.id, { startDate: "2026-03-23", endDate: "2026-03-23" });
    expect(t.events.received("LeaveBalanceLow")).toEqual([]);

    await t.api.approved(employee.id, leaveType.id, { startDate: "2026-03-24", endDate: "2026-03-24" });
    expect(t.events.received<LeaveBalanceLow>("LeaveBalanceLow")).toEqual([
      { type: "LeaveBalanceLow", employeeId: employee.id, leaveTypeId: leaveType.id, balance: 2, threshold: 3, occurredAt: t.clock.now() },
    ]);
  });

  it("publish LeaveBalanceLow when a year-end forfeit takes the balance below the threshold", async () => {
    const employee = await t.api.createEmployee();
    const leaveType = await t.api.createLeaveType({ monthlyAccrualRate: 10, carryOverLimit: 2, lowBalanceThreshold: 3 });
    await t.api.accrue(2025, 12);
    expect(t.events.received<LeaveBalanceLow>("LeaveBalanceLow")).toEqual([
      expect.objectContaining({ employeeId: employee.id, leaveTypeId: leaveType.id, balance: 2 }),
    ]);
  });

  it("publish nothing for a refused submission", async () => {
    const { employee, leaveType } = await t.api.employeeWithBalance(1);
    problem(await t.api.submit(employee.id, leaveType.id), 422);
    expect(t.events.events).toEqual([]);
  });

  it("are published after the change is saved, so a failing subscriber does not undo it", async () => {
    t.app.events.register("LeaveRequestSubmitted", () => {
      throw new Error("Subscriber failed");
    });
    const { employee, leaveType } = await t.api.employeeWithBalance(10);
    const request = await t.api.submitted(employee.id, leaveType.id);
    expect((await t.client.getOk(`/api/leave-requests/${request.id}`)).status).toBe("Submitted");
    expect(t.app.events.handlerCount("LeaveRequestSubmitted")).toBe(2);
  });
});

describe("concurrency", () => {
  let t: TestApp;

  beforeEach(async () => {
    t = await startApp();
  });

  afterEach(() => t.close());

  function session(actor: string) {
    const tracker = new ChangeTracker(t.database.db, actor, t.clock.now());
    return { tracker, repositories: createRepositories({ db: t.database.db, tracker, now: t.clock.now() }) };
  }

  const versionOf = (id: number) => t.database.db.select({ version: leaveAccounts.version }).from(leaveAccounts).where(eq(leaveAccounts.id, id)).get()?.version;

  it("refuses to spend the same days from a stale copy of the account", async () => {
    const { employee, leaveType } = await t.api.employeeWithBalance(3);
    const first = session("employee1");
    const second = session("employee2");
    const firstCopy = first.repositories.leaveAccounts.find(employee.id, leaveType.id);
    const secondCopy = second.repositories.leaveAccounts.find(employee.id, leaveType.id);

    firstCopy?.reserve(2);
    first.tracker.flush();
    secondCopy?.reserve(2);

    expect(() => second.tracker.flush()).toThrow(ConflictError);
    expect(() => second.tracker.flush()).toThrow(`LeaveAccount ${firstCopy?.id} was changed by someone else; reload it and try again.`);
    expect(await t.api.balance(employee.id, leaveType.id)).toMatchObject({ pending: 2, available: 1 });
  });

  it("serialises competing requests so the second sees the days already held", async () => {
    const { employee, leaveType } = await t.api.employeeWithBalance(3);
    const [first, second] = await Promise.all([
      t.api.submit(employee.id, leaveType.id, { startDate: "2026-03-23", endDate: "2026-03-24" }),
      t.api.submit(employee.id, leaveType.id, { startDate: "2026-03-30", endDate: "2026-03-31" }),
    ]);
    expect(first.status).toBe(201);
    expect(problem(second, 422).problems.map((p: any) => p.code)).toEqual(["insufficient_balance"]);
  });

  it("raises the account version with every change", async () => {
    const { employee, leaveType } = await t.api.employeeWithBalance(10);
    const account = (await t.api.ledger(employee.id)).entries.items[0];
    const accountId = t.database.db
      .select({ id: ledgerEntries.leaveAccountId })
      .from(ledgerEntries)
      .where(eq(ledgerEntries.id, account.entryId))
      .get()?.id as number;
    expect(versionOf(accountId)).toBe(1);

    const request = await t.api.submitted(employee.id, leaveType.id);
    expect(versionOf(accountId)).toBe(2);
    ok(await t.api.approve(request.id));
    expect(versionOf(accountId)).toBe(3);
  });

  it("keeps one account per employee and leave type", async () => {
    const { employee, leaveType } = await t.api.employeeWithBalance(10);
    const uow = new SqliteUnitOfWork<Repositories>(t.database, t.clock, new EventDispatcher(), createRepositories);

    await expect(uow.write("tester", (tx) => tx.leaveAccounts.add(LeaveAccount.open(employee.id, leaveType.id)))).rejects.toThrow(
      "A record with the same key already exists.",
    );
    const rows = t.database.db
      .select({ value: count() })
      .from(leaveAccounts)
      .where(and(eq(leaveAccounts.employeeId, employee.id), eq(leaveAccounts.leaveTypeId, leaveType.id)))
      .get();
    expect(rows?.value).toBe(1);
  });

  it("never accrues a month twice, even when two runs arrive together", async () => {
    const employee = await t.api.createEmployee();
    const leaveType = await t.api.createLeaveType();
    const [first, second] = await Promise.all([t.api.runAccrual(2026, 2), t.api.runAccrual(2026, 2)]);

    expect([first.body.accountsAccrued, second.body.accountsAccrued].sort()).toEqual([0, 1]);
    expect((await t.api.balance(employee.id, leaveType.id)).balance).toBe(2);
    expect((await t.api.ledger(employee.id)).entries.totalCount).toBe(1);
  });
});
