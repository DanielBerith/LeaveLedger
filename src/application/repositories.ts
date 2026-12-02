import type { LeaveAccount } from "../domain/accounts/leave-account.js";
import type { AccrualRun, AccrualTrigger } from "../domain/accruals/accrual-run.js";
import type { DateOnly } from "../domain/common/dates.js";
import { NotFoundError } from "../domain/common/errors.js";
import type { Employee } from "../domain/employees/employee.js";
import type { PublicHoliday } from "../domain/holidays/public-holiday.js";
import type { HolidayInRange } from "../domain/holidays/working-day-calendar.js";
import type { LeaveType } from "../domain/leave-types/leave-type.js";
import type { LeaveRequest, LeaveRequestStatus } from "../domain/requests/leave-request.js";
import type { OpenRequest } from "../domain/requests/leave-request-evaluator.js";
import type { AuditRepositories } from "./audit/audit-service.js";
import type { PageRequest, Paged } from "./common/paging.js";
import type { UnitOfWork } from "./common/ports.js";

export interface EmployeeFilter extends PageRequest {
  search?: string | undefined;
  department?: string | undefined;
  isActive?: boolean | undefined;
  startedFrom?: DateOnly | undefined;
  startedTo?: DateOnly | undefined;
}

export interface EmployeeRepository {
  get(id: number): Employee | undefined;
  numberTaken(employeeNumber: string): boolean;
  emailTaken(email: string, exceptEmployeeId: number | null): boolean;
  list(filter: EmployeeFilter): Paged<Employee>;
  all(): Employee[];
  add(employee: Employee): Employee;
}

export interface LeaveTypeFilter extends PageRequest {
  search?: string | undefined;
  isActive?: boolean | undefined;
}

export interface LeaveTypeRepository {
  get(id: number): LeaveType | undefined;
  codeTaken(code: string): boolean;
  list(filter: LeaveTypeFilter): Paged<LeaveType>;
  all(): LeaveType[];
  add(leaveType: LeaveType): LeaveType;
}

export interface HolidayFilter extends PageRequest {
  year?: number | undefined;
  from?: DateOnly | undefined;
  to?: DateOnly | undefined;
  search?: string | undefined;
}

export interface HolidayRepository {
  get(id: number): PublicHoliday | undefined;
  dateTaken(date: DateOnly, exceptId: number | null): boolean;
  list(filter: HolidayFilter): Paged<PublicHoliday>;
  between(from: DateOnly, to: DateOnly): HolidayInRange[];
  add(holiday: PublicHoliday): PublicHoliday;
  remove(holiday: PublicHoliday): void;
}

export interface LeaveAccountRepository {
  find(employeeId: number, leaveTypeId: number): LeaveAccount | undefined;
  forEmployee(employeeId: number, leaveTypeId?: number): LeaveAccount[];
  all(): LeaveAccount[];
  add(account: LeaveAccount): LeaveAccount;
}

export interface LeaveRequestFilter extends PageRequest {
  employeeId?: number | undefined;
  leaveTypeId?: number | undefined;
  status?: LeaveRequestStatus | undefined;
  from?: DateOnly | undefined;
  to?: DateOnly | undefined;
}

export interface LeaveRequestListItem {
  request: LeaveRequest;
  employeeNumber: string;
  leaveTypeCode: string;
}

export interface LeaveRequestRepository {
  get(id: number): LeaveRequest | undefined;
  list(filter: LeaveRequestFilter): Paged<LeaveRequestListItem>;
  /** The employee's submitted and approved requests that share a day with the range. */
  openOverlapping(employeeId: number, startDate: DateOnly, endDate: DateOnly): OpenRequest[];
  add(request: LeaveRequest): LeaveRequest;
}

export interface AccrualRunFilter extends PageRequest {
  year?: number | undefined;
  trigger?: AccrualTrigger | undefined;
}

export interface AccrualRunRepository {
  get(id: number): AccrualRun | undefined;
  list(filter: AccrualRunFilter): Paged<AccrualRun>;
  /** The latest processed month as yyyymm. */
  lastPeriod(): number | null;
  add(run: AccrualRun): AccrualRun;
}

export interface Repositories extends AuditRepositories {
  employees: EmployeeRepository;
  leaveTypes: LeaveTypeRepository;
  holidays: HolidayRepository;
  leaveAccounts: LeaveAccountRepository;
  leaveRequests: LeaveRequestRepository;
  accrualRuns: AccrualRunRepository;
}

export type AppUnitOfWork = UnitOfWork<Repositories>;

export function found<T>(value: T | undefined, entityName: string, id: number): T {
  if (value === undefined) {
    throw new NotFoundError(entityName, id);
  }
  return value;
}
