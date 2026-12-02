import { describe, expect, it } from "vitest";
import { WorkingDayCalendar } from "../../../src/domain/holidays/working-day-calendar.js";
import {
  LeaveRequestEvaluator,
  LeaveRequestRejectedError,
  RequestProblemCodes,
  type OpenRequest,
} from "../../../src/domain/requests/leave-request-evaluator.js";
import { checkInput, days } from "../support/builders.js";

const evaluator = new LeaveRequestEvaluator();

function open(id: number, startDate: string, endDate: string, status: OpenRequest["status"] = "Submitted"): OpenRequest {
  return { id, startDate, endDate, status };
}

describe("leave request checks", () => {
  it("allow a clean request", () => {
    expect(evaluator.evaluate(checkInput())).toEqual({ workingDays: 2, problems: [], allowed: true });
  });

  it("count working days without holidays", () => {
    const calendar = new WorkingDayCalendar([{ date: "2026-04-08", name: "Company Day" }]);
    const result = evaluator.evaluate(checkInput({ days: calendar.breakdown("2026-04-06", "2026-04-12") }));
    expect(result.workingDays).toBe(4);
  });

  it("report an inactive employee", () => {
    expect(evaluator.evaluate(checkInput({ employeeIsActive: false })).problems).toEqual([
      { code: "employee_inactive", message: "The employee is inactive and cannot request leave.", requestIds: [] },
    ]);
  });

  it("report an inactive leave type with its code", () => {
    expect(evaluator.evaluate(checkInput({ leaveTypeIsActive: false, leaveTypeCode: "LEGACY" })).problems[0]?.message).toBe(
      "Leave type LEGACY is inactive.",
    );
  });

  it("report leave before the employee started", () => {
    const result = evaluator.evaluate(checkInput({ employeeStartDate: "2026-03-24" }));
    expect(result.problems).toEqual([
      { code: "before_start_date", message: "Leave cannot start before the employee's start date of 2026-03-24.", requestIds: [] },
    ]);
  });

  it("report a range without working days, without a balance problem", () => {
    const result = evaluator.evaluate(checkInput({ startDate: "2026-03-21", endDate: "2026-03-22", days: days(0, 2), available: 0 }));
    expect(result.problems.map((p) => p.code)).toEqual([RequestProblemCodes.noWorkingDays]);
    expect(result.problems[0]?.message).toBe("2026-03-21 to 2026-03-22 has no working days.");
  });

  it("report a request above the available balance", () => {
    const result = evaluator.evaluate(checkInput({ days: days(3), available: 2.5 }));
    expect(result.problems).toEqual([
      { code: "insufficient_balance", message: "3 working days are needed but only 2.5 are available.", requestIds: [] },
    ]);
    expect(result.allowed).toBe(false);
  });

  it("allow exactly the available balance", () => {
    expect(evaluator.evaluate(checkInput({ days: days(2), available: 2 })).allowed).toBe(true);
  });

  it("show a negative available balance as zero", () => {
    expect(evaluator.evaluate(checkInput({ available: -1 })).problems[0]?.message).toBe("2 working days are needed but only 0 are available.");
  });

  it("report open requests on the same days", () => {
    const result = evaluator.evaluate(checkInput({ otherRequests: [open(5, "2026-03-24", "2026-03-26", "Approved")] }));
    expect(result.problems).toEqual([
      { code: "overlapping_request", message: "The dates overlap request 5 (2026-03-24 to 2026-03-26, Approved).", requestIds: [5] },
    ]);
  });

  it("ignore closed requests on the same days", () => {
    const others = [open(5, "2026-03-23", "2026-03-24", "Rejected"), open(6, "2026-03-23", "2026-03-24", "Cancelled")];
    expect(evaluator.evaluate(checkInput({ otherRequests: others })).allowed).toBe(true);
  });

  it("ignore requests on other days", () => {
    const others = [open(5, "2026-03-16", "2026-03-20"), open(6, "2026-03-25", "2026-03-27")];
    expect(evaluator.evaluate(checkInput({ otherRequests: others })).allowed).toBe(true);
  });

  it("list several overlaps in date order in one problem", () => {
    const others = [open(9, "2026-03-24", "2026-03-24"), open(3, "2026-03-20", "2026-03-23", "Approved"), open(4, "2026-03-24", "2026-03-25")];
    const [problem] = evaluator.evaluate(checkInput({ otherRequests: others })).problems;
    expect(problem?.requestIds).toEqual([3, 4, 9]);
    expect(problem?.message).toBe(
      "The dates overlap request 3 (2026-03-20 to 2026-03-23, Approved), 4 (2026-03-24 to 2026-03-25, Submitted), 9 (2026-03-24 to 2026-03-24, Submitted).",
    );
  });

  it("report every problem in a fixed order", () => {
    const result = evaluator.evaluate(
      checkInput({
        employeeIsActive: false,
        leaveTypeIsActive: false,
        employeeStartDate: "2026-04-01",
        available: 0,
        otherRequests: [open(2, "2026-03-23", "2026-03-23")],
      }),
    );
    expect(result.problems.map((p) => p.code)).toEqual([
      "employee_inactive",
      "leave_type_inactive",
      "before_start_date",
      "overlapping_request",
      "insufficient_balance",
    ]);
  });
});

describe("a refused request", () => {
  it("counts its problems and carries them for the response", () => {
    const one = evaluator.evaluate(checkInput({ available: 0 })).problems;
    const two = evaluator.evaluate(checkInput({ available: 0, employeeIsActive: false })).problems;

    expect(new LeaveRequestRejectedError(one).message).toBe("The leave request cannot be submitted (1 problem).");
    const error = new LeaveRequestRejectedError(two);
    expect(error.message).toBe("The leave request cannot be submitted (2 problems).");
    expect(error.code).toBe("leave_request_not_allowed");
    expect(error.title).toBe("The leave request is not allowed.");
    expect(error.extensions).toEqual({ problems: two });
  });
});
