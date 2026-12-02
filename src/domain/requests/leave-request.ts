import type { DateOnly } from "../common/dates.js";
import { AggregateRoot, type DomainEvent } from "../common/entity.js";
import { BusinessRuleError } from "../common/errors.js";
import { Guard } from "../common/guard.js";
import { StatusTransitions } from "../common/status-transitions.js";

export const LeaveRequestStatuses = ["Submitted", "Approved", "Rejected", "Cancelled"] as const;
export type LeaveRequestStatus = (typeof LeaveRequestStatuses)[number];

export interface LeaveRequestSubmitted extends DomainEvent {
  readonly type: "LeaveRequestSubmitted";
  readonly requestId: number;
  readonly employeeId: number;
  readonly leaveTypeId: number;
  readonly startDate: DateOnly;
  readonly endDate: DateOnly;
  readonly workingDays: number;
}

export interface LeaveRequestApproved extends DomainEvent {
  readonly type: "LeaveRequestApproved";
  readonly requestId: number;
  readonly employeeId: number;
  readonly leaveTypeId: number;
  readonly startDate: DateOnly;
  readonly endDate: DateOnly;
  readonly workingDays: number;
  readonly approvedBy: string;
}

export interface LeaveRequestState {
  id: number;
  version: number;
  employeeId: number;
  leaveTypeId: number;
  startDate: DateOnly;
  endDate: DateOnly;
  workingDays: number;
  reason: string | null;
  status: LeaveRequestStatus;
  submittedBy: string;
  submittedAt: Date;
  decidedBy: string | null;
  decidedAt: Date | null;
  decisionComment: string | null;
  cancelledBy: string | null;
  cancelledAt: Date | null;
  cancellationReason: string | null;
}

export interface NewLeaveRequest {
  employeeId: number;
  leaveTypeId: number;
  startDate: DateOnly;
  endDate: DateOnly;
  workingDays: number;
  reason: string | null;
}

export class LeaveRequest extends AggregateRoot {
  static readonly ReasonMaxLength = 500;
  static readonly CommentMaxLength = 500;
  static readonly ActorMaxLength = 100;
  static readonly transitions = new StatusTransitions<LeaveRequestStatus>("Leave request", LeaveRequestStatuses)
    .allow("Submitted", "Approved", "Rejected", "Cancelled")
    .allow("Approved", "Cancelled");

  readonly #state: LeaveRequestState;

  private constructor(state: LeaveRequestState) {
    super(state.id, state.version);
    this.#state = { ...state };
  }

  /** Creates a submitted request. The checks against the balance and other requests happen before this. */
  static submit(request: NewLeaveRequest, submittedBy: string, now: Date): LeaveRequest {
    if (request.endDate < request.startDate) {
      throw new BusinessRuleError("invalid_dates", "The end date cannot be before the start date.");
    }
    const leave = new LeaveRequest({
      id: 0,
      version: 0,
      employeeId: request.employeeId,
      leaveTypeId: request.leaveTypeId,
      startDate: request.startDate,
      endDate: request.endDate,
      workingDays: Guard.positiveDays(request.workingDays, "Working days"),
      reason: Guard.optionalText(request.reason, "Reason", LeaveRequest.ReasonMaxLength),
      status: "Submitted",
      submittedBy: actor(submittedBy),
      submittedAt: now,
      decidedBy: null,
      decidedAt: null,
      decisionComment: null,
      cancelledBy: null,
      cancelledAt: null,
      cancellationReason: null,
    });
    leave.raise(
      (): LeaveRequestSubmitted => ({
        type: "LeaveRequestSubmitted",
        requestId: leave.id,
        employeeId: request.employeeId,
        leaveTypeId: request.leaveTypeId,
        startDate: request.startDate,
        endDate: request.endDate,
        workingDays: request.workingDays,
        occurredAt: now,
      }),
    );
    return leave;
  }

  static restore(state: LeaveRequestState): LeaveRequest {
    return new LeaveRequest(state);
  }

  get employeeId(): number { return this.#state.employeeId; }
  get leaveTypeId(): number { return this.#state.leaveTypeId; }
  get startDate(): DateOnly { return this.#state.startDate; }
  get endDate(): DateOnly { return this.#state.endDate; }
  /** Working days in the range, without weekends and holidays, fixed when the request is submitted. */
  get workingDays(): number { return this.#state.workingDays; }
  get reason(): string | null { return this.#state.reason; }
  get status(): LeaveRequestStatus { return this.#state.status; }
  get submittedBy(): string { return this.#state.submittedBy; }
  get submittedAt(): Date { return this.#state.submittedAt; }
  get decidedBy(): string | null { return this.#state.decidedBy; }
  get decidedAt(): Date | null { return this.#state.decidedAt; }
  get decisionComment(): string | null { return this.#state.decisionComment; }
  get cancelledBy(): string | null { return this.#state.cancelledBy; }
  get cancelledAt(): Date | null { return this.#state.cancelledAt; }
  get cancellationReason(): string | null { return this.#state.cancellationReason; }

  /** Submitted and approved requests hold days and block overlapping requests. */
  get isOpen(): boolean {
    return this.status === "Submitted" || this.status === "Approved";
  }

  get allowedTransitions(): LeaveRequestStatus[] {
    return LeaveRequest.transitions.allowedFrom(this.status);
  }

  overlaps(startDate: DateOnly, endDate: DateOnly): boolean {
    return this.startDate <= endDate && startDate <= this.endDate;
  }

  approve(approvedBy: string, comment: string | null, now: Date): void {
    LeaveRequest.transitions.ensureCanTransition(this.status, "Approved");
    this.#decide("Approved", approvedBy, Guard.optionalText(comment, "Comment", LeaveRequest.CommentMaxLength), now);
    const { id, employeeId, leaveTypeId, startDate, endDate, workingDays } = this;
    const by = this.#state.decidedBy ?? approvedBy;
    this.raise(
      (): LeaveRequestApproved => ({
        type: "LeaveRequestApproved",
        requestId: id,
        employeeId,
        leaveTypeId,
        startDate,
        endDate,
        workingDays,
        approvedBy: by,
        occurredAt: now,
      }),
    );
  }

  reject(rejectedBy: string, reason: string, now: Date): void {
    LeaveRequest.transitions.ensureCanTransition(this.status, "Rejected");
    this.#decide("Rejected", rejectedBy, Guard.text(reason, "Reason", LeaveRequest.CommentMaxLength), now);
  }

  /** Returns the previous status, so the caller knows whether to release or restore days. */
  cancel(cancelledBy: string, reason: string | null, today: DateOnly, now: Date): LeaveRequestStatus {
    LeaveRequest.transitions.ensureCanTransition(this.status, "Cancelled");
    if (this.status === "Approved" && this.startDate <= today) {
      throw new BusinessRuleError(
        "leave_already_started",
        `Approved leave starting on ${this.startDate} has already started and cannot be cancelled.`,
      );
    }
    const previous = this.status;
    this.#state.cancellationReason = Guard.optionalText(reason, "Reason", LeaveRequest.CommentMaxLength);
    this.#state.cancelledBy = actor(cancelledBy);
    this.#state.cancelledAt = now;
    this.#state.status = "Cancelled";
    return previous;
  }

  #decide(outcome: LeaveRequestStatus, by: string, comment: string | null, now: Date): void {
    this.#state.decidedBy = actor(by);
    this.#state.decidedAt = now;
    this.#state.decisionComment = comment;
    this.#state.status = outcome;
  }
}

function actor(name: string): string {
  return Guard.text(name, "Actor", LeaveRequest.ActorMaxLength);
}
