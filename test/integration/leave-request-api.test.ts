import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { created, fieldErrors, ok, problem } from "./support/client.js";
import { startApp, type TestApp } from "./support/harness.js";

describe("leave requests", () => {
  let t: TestApp;

  beforeEach(async () => {
    t = await startApp({ actor: "employee1" });
  });

  afterEach(() => t.close());

  describe("submitting", () => {
    it("counts the working days and holds them", async () => {
      const { employee, leaveType } = await t.api.employeeWithBalance(10);
      created(await t.client.post("/api/holidays", { date: "2026-03-25", name: "Company Day" }));

      const response = await t.api.submit(employee.id, leaveType.id, { startDate: "2026-03-23", endDate: "2026-03-29" });
      const request = created(response);

      expect(response.location).toBe(`/api/leave-requests/${request.id}`);
      expect(request).toMatchObject({
        employeeId: employee.id,
        employeeNumber: employee.employeeNumber,
        leaveTypeId: leaveType.id,
        leaveTypeCode: leaveType.code,
        workingDays: 4,
        reason: "Holiday",
        status: "Submitted",
        submittedBy: "employee1",
        submittedAt: "2026-03-16T09:00:00.000Z",
        decidedBy: null,
        allowedTransitions: ["Approved", "Rejected", "Cancelled"],
      });
      expect(await t.api.balance(employee.id, leaveType.id)).toMatchObject({ balance: 10, pending: 4, available: 6 });
    });

    it("refuses a request above the available balance with the problem", async () => {
      const { employee, leaveType } = await t.api.employeeWithBalance(2);
      const body = problem(await t.api.submit(employee.id, leaveType.id, { startDate: "2026-03-23", endDate: "2026-03-25" }), 422);

      expect(body).toMatchObject({
        title: "The leave request is not allowed.",
        code: "leave_request_not_allowed",
        detail: "The leave request cannot be submitted (1 problem).",
      });
      expect(body.problems).toEqual([
        { code: "insufficient_balance", message: "3 working days are needed but only 2 are available.", requestIds: [] },
      ]);
      expect((await t.client.getOk("/api/leave-requests")).totalCount).toBe(0);
    });

    it("counts pending requests against the balance", async () => {
      const { employee, leaveType } = await t.api.employeeWithBalance(3);
      await t.api.submitted(employee.id, leaveType.id, { startDate: "2026-03-23", endDate: "2026-03-24" });
      const body = problem(await t.api.submit(employee.id, leaveType.id, { startDate: "2026-03-30", endDate: "2026-03-31" }), 422);
      expect(body.problems[0].message).toBe("2 working days are needed but only 1 are available.");
    });

    it("refuses dates that overlap an open request, of any leave type", async () => {
      const { employee, leaveType } = await t.api.employeeWithBalance(10);
      const other = await t.api.createLeaveType({ monthlyAccrualRate: 1 });
      await t.api.accrue(2026, 2);
      const first = await t.api.submitted(employee.id, leaveType.id, { startDate: "2026-03-23", endDate: "2026-03-25" });

      const sameType = problem(await t.api.submit(employee.id, leaveType.id, { startDate: "2026-03-25", endDate: "2026-03-26" }), 422);
      const otherType = problem(await t.api.submit(employee.id, other.id, { startDate: "2026-03-24", endDate: "2026-03-24" }), 422);

      expect(sameType.problems).toEqual([
        {
          code: "overlapping_request",
          message: `The dates overlap request ${first.id} (2026-03-23 to 2026-03-25, Submitted).`,
          requestIds: [first.id],
        },
      ]);
      expect(otherType.problems.map((p: any) => p.code)).toEqual(["overlapping_request"]);
    });

    it("frees the dates of a rejected request", async () => {
      const { employee, leaveType } = await t.api.employeeWithBalance(10);
      const first = await t.api.submitted(employee.id, leaveType.id);
      ok(await t.api.reject(first.id, "Team is short that week"));
      expect((await t.api.submitted(employee.id, leaveType.id)).status).toBe("Submitted");
    });

    it("refuses a range without working days", async () => {
      const { employee, leaveType } = await t.api.employeeWithBalance(10);
      const body = problem(await t.api.submit(employee.id, leaveType.id, { startDate: "2026-03-21", endDate: "2026-03-22" }), 422);
      expect(body.problems.map((p: any) => p.code)).toEqual(["no_working_days"]);
    });

    it("refuses leave before the employee's start date", async () => {
      const employee = await t.api.createEmployee({ startDate: "2026-02-01" });
      const leaveType = await t.api.createLeaveType({ monthlyAccrualRate: 10 });
      await t.api.accrue(2026, 2);
      const body = problem(await t.api.submit(employee.id, leaveType.id, { startDate: "2026-01-29", endDate: "2026-02-02" }), 422);
      expect(body.problems.map((p: any) => p.message)).toEqual(["Leave cannot start before the employee's start date of 2026-02-01."]);
    });

    it("reports an inactive employee and leave type together", async () => {
      const { employee, leaveType } = await t.api.employeeWithBalance(10);
      ok(await t.client.post(`/api/employees/${employee.id}/deactivate`));
      ok(await t.client.post(`/api/leave-types/${leaveType.id}/deactivate`));

      const body = problem(await t.api.submit(employee.id, leaveType.id), 422);
      expect(body.detail).toBe("The leave request cannot be submitted (2 problems).");
      expect(body.problems.map((p: any) => p.code)).toEqual(["employee_inactive", "leave_type_inactive"]);
    });

    it("needs a known employee and leave type", async () => {
      const { employee, leaveType } = await t.api.employeeWithBalance(10);
      expect(problem(await t.api.submit(999, leaveType.id), 404).detail).toBe("Employee 999 was not found.");
      expect(problem(await t.api.submit(employee.id, 999), 404).detail).toBe("Leave type 999 was not found.");
    });

    it("reports invalid dates as field errors", async () => {
      const body = problem(
        await t.client.post("/api/leave-requests", { employeeId: 1, leaveTypeId: 1, startDate: "2026-03-24", endDate: "2026-03-23" }),
        400,
      );
      expect(fieldErrors(body, "endDate")).toEqual(["Must be on or after startDate."]);
      const missing = problem(await t.client.post("/api/leave-requests", { employeeId: 1 }), 400);
      expect(Object.keys(missing.errors)).toEqual(["leaveTypeId", "startDate", "endDate"]);
    });
  });

  describe("deciding", () => {
    it("books approved days on the ledger", async () => {
      const { employee, leaveType } = await t.api.employeeWithBalance(10);
      const request = await t.api.submitted(employee.id, leaveType.id);
      const approved = ok(await t.client.as("manager1").post(`/api/leave-requests/${request.id}/approve`, { comment: "Enjoy" }));

      expect(approved).toMatchObject({
        status: "Approved",
        decidedBy: "manager1",
        decidedAt: "2026-03-16T09:00:00.000Z",
        decisionComment: "Enjoy",
        allowedTransitions: ["Cancelled"],
      });
      expect(await t.api.balance(employee.id, leaveType.id)).toMatchObject({ balance: 8, pending: 0, available: 8 });
      const ledger = await t.api.ledger(employee.id, "kind=Taken");
      expect(ledger.entries.items).toEqual([
        expect.objectContaining({ kind: "Taken", days: -2, effectiveDate: "2026-03-23", leaveRequestId: request.id, runningBalance: 8 }),
      ]);
    });

    it("approves without a body", async () => {
      const { employee, leaveType } = await t.api.employeeWithBalance(10);
      const request = await t.api.submitted(employee.id, leaveType.id);
      const approved = ok(await t.client.post(`/api/leave-requests/${request.id}/approve`));
      expect([approved.status, approved.decisionComment]).toEqual(["Approved", null]);
    });

    it("refuses to approve twice", async () => {
      const { employee, leaveType } = await t.api.employeeWithBalance(10);
      const request = await t.api.approved(employee.id, leaveType.id);
      const body = problem(await t.api.approve(request.id), 409);
      expect(body).toMatchObject({ code: "invalid_status_transition", detail: "Leave request cannot move from Approved to Approved." });
      expect((await t.api.balance(employee.id, leaveType.id)).balance).toBe(8);
    });

    it("needs a reason to reject, and releases the days", async () => {
      const { employee, leaveType } = await t.api.employeeWithBalance(10);
      const request = await t.api.submitted(employee.id, leaveType.id);
      expect(fieldErrors(problem(await t.api.reject(request.id, " "), 400), "reason")).toEqual(["Required."]);

      const rejected = ok(await t.api.reject(request.id, "Team is short that week"));
      expect([rejected.status, rejected.decisionComment, rejected.allowedTransitions]).toEqual(["Rejected", "Team is short that week", []]);
      expect(await t.api.balance(employee.id, leaveType.id)).toMatchObject({ balance: 10, pending: 0 });
    });
  });

  describe("cancelling", () => {
    it("releases the days of a submitted request", async () => {
      const { employee, leaveType } = await t.api.employeeWithBalance(10);
      const request = await t.api.submitted(employee.id, leaveType.id);
      const cancelled = ok(await t.api.cancel(request.id, "Plans changed"));

      expect(cancelled).toMatchObject({ status: "Cancelled", cancelledBy: "employee1", cancellationReason: "Plans changed" });
      expect(await t.api.balance(employee.id, leaveType.id)).toMatchObject({ balance: 10, pending: 0, available: 10 });
      expect((await t.api.ledger(employee.id)).entries.items.map((e: any) => e.kind)).toEqual(["Accrual"]);
    });

    it("restores the balance of approved leave", async () => {
      const { employee, leaveType } = await t.api.employeeWithBalance(10);
      const request = await t.api.approved(employee.id, leaveType.id);
      ok(await t.client.post(`/api/leave-requests/${request.id}/cancel`));

      expect((await t.api.balance(employee.id, leaveType.id)).balance).toBe(10);
      const restored = (await t.api.ledger(employee.id, "kind=Restored")).entries.items;
      expect(restored).toEqual([expect.objectContaining({ days: 2, leaveRequestId: request.id, description: `Leave request ${request.id} cancelled` })]);
    });

    it("refuses approved leave that has started", async () => {
      const { employee, leaveType } = await t.api.employeeWithBalance(10);
      const request = await t.api.approved(employee.id, leaveType.id);
      t.clock.set(new Date("2026-03-23T08:00:00Z"));

      const body = problem(await t.api.cancel(request.id), 422);
      expect(body).toMatchObject({ code: "leave_already_started", detail: "Approved leave starting on 2026-03-23 has already started and cannot be cancelled." });
      expect((await t.client.getOk(`/api/leave-requests/${request.id}`)).status).toBe("Approved");
    });

    it("refuses rejected requests", async () => {
      const { employee, leaveType } = await t.api.employeeWithBalance(10);
      const request = await t.api.submitted(employee.id, leaveType.id);
      ok(await t.api.reject(request.id, "No"));
      expect(problem(await t.api.cancel(request.id), 409).detail).toBe("Leave request cannot move from Rejected to Cancelled.");
    });
  });

  describe("quote", () => {
    it("explains the days and the problems without submitting", async () => {
      const { employee, leaveType } = await t.api.employeeWithBalance(3);
      created(await t.client.post("/api/holidays", { date: "2026-03-25", name: "Company Day" }));
      const quote = await t.api.quote(employee.id, leaveType.id, "2026-03-23", "2026-03-29");

      expect(quote).toMatchObject({
        employeeId: employee.id,
        leaveTypeId: leaveType.id,
        calendarDays: 7,
        workingDays: 4,
        weekendDays: 2,
        holidays: [{ date: "2026-03-25", name: "Company Day" }],
        balance: 3,
        pending: 0,
        available: 3,
        allowed: false,
      });
      expect(quote.problems.map((p: any) => p.code)).toEqual(["insufficient_balance"]);
      expect((await t.client.getOk("/api/leave-requests")).totalCount).toBe(0);
    });

    it("has no problems for an allowed request", async () => {
      const { employee, leaveType } = await t.api.employeeWithBalance(10);
      const quote = await t.api.quote(employee.id, leaveType.id, "2026-03-23", "2026-03-24");
      expect([quote.allowed, quote.problems, quote.workingDays]).toEqual([true, [], 2]);
    });

    it("shows zeros for an employee without an account", async () => {
      const employee = await t.api.createEmployee();
      const leaveType = await t.api.createLeaveType();
      const quote = await t.api.quote(employee.id, leaveType.id, "2026-03-23", "2026-03-23");
      expect([quote.balance, quote.pending, quote.available, quote.allowed]).toEqual([0, 0, 0, false]);
    });

    it("needs every parameter", async () => {
      const body = problem(await t.client.get("/api/leave-requests/quote?employeeId=1"), 400);
      expect(Object.keys(body.errors)).toEqual(["leaveTypeId", "startDate", "endDate"]);
    });
  });

  describe("list", () => {
    it("filters by employee, leave type, status and dates, latest start first", async () => {
      const { employee, leaveType } = await t.api.employeeWithBalance(10);
      const other = await t.api.createEmployee();
      await t.api.accrue(2026, 2);
      const early = await t.api.approved(employee.id, leaveType.id, { startDate: "2026-03-17", endDate: "2026-03-17" });
      const late = await t.api.submitted(employee.id, leaveType.id, { startDate: "2026-04-06", endDate: "2026-04-07" });
      const others = await t.api.submitted(other.id, leaveType.id, { startDate: "2026-03-30", endDate: "2026-03-30" });

      const ids = async (query: string) => (await t.client.getOk(`/api/leave-requests?${query}`)).items.map((r: any) => r.id);
      expect(await ids("")).toEqual([late.id, others.id, early.id]);
      expect(await ids(`employeeId=${employee.id}`)).toEqual([late.id, early.id]);
      expect(await ids(`leaveTypeId=${leaveType.id}&status=approved`)).toEqual([early.id]);
      expect(await ids("from=2026-03-18&to=2026-03-31")).toEqual([others.id]);
      expect(await ids("pageSize=1&page=2")).toEqual([others.id]);
    });

    it("shows one request with its allowed next statuses", async () => {
      const { employee, leaveType } = await t.api.employeeWithBalance(10);
      const request = await t.api.submitted(employee.id, leaveType.id);
      const found = await t.client.getOk(`/api/leave-requests/${request.id}`);
      expect(found).toEqual(request);
      expect(problem(await t.client.get("/api/leave-requests/999"), 404).detail).toBe("Leave request 999 was not found.");
    });
  });
});
