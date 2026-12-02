import { daysBetween, type DateOnly } from "../common/dates.js";
import { BusinessRuleError } from "../common/errors.js";
import { LeaveDays } from "../common/leave-days.js";
import { YearMonth } from "../common/year-month.js";

export interface AccrualSettings {
  monthlyAccrualRate: number;
  carryOverLimit: number | null;
  carryOverExpiryMonths: number | null;
  lowBalanceThreshold: number | null;
}

export interface CarryOverOutcome {
  carried: number;
  forfeited: number;
  expiresOn: DateOnly | null;
}

function invalid(message: string): BusinessRuleError {
  return new BusinessRuleError("invalid_leave_type", message);
}

function requireDays(value: number, name: string): void {
  if (!LeaveDays.hasValidScale(value)) {
    throw invalid(`${name} can have at most ${LeaveDays.decimals} decimals.`);
  }
}

/** A null carry-over limit carries the whole balance; a null expiry never expires. */
export class AccrualRules {
  static readonly MaxMonthlyRate = 10;
  static readonly MaxDays = 366;
  static readonly MaxExpiryMonths = 12;

  readonly monthlyAccrualRate: number;
  readonly carryOverLimit: number | null;
  readonly carryOverExpiryMonths: number | null;
  readonly lowBalanceThreshold: number | null;

  private constructor(settings: AccrualSettings) {
    this.monthlyAccrualRate = settings.monthlyAccrualRate;
    this.carryOverLimit = settings.carryOverLimit;
    this.carryOverExpiryMonths = settings.carryOverExpiryMonths;
    this.lowBalanceThreshold = settings.lowBalanceThreshold;
  }

  static create(settings: AccrualSettings): AccrualRules {
    const { monthlyAccrualRate: rate, carryOverLimit: limit, carryOverExpiryMonths: months, lowBalanceThreshold: threshold } = settings;
    if (!(rate > 0) || rate > AccrualRules.MaxMonthlyRate) {
      throw invalid(`The monthly accrual rate must be greater than zero and at most ${LeaveDays.format(AccrualRules.MaxMonthlyRate)} days.`);
    }
    requireDays(rate, "The monthly accrual rate");
    if (limit !== null) {
      if (!(limit >= 0) || limit > AccrualRules.MaxDays) {
        throw invalid(`The carry-over limit must be between 0 and ${LeaveDays.format(AccrualRules.MaxDays)} days.`);
      }
      requireDays(limit, "The carry-over limit");
    }
    if (months !== null) {
      if (!Number.isInteger(months) || months < 1 || months > AccrualRules.MaxExpiryMonths) {
        throw invalid(`Carried-over days must expire after 1 to ${AccrualRules.MaxExpiryMonths} months.`);
      }
      if (limit === 0) {
        throw invalid("An expiry period needs a carry-over limit above zero, because nothing carries over.");
      }
    }
    if (threshold !== null) {
      if (!(threshold >= 0) || threshold > AccrualRules.MaxDays) {
        throw invalid(`The low balance threshold must be between 0 and ${LeaveDays.format(AccrualRules.MaxDays)} days.`);
      }
      requireDays(threshold, "The low balance threshold");
    }
    return new AccrualRules(settings);
  }

  toSettings(): AccrualSettings {
    return {
      monthlyAccrualRate: this.monthlyAccrualRate,
      carryOverLimit: this.carryOverLimit,
      carryOverExpiryMonths: this.carryOverExpiryMonths,
      lowBalanceThreshold: this.lowBalanceThreshold,
    };
  }

  /** Prorated by calendar days for an employee who starts during the month. */
  accrualFor(month: YearMonth, employeeStartDate: DateOnly): number {
    if (employeeStartDate > month.lastDay) {
      return 0;
    }
    if (employeeStartDate <= month.firstDay) {
      return this.monthlyAccrualRate;
    }
    const daysEmployed = daysBetween(employeeStartDate, month.lastDay) + 1;
    return LeaveDays.round((this.monthlyAccrualRate * daysEmployed) / month.daysInMonth);
  }

  carryOver(year: number, balance: number): CarryOverOutcome {
    if (balance <= 0) {
      return { carried: 0, forfeited: 0, expiresOn: null };
    }
    const carried = this.carryOverLimit === null ? balance : Math.min(balance, this.carryOverLimit);
    const expiresOn = carried > 0 && this.carryOverExpiryMonths !== null ? new YearMonth(year + 1, this.carryOverExpiryMonths).lastDay : null;
    return { carried, forfeited: LeaveDays.round(balance - carried), expiresOn };
  }

  /** Leave taken before the expiry date uses carried-over days first. */
  static expiringDays(carried: number, usedBeforeExpiry: number, balance: number): number {
    const unused = LeaveDays.round(carried - Math.max(0, usedBeforeExpiry));
    return Math.max(0, Math.min(unused, balance));
  }

  isLow(balance: number): boolean {
    return this.lowBalanceThreshold !== null && balance < this.lowBalanceThreshold;
  }
}
