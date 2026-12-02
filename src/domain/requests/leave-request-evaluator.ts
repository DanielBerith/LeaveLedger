import type { DateOnly } from "../common/dates.js";
import { BusinessRuleError } from "../common/errors.js";
import { LeaveDays } from "../common/leave-days.js";
import type { DayBreakdown } from "../holidays/working-day-calendar.js";
import type { LeaveRequestStatus } from "./leave-request.js";

export const RequestProblemCodes = {
  employeeInactive: "employee_inactive",
  leaveTypeInactive: "leave_type_inactive",
  beforeStartDate: "before_start_date",
  noWorkingDays: "no_working_days",
  overlappingRequest: "overlapping_request",
  insufficientBalance: "insufficient_balance",
} as const;

export interface RequestProblem {
  code: string;
  message: string;
  requestIds: number[];
}

export interface OpenRequest {
  id: number;
  startDate: DateOnly;
  endDate: DateOnly;
  status: LeaveRequestStatus;
}

export interface LeaveRequestCheckInput {
  employeeIsActive: boolean;
  employeeStartDate: DateOnly;
  leaveTypeIsActive: boolean;
  leaveTypeCode: string;
  startDate: DateOnly;
  endDate: DateOnly;
  days: DayBreakdown;
  available: number;
  otherRequests: readonly OpenRequest[];
}

export interface LeaveRequestCheckResult {
  workingDays: number;
  problems: RequestProblem[];
  allowed: boolean;
}

/** Mapped to 422 with every problem found. */
export class LeaveRequestRejectedError extends BusinessRuleError {
  readonly problems: readonly RequestProblem[];

  constructor(problems: readonly RequestProblem[]) {
    const count = problems.length === 1 ? "1 problem" : `${problems.length} problems`;
    super("leave_request_not_allowed", `The leave request cannot be submitted (${count}).`, {
      title: "The leave request is not allowed.",
      extensions: { problems },
    });
    this.problems = problems;
  }
}

function problem(code: string, message: string, requestIds: number[] = []): RequestProblem {
  return { code, message, requestIds };
}

export class LeaveRequestEvaluator {
  evaluate(input: LeaveRequestCheckInput): LeaveRequestCheckResult {
    const problems: RequestProblem[] = [];
    const workingDays = input.days.workingDays;
    if (!input.employeeIsActive) {
      problems.push(problem(RequestProblemCodes.employeeInactive, "The employee is inactive and cannot request leave."));
    }
    if (!input.leaveTypeIsActive) {
      problems.push(problem(RequestProblemCodes.leaveTypeInactive, `Leave type ${input.leaveTypeCode} is inactive.`));
    }
    if (input.startDate < input.employeeStartDate) {
      problems.push(
        problem(RequestProblemCodes.beforeStartDate, `Leave cannot start before the employee's start date of ${input.employeeStartDate}.`),
      );
    }
    if (workingDays === 0) {
      problems.push(problem(RequestProblemCodes.noWorkingDays, `${input.startDate} to ${input.endDate} has no working days.`));
    }

    const overlapping = input.otherRequests
      .filter((r) => r.status === "Submitted" || r.status === "Approved")
      .filter((r) => r.startDate <= input.endDate && input.startDate <= r.endDate)
      .sort((a, b) => (a.startDate === b.startDate ? a.id - b.id : a.startDate < b.startDate ? -1 : 1));
    if (overlapping.length > 0) {
      const described = overlapping.map((r) => `${r.id} (${r.startDate} to ${r.endDate}, ${r.status})`).join(", ");
      problems.push(
        problem(
          RequestProblemCodes.overlappingRequest,
          `The dates overlap request ${described}.`,
          overlapping.map((r) => r.id),
        ),
      );
    }

    if (workingDays > 0 && workingDays > input.available) {
      problems.push(
        problem(
          RequestProblemCodes.insufficientBalance,
          `${LeaveDays.format(workingDays)} working days are needed but only ${LeaveDays.format(Math.max(0, input.available))} are available.`,
        ),
      );
    }
    return { workingDays, problems, allowed: problems.length === 0 };
  }
}
