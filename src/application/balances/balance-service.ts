import { z } from "zod";
import { LedgerEntryKinds, type LedgerEntryKind } from "../../domain/accounts/ledger-entry.js";
import { LedgerStatement } from "../../domain/accounts/ledger-statement.js";
import { dateOf, yearOf, type DateOnly } from "../../domain/common/dates.js";
import { YearMonth } from "../../domain/common/year-month.js";
import { pageOf, type Paged } from "../common/paging.js";
import { checkDateRange, pagingShape, parse, query } from "../common/validation.js";
import { EmployeeEntity } from "../employees/employee-service.js";
import { LeaveTypeEntity } from "../leave-types/leave-type-service.js";
import { found, type AppUnitOfWork } from "../repositories.js";

export interface LeaveBalanceDto {
  leaveTypeId: number;
  leaveTypeCode: string;
  leaveTypeName: string;
  balance: number;
  pending: number;
  available: number;
  accruedInYear: number;
  takenInYear: number;
  forfeitedInYear: number;
  expiredInYear: number;
  carriedOver: number;
  carryOverExpiresOn: DateOnly | null;
  lastAccruedMonth: string | null;
  isLow: boolean;
}

export interface EmployeeBalancesDto {
  employeeId: number;
  employeeNumber: string;
  displayName: string;
  asOf: DateOnly;
  year: number;
  balances: LeaveBalanceDto[];
}

export interface LedgerAccountDto {
  leaveTypeId: number;
  leaveTypeCode: string;
  openingBalance: number;
  closingBalance: number;
}

export interface LedgerLineDto {
  entryId: number;
  leaveTypeId: number;
  leaveTypeCode: string;
  kind: LedgerEntryKind;
  days: number;
  effectiveDate: DateOnly;
  period: string | null;
  leaveRequestId: number | null;
  description: string;
  postedAt: Date;
  runningBalance: number;
}

export interface LedgerDto {
  employeeId: number;
  from: DateOnly | null;
  to: DateOnly | null;
  accounts: LedgerAccountDto[];
  entries: Paged<LedgerLineDto>;
}

export const balanceQuery = z.object({ year: query.integer(YearMonth.MinYear, YearMonth.MaxYear) });

export const ledgerQuery = z
  .object({
    leaveTypeId: query.id(),
    kind: query.oneOf(LedgerEntryKinds),
    from: query.date(),
    to: query.date(),
    ...pagingShape,
  })
  .superRefine((value, ctx) => checkDateRange(value.from, value.to, ctx, "to", "from"));

function compareLines(a: LedgerLineDto, b: LedgerLineDto): number {
  if (a.effectiveDate !== b.effectiveDate) {
    return a.effectiveDate < b.effectiveDate ? -1 : 1;
  }
  return a.postedAt.getTime() - b.postedAt.getTime() || a.entryId - b.entryId;
}

export class BalanceService {
  readonly #uow: AppUnitOfWork;

  constructor(uow: AppUnitOfWork) {
    this.#uow = uow;
  }

  /** Every active leave type, plus inactive ones the employee still has an account for. */
  balances(employeeId: number, input: unknown): EmployeeBalancesDto {
    const filter = parse(balanceQuery, input);
    return this.#uow.read((tx) => {
      const employee = found(tx.employees.get(employeeId), EmployeeEntity, employeeId);
      const today = dateOf(tx.now);
      const year = filter.year ?? yearOf(today);
      const accounts = new Map(tx.leaveAccounts.forEmployee(employeeId).map((a) => [a.leaveTypeId, a]));
      const balances = tx.leaveTypes
        .all()
        .filter((type) => type.isActive || accounts.has(type.id))
        .map((type): LeaveBalanceDto => {
          const account = accounts.get(type.id);
          const totals = LedgerStatement.totalsFor(account?.entries ?? [], year);
          const balance = account?.balance ?? 0;
          return {
            leaveTypeId: type.id,
            leaveTypeCode: type.code,
            leaveTypeName: type.name,
            balance,
            pending: account?.pendingDays ?? 0,
            available: account?.available ?? 0,
            accruedInYear: totals.accrued,
            takenInYear: totals.taken,
            forfeitedInYear: totals.forfeited,
            expiredInYear: totals.expired,
            carriedOver: account?.carriedOverDays ?? 0,
            carryOverExpiresOn: account?.carryOverExpiresOn ?? null,
            lastAccruedMonth: account?.lastAccruedMonth?.toString() ?? null,
            isLow: type.rules.isLow(balance),
          };
        });
      return { employeeId: employee.id, employeeNumber: employee.employeeNumber, displayName: employee.displayName, asOf: today, year, balances };
    });
  }

  ledger(employeeId: number, input: unknown): LedgerDto {
    const filter = parse(ledgerQuery, input);
    return this.#uow.read((tx) => {
      const employee = found(tx.employees.get(employeeId), EmployeeEntity, employeeId);
      if (filter.leaveTypeId !== undefined) {
        found(tx.leaveTypes.get(filter.leaveTypeId), LeaveTypeEntity, filter.leaveTypeId);
      }
      const codes = new Map(tx.leaveTypes.all().map((type) => [type.id, type.code]));
      const accounts = tx.leaveAccounts
        .forEmployee(employee.id, filter.leaveTypeId)
        .map((account) => ({ account, code: codes.get(account.leaveTypeId) ?? "" }))
        .sort((a, b) => (a.code < b.code ? -1 : a.code > b.code ? 1 : 0));

      const summaries: LedgerAccountDto[] = [];
      const lines: LedgerLineDto[] = [];
      for (const { account, code } of accounts) {
        const statement = LedgerStatement.build(account.entries, filter);
        summaries.push({
          leaveTypeId: account.leaveTypeId,
          leaveTypeCode: code,
          openingBalance: statement.openingBalance,
          closingBalance: statement.closingBalance,
        });
        for (const { entry, runningBalance } of statement.lines) {
          lines.push({
            entryId: entry.id,
            leaveTypeId: account.leaveTypeId,
            leaveTypeCode: code,
            kind: entry.kind,
            days: entry.days,
            effectiveDate: entry.effectiveDate,
            period: entry.period === null ? null : YearMonth.fromKey(entry.period).toString(),
            leaveRequestId: entry.leaveRequestId,
            description: entry.description,
            postedAt: entry.postedAt,
            runningBalance,
          });
        }
      }
      return {
        employeeId: employee.id,
        from: filter.from ?? null,
        to: filter.to ?? null,
        accounts: summaries,
        entries: pageOf(lines.sort(compareLines), filter),
      };
    });
  }
}
