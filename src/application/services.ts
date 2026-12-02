import { AccrualService } from "./accruals/accrual-service.js";
import { AuditService } from "./audit/audit-service.js";
import { BalanceService } from "./balances/balance-service.js";
import type { Clock } from "./common/ports.js";
import { EmployeeService } from "./employees/employee-service.js";
import { HolidayService } from "./holidays/holiday-service.js";
import { LeaveTypeService } from "./leave-types/leave-type-service.js";
import type { AppUnitOfWork, Repositories } from "./repositories.js";
import { LeaveRequestService } from "./requests/leave-request-service.js";

export interface Services {
  employees: EmployeeService;
  leaveTypes: LeaveTypeService;
  holidays: HolidayService;
  requests: LeaveRequestService;
  accruals: AccrualService;
  balances: BalanceService;
  audit: AuditService<Repositories>;
}

export function createServices(uow: AppUnitOfWork, clock: Clock): Services {
  return {
    employees: new EmployeeService(uow, clock),
    leaveTypes: new LeaveTypeService(uow),
    holidays: new HolidayService(uow),
    requests: new LeaveRequestService(uow),
    accruals: new AccrualService(uow),
    balances: new BalanceService(uow),
    audit: new AuditService(uow),
  };
}
