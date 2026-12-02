import type { DateOnly } from "../common/dates.js";
import { AggregateRoot, type DomainEvent } from "../common/entity.js";
import { BusinessRuleError } from "../common/errors.js";
import { Guard } from "../common/guard.js";
import { LeaveDays } from "../common/leave-days.js";
import { YearMonth } from "../common/year-month.js";
import { AccrualRules, type CarryOverOutcome } from "../leave-types/accrual-rules.js";
import { LedgerEntry, type LedgerEntryKind } from "./ledger-entry.js";

export interface LeaveBalanceLow extends DomainEvent {
  readonly type: "LeaveBalanceLow";
  readonly employeeId: number;
  readonly leaveTypeId: number;
  readonly balance: number;
  readonly threshold: number;
}

export interface LeaveAccountState {
  id: number;
  version: number;
  employeeId: number;
  leaveTypeId: number;
  balance: number;
  pendingDays: number;
  lastAccruedPeriod: number | null;
  closedThroughYear: number | null;
  carriedOverDays: number;
  carryOverExpiresOn: DateOnly | null;
}

/** One employee's balance of one leave type. Every change to it is a ledger entry. */
export class LeaveAccount extends AggregateRoot {
  readonly employeeId: number;
  readonly leaveTypeId: number;
  #balance: number;
  #pendingDays: number;
  #lastAccruedPeriod: number | null;
  #closedThroughYear: number | null;
  #carriedOverDays: number;
  #carryOverExpiresOn: DateOnly | null;
  readonly #entries: LedgerEntry[];

  private constructor(state: LeaveAccountState, entries: LedgerEntry[]) {
    super(state.id, state.version);
    this.employeeId = state.employeeId;
    this.leaveTypeId = state.leaveTypeId;
    this.#balance = state.balance;
    this.#pendingDays = state.pendingDays;
    this.#lastAccruedPeriod = state.lastAccruedPeriod;
    this.#closedThroughYear = state.closedThroughYear;
    this.#carriedOverDays = state.carriedOverDays;
    this.#carryOverExpiresOn = state.carryOverExpiresOn;
    this.#entries = entries;
  }

  static open(employeeId: number, leaveTypeId: number): LeaveAccount {
    return new LeaveAccount(
      {
        id: 0,
        version: 0,
        employeeId,
        leaveTypeId,
        balance: 0,
        pendingDays: 0,
        lastAccruedPeriod: null,
        closedThroughYear: null,
        carriedOverDays: 0,
        carryOverExpiresOn: null,
      },
      [],
    );
  }

  static restore(state: LeaveAccountState, entries: LedgerEntry[]): LeaveAccount {
    return new LeaveAccount(state, entries);
  }

  get balance(): number { return this.#balance; }
  get pendingDays(): number { return this.#pendingDays; }
  get available(): number { return LeaveDays.round(this.#balance - this.#pendingDays); }
  /** The last accrued month as yyyymm. */
  get lastAccruedPeriod(): number | null { return this.#lastAccruedPeriod; }
  get closedThroughYear(): number | null { return this.#closedThroughYear; }
  get carriedOverDays(): number { return this.#carriedOverDays; }
  /** When unused carried-over days expire; cleared once the expiry has been processed. */
  get carryOverExpiresOn(): DateOnly | null { return this.#carryOverExpiresOn; }
  get entries(): readonly LedgerEntry[] { return this.#entries; }

  get lastAccruedMonth(): YearMonth | null {
    return this.#lastAccruedPeriod === null ? null : YearMonth.fromKey(this.#lastAccruedPeriod);
  }

  hasAccrued(month: YearMonth): boolean {
    return this.#lastAccruedPeriod !== null && month.key <= this.#lastAccruedPeriod;
  }

  isYearClosed(year: number): boolean {
    return this.#closedThroughYear !== null && this.#closedThroughYear >= year;
  }

  /** A year can be closed once, and not after a later year has started accruing. */
  canCloseYear(year: number): boolean {
    const last = this.lastAccruedMonth;
    return !this.isYearClosed(year) && (last === null || last.year <= year);
  }

  hasOpenYearBefore(month: YearMonth): boolean {
    const last = this.lastAccruedMonth;
    return last !== null && last.year < month.year && !this.isYearClosed(last.year);
  }

  accrue(month: YearMonth, days: number, now: Date): LedgerEntry {
    Guard.positiveDays(days, "Accrued days");
    if (this.hasAccrued(month)) {
      throw new BusinessRuleError(
        "already_accrued",
        `Leave has already been accrued up to ${String(this.lastAccruedMonth)}; ${String(month)} cannot be accrued again.`,
      );
    }
    if (this.isYearClosed(month.year)) {
      throw new BusinessRuleError("year_closed", `The year ${month.year} has been closed for this account.`);
    }
    if (this.hasOpenYearBefore(month)) {
      throw new BusinessRuleError(
        "previous_year_open",
        `The year ${this.lastAccruedMonth?.year} must be closed before ${String(month)} can be accrued.`,
      );
    }
    this.#lastAccruedPeriod = month.key;
    return this.#post("Accrual", days, month.lastDay, month, null, `Accrual for ${String(month)}`, now);
  }

  reserve(days: number): void {
    Guard.positiveDays(days, "Requested days");
    if (days > this.available) {
      throw new BusinessRuleError(
        "insufficient_balance",
        `${LeaveDays.format(days)} days are needed but only ${LeaveDays.format(this.available)} are available.`,
      );
    }
    this.#pendingDays = LeaveDays.round(this.#pendingDays + days);
  }

  release(days: number): void {
    Guard.positiveDays(days, "Released days");
    if (days > this.#pendingDays) {
      throw new Error(`Cannot release ${LeaveDays.format(days)} days; only ${LeaveDays.format(this.#pendingDays)} are pending.`);
    }
    this.#pendingDays = LeaveDays.round(this.#pendingDays - days);
  }

  take(leaveRequestId: number, days: number, leaveStart: DateOnly, rules: AccrualRules, now: Date): LedgerEntry {
    Guard.positiveDays(days, "Taken days");
    if (days > this.#pendingDays) {
      throw new Error(`Only ${LeaveDays.format(this.#pendingDays)} days are pending; ${LeaveDays.format(days)} cannot be taken.`);
    }
    if (days > this.#balance) {
      throw new BusinessRuleError(
        "insufficient_balance",
        `${LeaveDays.format(days)} days are needed but the balance is only ${LeaveDays.format(this.#balance)}.`,
      );
    }
    this.#pendingDays = LeaveDays.round(this.#pendingDays - days);
    const before = this.#balance;
    const entry = this.#post("Taken", -days, leaveStart, null, leaveRequestId, `Leave request ${leaveRequestId}`, now);
    this.#raiseIfLow(before, rules, now);
    return entry;
  }

  restoreDays(leaveRequestId: number, days: number, leaveStart: DateOnly, now: Date): LedgerEntry {
    Guard.positiveDays(days, "Restored days");
    return this.#post("Restored", days, leaveStart, null, leaveRequestId, `Leave request ${leaveRequestId} cancelled`, now);
  }

  closeYear(year: number, rules: AccrualRules, now: Date): CarryOverOutcome {
    if (!this.canCloseYear(year)) {
      throw new BusinessRuleError("year_already_closed", `The year ${year} cannot be closed for this account again.`);
    }
    const before = this.#balance;
    const outcome = rules.carryOver(year, this.#balance);
    if (outcome.forfeited > 0) {
      const december = new YearMonth(year, 12);
      this.#post("Forfeited", -outcome.forfeited, december.lastDay, december, null, `Above the carry-over limit at the end of ${year}`, now);
    }
    this.#closedThroughYear = year;
    this.#carriedOverDays = outcome.carried;
    this.#carryOverExpiresOn = outcome.expiresOn;
    this.#raiseIfLow(before, rules, now);
    return outcome;
  }

  /** Leave starting between 1 January and the expiry date uses carried-over days first. */
  expireCarryOver(asOf: DateOnly, rules: AccrualRules, now: Date): number {
    const expiresOn = this.#carryOverExpiresOn;
    if (expiresOn === null || expiresOn > asOf) {
      return 0;
    }
    const yearStart = `${expiresOn.slice(0, 4)}-01-01`;
    const used = -this.#entries
      .filter((e) => e.isLeaveMovement && e.effectiveDate >= yearStart && e.effectiveDate <= expiresOn)
      .reduce((total, e) => LeaveDays.round(total + e.days), 0);
    const expired = AccrualRules.expiringDays(this.#carriedOverDays, used, this.#balance);
    this.#carryOverExpiresOn = null;
    if (expired <= 0) {
      return 0;
    }
    const before = this.#balance;
    const fromYear = Number(expiresOn.slice(0, 4)) - 1;
    this.#post("Expired", -expired, expiresOn, YearMonth.of(expiresOn), null, `Carried-over days from ${fromYear} not used by ${expiresOn}`, now);
    this.#raiseIfLow(before, rules, now);
    return expired;
  }

  #post(
    kind: LedgerEntryKind,
    days: number,
    effectiveDate: DateOnly,
    period: YearMonth | null,
    leaveRequestId: number | null,
    description: string,
    postedAt: Date,
  ): LedgerEntry {
    const entry = LedgerEntry.create({ kind, days, effectiveDate, period: period?.key ?? null, leaveRequestId, description, postedAt });
    this.#entries.push(entry);
    this.#balance = LeaveDays.round(this.#balance + days);
    return entry;
  }

  #raiseIfLow(before: number, rules: AccrualRules, now: Date): void {
    const threshold = rules.lowBalanceThreshold;
    if (threshold === null || rules.isLow(before) || !rules.isLow(this.#balance)) {
      return;
    }
    const { employeeId, leaveTypeId } = this;
    const balance = this.#balance;
    this.raise((): LeaveBalanceLow => ({ type: "LeaveBalanceLow", employeeId, leaveTypeId, balance, threshold, occurredAt: now }));
  }
}
