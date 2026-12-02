import type { LeaveAccount } from "../../domain/accounts/leave-account.js";
import { dateOf, type DateOnly } from "../../domain/common/dates.js";
import type { Employee } from "../../domain/employees/employee.js";
import type { DayBreakdown } from "../../domain/holidays/working-day-calendar.js";
import type { LeaveType } from "../../domain/leave-types/leave-type.js";
import { LeaveRequest } from "../../domain/requests/leave-request.js";
import {
  LeaveRequestEvaluator,
  LeaveRequestRejectedError,
  type LeaveRequestCheckResult,
} from "../../domain/requests/leave-request-evaluator.js";
import { mapPage, type Paged } from "../common/paging.js";
import type { Transaction } from "../common/ports.js";
import { parse } from "../common/validation.js";
import { EmployeeEntity } from "../employees/employee-service.js";
import { calendarFor } from "../holidays/holiday-service.js";
import { LeaveTypeEntity } from "../leave-types/leave-type-service.js";
import { found, type AppUnitOfWork, type Repositories } from "../repositories.js";
import {
  approveLeaveRequest,
  cancelLeaveRequest,
  leaveQuoteQuery,
  leaveRequestQuery,
  rejectLeaveRequest,
  submitLeaveRequest,
  toLeaveRequestDto,
  type LeaveQuoteDto,
  type LeaveRequestDto,
} from "./leave-request-contracts.js";

type Tx = Transaction<Repositories>;

const entityName = "Leave request";

interface RequestCheck {
  employee: Employee;
  leaveType: LeaveType;
  account: LeaveAccount | undefined;
  days: DayBreakdown;
  result: LeaveRequestCheckResult;
}

interface Range {
  employeeId: number;
  leaveTypeId: number;
  startDate: DateOnly;
  endDate: DateOnly;
}

function load(tx: Tx, id: number): LeaveRequest {
  return found(tx.leaveRequests.get(id), entityName, id);
}

function detailOf(tx: Tx, request: LeaveRequest): LeaveRequestDto {
  const employee = found(tx.employees.get(request.employeeId), EmployeeEntity, request.employeeId);
  const leaveType = found(tx.leaveTypes.get(request.leaveTypeId), LeaveTypeEntity, request.leaveTypeId);
  return toLeaveRequestDto(request, employee.employeeNumber, leaveType.code);
}

/** The account days are held on. A submitted request always has one, because the balance check needed it. */
function accountFor(tx: Tx, request: LeaveRequest): LeaveAccount {
  const account = tx.leaveAccounts.find(request.employeeId, request.leaveTypeId);
  if (!account) {
    throw new Error(`Leave request ${request.id} has no leave account.`);
  }
  return account;
}

export class LeaveRequestService {
  readonly #uow: AppUnitOfWork;
  readonly #evaluator: LeaveRequestEvaluator;

  constructor(uow: AppUnitOfWork, evaluator = new LeaveRequestEvaluator()) {
    this.#uow = uow;
    this.#evaluator = evaluator;
  }

  list(input: unknown): Paged<LeaveRequestDto> {
    const filter = parse(leaveRequestQuery, input);
    return this.#uow.read((tx) =>
      mapPage(tx.leaveRequests.list(filter), (item) => toLeaveRequestDto(item.request, item.employeeNumber, item.leaveTypeCode)),
    );
  }

  get(id: number): LeaveRequestDto {
    return this.#uow.read((tx) => detailOf(tx, load(tx, id)));
  }

  quote(input: unknown): LeaveQuoteDto {
    const range = parse(leaveQuoteQuery, input);
    return this.#uow.read((tx) => {
      const check = this.#check(tx, range);
      return {
        employeeId: check.employee.id,
        leaveTypeId: check.leaveType.id,
        startDate: range.startDate,
        endDate: range.endDate,
        calendarDays: check.days.calendarDays,
        workingDays: check.result.workingDays,
        weekendDays: check.days.weekendDays,
        holidays: check.days.holidays,
        balance: check.account?.balance ?? 0,
        pending: check.account?.pendingDays ?? 0,
        available: check.account?.available ?? 0,
        allowed: check.result.allowed,
        problems: check.result.problems,
      };
    });
  }

  submit(actor: string, input: unknown): Promise<LeaveRequestDto> {
    const request = parse(submitLeaveRequest, input);
    return this.#uow.write(actor, (tx) => {
      const check = this.#check(tx, request);
      if (!check.result.allowed || !check.account) {
        throw new LeaveRequestRejectedError(check.result.problems);
      }
      check.account.reserve(check.result.workingDays);
      const leave = LeaveRequest.submit({ ...request, workingDays: check.result.workingDays }, actor, tx.now);
      tx.leaveRequests.add(leave);
      tx.save();
      return toLeaveRequestDto(leave, check.employee.employeeNumber, check.leaveType.code);
    });
  }

  approve(actor: string, id: number, input: unknown): Promise<LeaveRequestDto> {
    const { comment } = parse(approveLeaveRequest, input);
    return this.#uow.write(actor, (tx) => {
      const request = load(tx, id);
      const account = accountFor(tx, request);
      const leaveType = found(tx.leaveTypes.get(request.leaveTypeId), LeaveTypeEntity, request.leaveTypeId);
      request.approve(actor, comment, tx.now);
      account.take(request.id, request.workingDays, request.startDate, leaveType.rules, tx.now);
      return detailOf(tx, request);
    });
  }

  reject(actor: string, id: number, input: unknown): Promise<LeaveRequestDto> {
    const { reason } = parse(rejectLeaveRequest, input);
    return this.#uow.write(actor, (tx) => {
      const request = load(tx, id);
      const account = accountFor(tx, request);
      request.reject(actor, reason, tx.now);
      account.release(request.workingDays);
      return detailOf(tx, request);
    });
  }

  cancel(actor: string, id: number, input: unknown): Promise<LeaveRequestDto> {
    const { reason } = parse(cancelLeaveRequest, input);
    return this.#uow.write(actor, (tx) => {
      const request = load(tx, id);
      const account = accountFor(tx, request);
      const previous = request.cancel(actor, reason, dateOf(tx.now), tx.now);
      if (previous === "Approved") {
        account.restoreDays(request.id, request.workingDays, request.startDate, tx.now);
      } else {
        account.release(request.workingDays);
      }
      return detailOf(tx, request);
    });
  }

  #check(tx: Tx, range: Range): RequestCheck {
    const employee = found(tx.employees.get(range.employeeId), EmployeeEntity, range.employeeId);
    const leaveType = found(tx.leaveTypes.get(range.leaveTypeId), LeaveTypeEntity, range.leaveTypeId);
    const account = tx.leaveAccounts.find(range.employeeId, range.leaveTypeId);
    const days = calendarFor(tx.holidays, range.startDate, range.endDate).breakdown(range.startDate, range.endDate);
    const result = this.#evaluator.evaluate({
      employeeIsActive: employee.isActive,
      employeeStartDate: employee.startDate,
      leaveTypeIsActive: leaveType.isActive,
      leaveTypeCode: leaveType.code,
      startDate: range.startDate,
      endDate: range.endDate,
      days,
      available: account?.available ?? 0,
      otherRequests: tx.leaveRequests.openOverlapping(range.employeeId, range.startDate, range.endDate),
    });
    return { employee, leaveType, account, days, result };
  }
}
