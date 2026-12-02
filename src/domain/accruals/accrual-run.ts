import { AggregateRoot } from "../common/entity.js";
import { Guard } from "../common/guard.js";
import { YearMonth } from "../common/year-month.js";
import type { MonthEndResult } from "./month-end-processor.js";

export const AccrualTriggers = ["Manual", "Scheduled"] as const;
export type AccrualTrigger = (typeof AccrualTriggers)[number];

export interface AccrualRunCounts {
  accountsAccrued: number;
  daysAccrued: number;
  alreadyAccrued: number;
  notStarted: number;
  employeesInactive: number;
  previousYearOpen: number;
  accountsClosed: number;
  daysForfeited: number;
  carryOversExpired: number;
  daysExpired: number;
}

export interface AccrualRunState extends AccrualRunCounts {
  id: number;
  version: number;
  period: number;
  trigger: AccrualTrigger;
  runBy: string;
  ranAt: Date;
}

/** A record of one month-end run and what it did. */
export class AccrualRun extends AggregateRoot {
  static readonly RunByMaxLength = 100;

  /** The processed month as yyyymm. */
  readonly period: number;
  readonly trigger: AccrualTrigger;
  readonly runBy: string;
  readonly ranAt: Date;
  readonly counts: AccrualRunCounts;

  private constructor(state: AccrualRunState) {
    super(state.id, state.version);
    this.period = state.period;
    this.trigger = state.trigger;
    this.runBy = state.runBy;
    this.ranAt = state.ranAt;
    this.counts = {
      accountsAccrued: state.accountsAccrued,
      daysAccrued: state.daysAccrued,
      alreadyAccrued: state.alreadyAccrued,
      notStarted: state.notStarted,
      employeesInactive: state.employeesInactive,
      previousYearOpen: state.previousYearOpen,
      accountsClosed: state.accountsClosed,
      daysForfeited: state.daysForfeited,
      carryOversExpired: state.carryOversExpired,
      daysExpired: state.daysExpired,
    };
  }

  static record(result: MonthEndResult, trigger: AccrualTrigger, runBy: string, now: Date): AccrualRun {
    return new AccrualRun({
      id: 0,
      version: 0,
      period: result.month.key,
      trigger,
      runBy: Guard.text(runBy, "Run by", AccrualRun.RunByMaxLength),
      ranAt: now,
      accountsAccrued: result.accrued,
      daysAccrued: result.daysAccrued,
      alreadyAccrued: result.count("AlreadyAccrued"),
      notStarted: result.count("NotStarted"),
      employeesInactive: result.count("EmployeeInactive"),
      previousYearOpen: result.count("PreviousYearOpen"),
      accountsClosed: result.accountsClosed,
      daysForfeited: result.daysForfeited,
      carryOversExpired: result.carryOversExpired,
      daysExpired: result.daysExpired,
    });
  }

  static restore(state: AccrualRunState): AccrualRun {
    return new AccrualRun(state);
  }

  get month(): YearMonth {
    return YearMonth.fromKey(this.period);
  }
}
