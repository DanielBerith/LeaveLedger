import { and, asc, desc, eq, gte, inArray, lte, max, ne, or, type SQL } from "drizzle-orm";
import { paged, pageWindow, type Paged } from "../../application/common/paging.js";
import type {
  AccrualRunFilter,
  AccrualRunRepository,
  EmployeeFilter,
  EmployeeRepository,
  HolidayFilter,
  HolidayRepository,
  LeaveAccountRepository,
  LeaveRequestFilter,
  LeaveRequestListItem,
  LeaveRequestRepository,
  LeaveTypeFilter,
  LeaveTypeRepository,
  Repositories,
} from "../../application/repositories.js";
import type { LeaveAccount } from "../../domain/accounts/leave-account.js";
import type { AccrualRun } from "../../domain/accruals/accrual-run.js";
import type { DateOnly } from "../../domain/common/dates.js";
import { YearMonth } from "../../domain/common/year-month.js";
import { Employee } from "../../domain/employees/employee.js";
import { PublicHoliday } from "../../domain/holidays/public-holiday.js";
import type { HolidayInRange } from "../../domain/holidays/working-day-calendar.js";
import type { LeaveType } from "../../domain/leave-types/leave-type.js";
import type { LeaveRequest, LeaveRequestStatus } from "../../domain/requests/leave-request.js";
import type { OpenRequest } from "../../domain/requests/leave-request-evaluator.js";
import { SqliteAuditRepository } from "./audit-repository.js";
import {
  accountMapping,
  employeeMapping,
  holidayMapping,
  leaveTypeMapping,
  requestMapping,
  restoreAccount,
  restoreLeaveType,
  restoreRequest,
  restoreRun,
  runMapping,
} from "./mappings.js";
import { contains, countRows, equalsIgnoringCase, Repository } from "./repository.js";
import { accrualRuns, employees, holidays, leaveAccounts, leaveRequests, leaveTypes, ledgerEntries } from "./schema.js";
import type { RepositoryContext } from "./unit-of-work.js";

function where(conditions: (SQL | undefined)[]): SQL | undefined {
  const present = conditions.filter((c): c is SQL => c !== undefined);
  return present.length > 0 ? and(...present) : undefined;
}

export class SqliteEmployeeRepository extends Repository<Employee> implements EmployeeRepository {
  protected readonly mapping = employeeMapping;

  get(id: number): Employee | undefined {
    const row = this.db.select().from(employees).where(eq(employees.id, id)).get();
    return row ? this.loaded(row.id, () => Employee.restore(row)) : undefined;
  }

  numberTaken(employeeNumber: string): boolean {
    return countRows(this.db, employees, equalsIgnoringCase(employees.employeeNumber, employeeNumber)) > 0;
  }

  emailTaken(email: string, exceptEmployeeId: number | null): boolean {
    const filter = where([equalsIgnoringCase(employees.email, email), exceptEmployeeId === null ? undefined : ne(employees.id, exceptEmployeeId)]);
    return countRows(this.db, employees, filter) > 0;
  }

  list(filter: EmployeeFilter): Paged<Employee> {
    const search = filter.search;
    const condition = where([
      search ? or(contains(employees.displayName, search), contains(employees.employeeNumber, search), contains(employees.email, search)) : undefined,
      filter.department ? equalsIgnoringCase(employees.department, filter.department) : undefined,
      filter.isActive === undefined ? undefined : eq(employees.isActive, filter.isActive),
      filter.startedFrom ? gte(employees.startDate, filter.startedFrom) : undefined,
      filter.startedTo ? lte(employees.startDate, filter.startedTo) : undefined,
    ]);
    const { page, size, offset } = pageWindow(filter);
    const rows = this.db.select().from(employees).where(condition).orderBy(asc(employees.employeeNumber)).limit(size).offset(offset).all();
    const items = rows.map((row) => this.loaded(row.id, () => Employee.restore(row)));
    return paged(items, page, size, countRows(this.db, employees, condition));
  }

  all(): Employee[] {
    return this.db
      .select()
      .from(employees)
      .orderBy(asc(employees.id))
      .all()
      .map((row) => this.loaded(row.id, () => Employee.restore(row)));
  }
}

export class SqliteLeaveTypeRepository extends Repository<LeaveType> implements LeaveTypeRepository {
  protected readonly mapping = leaveTypeMapping;

  get(id: number): LeaveType | undefined {
    const row = this.db.select().from(leaveTypes).where(eq(leaveTypes.id, id)).get();
    return row ? this.loaded(row.id, () => restoreLeaveType(row)) : undefined;
  }

  codeTaken(code: string): boolean {
    return countRows(this.db, leaveTypes, equalsIgnoringCase(leaveTypes.code, code)) > 0;
  }

  list(filter: LeaveTypeFilter): Paged<LeaveType> {
    const search = filter.search;
    const condition = where([
      search ? or(contains(leaveTypes.code, search), contains(leaveTypes.name, search)) : undefined,
      filter.isActive === undefined ? undefined : eq(leaveTypes.isActive, filter.isActive),
    ]);
    const { page, size, offset } = pageWindow(filter);
    const rows = this.db.select().from(leaveTypes).where(condition).orderBy(asc(leaveTypes.code)).limit(size).offset(offset).all();
    const items = rows.map((row) => this.loaded(row.id, () => restoreLeaveType(row)));
    return paged(items, page, size, countRows(this.db, leaveTypes, condition));
  }

  all(): LeaveType[] {
    return this.db
      .select()
      .from(leaveTypes)
      .orderBy(asc(leaveTypes.code))
      .all()
      .map((row) => this.loaded(row.id, () => restoreLeaveType(row)));
  }
}

export class SqliteHolidayRepository extends Repository<PublicHoliday> implements HolidayRepository {
  protected readonly mapping = holidayMapping;

  get(id: number): PublicHoliday | undefined {
    const row = this.db.select().from(holidays).where(eq(holidays.id, id)).get();
    return row ? this.loaded(row.id, () => PublicHoliday.restore(row)) : undefined;
  }

  dateTaken(date: DateOnly, exceptId: number | null): boolean {
    return countRows(this.db, holidays, where([eq(holidays.date, date), exceptId === null ? undefined : ne(holidays.id, exceptId)])) > 0;
  }

  list(filter: HolidayFilter): Paged<PublicHoliday> {
    const condition = where([
      filter.year === undefined ? undefined : gte(holidays.date, `${filter.year}-01-01`),
      filter.year === undefined ? undefined : lte(holidays.date, `${filter.year}-12-31`),
      filter.from ? gte(holidays.date, filter.from) : undefined,
      filter.to ? lte(holidays.date, filter.to) : undefined,
      filter.search ? contains(holidays.name, filter.search) : undefined,
    ]);
    const { page, size, offset } = pageWindow(filter);
    const rows = this.db.select().from(holidays).where(condition).orderBy(asc(holidays.date)).limit(size).offset(offset).all();
    const items = rows.map((row) => this.loaded(row.id, () => PublicHoliday.restore(row)));
    return paged(items, page, size, countRows(this.db, holidays, condition));
  }

  between(from: DateOnly, to: DateOnly): HolidayInRange[] {
    return this.db
      .select({ date: holidays.date, name: holidays.name })
      .from(holidays)
      .where(and(gte(holidays.date, from), lte(holidays.date, to)))
      .orderBy(asc(holidays.date))
      .all();
  }
}

type AccountRow = typeof leaveAccounts.$inferSelect;

export class SqliteLeaveAccountRepository extends Repository<LeaveAccount> implements LeaveAccountRepository {
  protected readonly mapping = accountMapping;

  find(employeeId: number, leaveTypeId: number): LeaveAccount | undefined {
    return this.#load(and(eq(leaveAccounts.employeeId, employeeId), eq(leaveAccounts.leaveTypeId, leaveTypeId)))[0];
  }

  forEmployee(employeeId: number, leaveTypeId?: number): LeaveAccount[] {
    return this.#load(where([eq(leaveAccounts.employeeId, employeeId), leaveTypeId === undefined ? undefined : eq(leaveAccounts.leaveTypeId, leaveTypeId)]));
  }

  all(): LeaveAccount[] {
    return this.#load(undefined);
  }

  /** Loads the accounts with their ledger entries in posting order. */
  #load(condition: SQL | undefined): LeaveAccount[] {
    const rows = this.db.select().from(leaveAccounts).where(condition).orderBy(asc(leaveAccounts.id)).all();
    if (rows.length === 0) {
      return [];
    }
    const entries = this.db
      .select()
      .from(ledgerEntries)
      .where(
        inArray(
          ledgerEntries.leaveAccountId,
          rows.map((row) => row.id),
        ),
      )
      .orderBy(asc(ledgerEntries.id))
      .all();
    return rows.map((row: AccountRow) =>
      this.loaded(row.id, () =>
        restoreAccount(
          row,
          entries.filter((entry) => entry.leaveAccountId === row.id),
        ),
      ),
    );
  }
}

export class SqliteLeaveRequestRepository extends Repository<LeaveRequest> implements LeaveRequestRepository {
  protected readonly mapping = requestMapping;

  get(id: number): LeaveRequest | undefined {
    const row = this.db.select().from(leaveRequests).where(eq(leaveRequests.id, id)).get();
    return row ? this.loaded(row.id, () => restoreRequest(row)) : undefined;
  }

  list(filter: LeaveRequestFilter): Paged<LeaveRequestListItem> {
    const condition = where([
      filter.employeeId === undefined ? undefined : eq(leaveRequests.employeeId, filter.employeeId),
      filter.leaveTypeId === undefined ? undefined : eq(leaveRequests.leaveTypeId, filter.leaveTypeId),
      filter.status ? eq(leaveRequests.status, filter.status) : undefined,
      filter.from ? gte(leaveRequests.endDate, filter.from) : undefined,
      filter.to ? lte(leaveRequests.startDate, filter.to) : undefined,
    ]);
    const { page, size, offset } = pageWindow(filter);
    const rows = this.db
      .select({ request: leaveRequests, employeeNumber: employees.employeeNumber, leaveTypeCode: leaveTypes.code })
      .from(leaveRequests)
      .innerJoin(employees, eq(employees.id, leaveRequests.employeeId))
      .innerJoin(leaveTypes, eq(leaveTypes.id, leaveRequests.leaveTypeId))
      .where(condition)
      .orderBy(desc(leaveRequests.startDate), desc(leaveRequests.id))
      .limit(size)
      .offset(offset)
      .all();
    const items = rows.map(({ request, employeeNumber, leaveTypeCode }) => ({
      request: this.loaded(request.id, () => restoreRequest(request)),
      employeeNumber,
      leaveTypeCode,
    }));
    return paged(items, page, size, countRows(this.db, leaveRequests, condition));
  }

  openOverlapping(employeeId: number, startDate: DateOnly, endDate: DateOnly): OpenRequest[] {
    const open: LeaveRequestStatus[] = ["Submitted", "Approved"];
    return this.db
      .select({ id: leaveRequests.id, startDate: leaveRequests.startDate, endDate: leaveRequests.endDate, status: leaveRequests.status })
      .from(leaveRequests)
      .where(
        and(
          eq(leaveRequests.employeeId, employeeId),
          inArray(leaveRequests.status, open),
          lte(leaveRequests.startDate, endDate),
          gte(leaveRequests.endDate, startDate),
        ),
      )
      .all()
      .map((row) => ({ ...row, status: row.status as LeaveRequestStatus }));
  }
}

export class SqliteAccrualRunRepository extends Repository<AccrualRun> implements AccrualRunRepository {
  protected readonly mapping = runMapping;

  get(id: number): AccrualRun | undefined {
    const row = this.db.select().from(accrualRuns).where(eq(accrualRuns.id, id)).get();
    return row ? this.loaded(row.id, () => restoreRun(row)) : undefined;
  }

  list(filter: AccrualRunFilter): Paged<AccrualRun> {
    const condition = where([
      filter.year === undefined ? undefined : gte(accrualRuns.period, new YearMonth(filter.year, 1).key),
      filter.year === undefined ? undefined : lte(accrualRuns.period, new YearMonth(filter.year, 12).key),
      filter.trigger ? eq(accrualRuns.trigger, filter.trigger) : undefined,
    ]);
    const { page, size, offset } = pageWindow(filter);
    const rows = this.db.select().from(accrualRuns).where(condition).orderBy(desc(accrualRuns.id)).limit(size).offset(offset).all();
    const items = rows.map((row) => this.loaded(row.id, () => restoreRun(row)));
    return paged(items, page, size, countRows(this.db, accrualRuns, condition));
  }

  lastPeriod(): number | null {
    return this.db.select({ value: max(accrualRuns.period) }).from(accrualRuns).get()?.value ?? null;
  }
}

export function createRepositories(context: RepositoryContext): Repositories {
  return {
    employees: new SqliteEmployeeRepository(context),
    leaveTypes: new SqliteLeaveTypeRepository(context),
    holidays: new SqliteHolidayRepository(context),
    leaveAccounts: new SqliteLeaveAccountRepository(context),
    leaveRequests: new SqliteLeaveRequestRepository(context),
    accrualRuns: new SqliteAccrualRunRepository(context),
    audit: new SqliteAuditRepository(context.db),
  };
}
