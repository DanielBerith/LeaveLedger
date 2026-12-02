import { z } from "zod";
import type { DateOnly } from "../../domain/common/dates.js";
import type { HolidayInRange } from "../../domain/holidays/working-day-calendar.js";
import { LeaveRequest, LeaveRequestStatuses, type LeaveRequestStatus } from "../../domain/requests/leave-request.js";
import type { RequestProblem } from "../../domain/requests/leave-request-evaluator.js";
import { checkDateRange, date, id, object, optionalText, pagingShape, query, text } from "../common/validation.js";
import { checkSpan } from "../holidays/holiday-service.js";

export interface LeaveRequestDto {
  id: number;
  employeeId: number;
  employeeNumber: string;
  leaveTypeId: number;
  leaveTypeCode: string;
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
  allowedTransitions: LeaveRequestStatus[];
}

export interface LeaveQuoteDto {
  employeeId: number;
  leaveTypeId: number;
  startDate: DateOnly;
  endDate: DateOnly;
  calendarDays: number;
  workingDays: number;
  weekendDays: number;
  holidays: HolidayInRange[];
  balance: number;
  pending: number;
  available: number;
  allowed: boolean;
  problems: RequestProblem[];
}

export function toLeaveRequestDto(request: LeaveRequest, employeeNumber: string, leaveTypeCode: string): LeaveRequestDto {
  return {
    id: request.id,
    employeeId: request.employeeId,
    employeeNumber,
    leaveTypeId: request.leaveTypeId,
    leaveTypeCode,
    startDate: request.startDate,
    endDate: request.endDate,
    workingDays: request.workingDays,
    reason: request.reason,
    status: request.status,
    submittedBy: request.submittedBy,
    submittedAt: request.submittedAt,
    decidedBy: request.decidedBy,
    decidedAt: request.decidedAt,
    decisionComment: request.decisionComment,
    cancelledBy: request.cancelledBy,
    cancelledAt: request.cancelledAt,
    cancellationReason: request.cancellationReason,
    allowedTransitions: request.allowedTransitions,
  };
}

interface Range {
  startDate?: DateOnly | undefined;
  endDate?: DateOnly | undefined;
}

function checkRange(value: Range, ctx: z.RefinementCtx): void {
  checkDateRange(value.startDate, value.endDate, ctx, "endDate", "startDate");
  checkSpan(value.startDate, value.endDate, ctx, "endDate");
}

export const submitLeaveRequest = object({
  employeeId: id(),
  leaveTypeId: id(),
  startDate: date(),
  endDate: date(),
  reason: optionalText(LeaveRequest.ReasonMaxLength),
}).superRefine(checkRange);

export const leaveQuoteQuery = z
  .object({
    employeeId: query.requiredId(),
    leaveTypeId: query.requiredId(),
    startDate: query.requiredDate(),
    endDate: query.requiredDate(),
  })
  .superRefine(checkRange);

export const approveLeaveRequest = object({ comment: optionalText(LeaveRequest.CommentMaxLength) });
export const rejectLeaveRequest = object({ reason: text(LeaveRequest.CommentMaxLength) });
export const cancelLeaveRequest = object({ reason: optionalText(LeaveRequest.CommentMaxLength) });

export const leaveRequestQuery = z
  .object({
    employeeId: query.id(),
    leaveTypeId: query.id(),
    status: query.oneOf(LeaveRequestStatuses),
    from: query.date(),
    to: query.date(),
    ...pagingShape,
  })
  .superRefine((value, ctx) => checkDateRange(value.from, value.to, ctx, "to", "from"));
