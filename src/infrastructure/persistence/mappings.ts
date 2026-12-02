import { LeaveAccount } from "../../domain/accounts/leave-account.js";
import { LedgerEntry, type LedgerEntryKind } from "../../domain/accounts/ledger-entry.js";
import { AccrualRun, type AccrualTrigger } from "../../domain/accruals/accrual-run.js";
import { Employee } from "../../domain/employees/employee.js";
import { PublicHoliday } from "../../domain/holidays/public-holiday.js";
import { LeaveType } from "../../domain/leave-types/leave-type.js";
import { LeaveRequest, type LeaveRequestStatus } from "../../domain/requests/leave-request.js";
import type { AggregateMapping, ChildMapping } from "./change-tracker.js";
import { accrualRuns, employees, holidays, leaveAccounts, leaveRequests, leaveTypes, ledgerEntries } from "./schema.js";

type LeaveTypeRow = typeof leaveTypes.$inferSelect;
type AccountRow = typeof leaveAccounts.$inferSelect;
type EntryRow = typeof ledgerEntries.$inferSelect;
type RequestRow = typeof leaveRequests.$inferSelect;
type RunRow = typeof accrualRuns.$inferSelect;

function iso(moment: Date | null): string | null {
  return moment === null ? null : moment.toISOString();
}

function moment(value: string | null): Date | null {
  return value === null ? null : new Date(value);
}

export const employeeMapping: AggregateMapping<Employee> = {
  entityType: "Employee",
  table: employees,
  row: (e) => ({
    employeeNumber: e.employeeNumber,
    displayName: e.displayName,
    email: e.email,
    department: e.department,
    startDate: e.startDate,
    isActive: e.isActive,
  }),
};

export const leaveTypeMapping: AggregateMapping<LeaveType> = {
  entityType: "LeaveType",
  table: leaveTypes,
  row: (t) => ({ code: t.code, name: t.name, ...t.rules.toSettings(), isActive: t.isActive }),
};

export function restoreLeaveType(row: LeaveTypeRow): LeaveType {
  return LeaveType.restore({
    id: row.id,
    version: row.version,
    code: row.code,
    name: row.name,
    rules: {
      monthlyAccrualRate: row.monthlyAccrualRate,
      carryOverLimit: row.carryOverLimit,
      carryOverExpiryMonths: row.carryOverExpiryMonths,
      lowBalanceThreshold: row.lowBalanceThreshold,
    },
    isActive: row.isActive,
  });
}

export const holidayMapping: AggregateMapping<PublicHoliday> = {
  entityType: "PublicHoliday",
  table: holidays,
  row: (h) => ({ date: h.date, name: h.name }),
};

const entryMapping: ChildMapping<LeaveAccount> = {
  entityType: "LedgerEntry",
  table: ledgerEntries,
  rows: (account) =>
    account.entries.map((entry) => ({
      entity: entry,
      row: {
        leaveAccountId: account.id,
        kind: entry.kind,
        days: entry.days,
        effectiveDate: entry.effectiveDate,
        period: entry.period,
        leaveRequestId: entry.leaveRequestId,
        description: entry.description,
        postedAt: entry.postedAt.toISOString(),
      },
    })),
};

export const accountMapping: AggregateMapping<LeaveAccount> = {
  entityType: "LeaveAccount",
  table: leaveAccounts,
  row: (a) => ({
    employeeId: a.employeeId,
    leaveTypeId: a.leaveTypeId,
    balance: a.balance,
    pendingDays: a.pendingDays,
    lastAccruedPeriod: a.lastAccruedPeriod,
    closedThroughYear: a.closedThroughYear,
    carriedOverDays: a.carriedOverDays,
    carryOverExpiresOn: a.carryOverExpiresOn,
  }),
  children: [entryMapping],
};

export function restoreAccount(row: AccountRow, entries: readonly EntryRow[]): LeaveAccount {
  return LeaveAccount.restore(
    row,
    entries.map((entry) =>
      LedgerEntry.restore({
        id: entry.id,
        kind: entry.kind as LedgerEntryKind,
        days: entry.days,
        effectiveDate: entry.effectiveDate,
        period: entry.period,
        leaveRequestId: entry.leaveRequestId,
        description: entry.description,
        postedAt: new Date(entry.postedAt),
      }),
    ),
  );
}

export const requestMapping: AggregateMapping<LeaveRequest> = {
  entityType: "LeaveRequest",
  table: leaveRequests,
  row: (r) => ({
    employeeId: r.employeeId,
    leaveTypeId: r.leaveTypeId,
    startDate: r.startDate,
    endDate: r.endDate,
    workingDays: r.workingDays,
    reason: r.reason,
    status: r.status,
    submittedBy: r.submittedBy,
    submittedAt: r.submittedAt.toISOString(),
    decidedBy: r.decidedBy,
    decidedAt: iso(r.decidedAt),
    decisionComment: r.decisionComment,
    cancelledBy: r.cancelledBy,
    cancelledAt: iso(r.cancelledAt),
    cancellationReason: r.cancellationReason,
  }),
};

export function restoreRequest(row: RequestRow): LeaveRequest {
  return LeaveRequest.restore({
    ...row,
    status: row.status as LeaveRequestStatus,
    submittedAt: new Date(row.submittedAt),
    decidedAt: moment(row.decidedAt),
    cancelledAt: moment(row.cancelledAt),
  });
}

export const runMapping: AggregateMapping<AccrualRun> = {
  entityType: "AccrualRun",
  table: accrualRuns,
  row: (r) => ({ period: r.period, trigger: r.trigger, runBy: r.runBy, ranAt: r.ranAt.toISOString(), ...r.counts }),
};

export function restoreRun(row: RunRow): AccrualRun {
  return AccrualRun.restore({ ...row, trigger: row.trigger as AccrualTrigger, ranAt: new Date(row.ranAt) });
}
