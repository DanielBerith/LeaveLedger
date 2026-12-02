import { describe, expect, it } from "vitest";
import { BusinessRuleError, InvalidStatusTransitionError } from "../../../src/domain/common/errors.js";
import { LeaveRequest, type LeaveRequestApproved, type LeaveRequestSubmitted } from "../../../src/domain/requests/leave-request.js";
import { caught, newRequest, Now, submitted, Today } from "../support/builders.js";

const later = new Date("2026-03-17T10:00:00Z");

describe("submitting", () => {
  it("creates a submitted request with the working days fixed", () => {
    const request = LeaveRequest.submit(newRequest({ reason: "  Holiday " }), "employee1", Now);
    expect(request).toMatchObject({
      employeeId: 1,
      leaveTypeId: 1,
      startDate: "2026-03-23",
      endDate: "2026-03-24",
      workingDays: 2,
      reason: "Holiday",
      status: "Submitted",
      submittedBy: "employee1",
      submittedAt: Now,
      decidedBy: null,
      cancelledBy: null,
    });
    expect(request.isOpen).toBe(true);
  });

  it("raises an event that carries the id given on save", () => {
    const request = LeaveRequest.submit(newRequest(), "employee1", Now);
    request.assignId(41);
    expect(request.dequeueEvents()).toEqual<LeaveRequestSubmitted[]>([
      {
        type: "LeaveRequestSubmitted",
        requestId: 41,
        employeeId: 1,
        leaveTypeId: 1,
        startDate: "2026-03-23",
        endDate: "2026-03-24",
        workingDays: 2,
        occurredAt: Now,
      },
    ]);
  });

  it("refuses an end before the start", () => {
    const error = caught(() => LeaveRequest.submit(newRequest({ startDate: "2026-03-24", endDate: "2026-03-23" }), "employee1", Now));
    expect(error.message).toBe("The end date cannot be before the start date.");
    expect((error as BusinessRuleError).code).toBe("invalid_dates");
  });

  it("needs working days", () => {
    expect((caught(() => LeaveRequest.submit(newRequest({ workingDays: 0 }), "employee1", Now)) as BusinessRuleError).code).toBe("invalid_days");
  });

  it("limits the reason and the actor", () => {
    expect(caught(() => LeaveRequest.submit(newRequest({ reason: "x".repeat(501) }), "employee1", Now)).message).toBe(
      "Reason must be at most 500 characters.",
    );
    expect(caught(() => LeaveRequest.submit(newRequest(), " ", Now)).message).toBe("Actor is required.");
    expect(LeaveRequest.submit(newRequest({ reason: " " }), "employee1", Now).reason).toBeNull();
  });
});

describe("deciding", () => {
  it("records the approval and raises an event", () => {
    const request = submitted();
    request.approve("manager1", " Enjoy ", later);

    expect(request).toMatchObject({ status: "Approved", decidedBy: "manager1", decidedAt: later, decisionComment: "Enjoy" });
    expect(request.dequeueEvents()).toEqual<LeaveRequestApproved[]>([
      {
        type: "LeaveRequestApproved",
        requestId: 12,
        employeeId: 1,
        leaveTypeId: 1,
        startDate: "2026-03-23",
        endDate: "2026-03-24",
        workingDays: 2,
        approvedBy: "manager1",
        occurredAt: later,
      },
    ]);
  });

  it("approves only once", () => {
    const request = submitted();
    request.approve("manager1", null, later);
    const error = caught(() => request.approve("manager1", null, later));
    expect(error).toBeInstanceOf(InvalidStatusTransitionError);
    expect(error.message).toBe("Leave request cannot move from Approved to Approved.");
  });

  it("needs a reason to reject", () => {
    const request = submitted();
    expect(caught(() => request.reject("manager1", " ", later)).message).toBe("Reason is required.");
    expect(request.status).toBe("Submitted");
  });

  it("records the rejection without an event", () => {
    const request = submitted();
    request.reject("manager1", "Team is short that week", later);
    expect(request).toMatchObject({ status: "Rejected", decidedBy: "manager1", decisionComment: "Team is short that week" });
    expect(request.isOpen).toBe(false);
    expect(request.hasEvents).toBe(false);
  });
});

describe("cancelling", () => {
  it("reports that a submitted request was pending", () => {
    const request = submitted();
    expect(request.cancel("employee1", " Plans changed ", Today, later)).toBe("Submitted");
    expect(request).toMatchObject({ status: "Cancelled", cancelledBy: "employee1", cancelledAt: later, cancellationReason: "Plans changed" });
  });

  it("allows approved leave to be cancelled before it starts", () => {
    const request = submitted();
    request.approve("manager1", null, later);
    expect(request.cancel("employee1", null, "2026-03-22", later)).toBe("Approved");
    expect(request.cancellationReason).toBeNull();
  });

  it("refuses approved leave that has started", () => {
    const request = submitted();
    request.approve("manager1", null, later);
    const error = caught(() => request.cancel("employee1", null, "2026-03-23", later));
    expect(error.message).toBe("Approved leave starting on 2026-03-23 has already started and cannot be cancelled.");
    expect((error as BusinessRuleError).code).toBe("leave_already_started");
    expect(request.status).toBe("Approved");
  });

  it("still allows a submitted request in the past to be cancelled", () => {
    const request = submitted({ startDate: "2026-03-02", endDate: "2026-03-03" });
    expect(request.cancel("employee1", null, Today, later)).toBe("Submitted");
  });

  it("refuses rejected and cancelled requests", () => {
    const rejected = submitted();
    rejected.reject("manager1", "No", later);
    expect(caught(() => rejected.cancel("employee1", null, Today, later))).toBeInstanceOf(InvalidStatusTransitionError);

    const cancelled = submitted();
    cancelled.cancel("employee1", null, Today, later);
    expect(caught(() => cancelled.cancel("employee1", null, Today, later)).message).toBe("Leave request cannot move from Cancelled to Cancelled.");
  });
});

describe("status and dates", () => {
  it("lists the allowed next statuses", () => {
    const request = submitted();
    expect(request.allowedTransitions).toEqual(["Approved", "Rejected", "Cancelled"]);
    request.approve("manager1", null, later);
    expect(request.allowedTransitions).toEqual(["Cancelled"]);
    request.cancel("employee1", null, Today, later);
    expect(request.allowedTransitions).toEqual([]);
  });

  it("overlaps ranges that share a day, including touching days", () => {
    const request = submitted();
    expect(request.overlaps("2026-03-24", "2026-03-27")).toBe(true);
    expect(request.overlaps("2026-03-20", "2026-03-23")).toBe(true);
    expect(request.overlaps("2026-03-25", "2026-03-27")).toBe(false);
    expect(request.overlaps("2026-03-16", "2026-03-22")).toBe(false);
  });
});
