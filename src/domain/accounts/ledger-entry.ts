import type { DateOnly } from "../common/dates.js";
import { Entity } from "../common/entity.js";
import { Guard } from "../common/guard.js";

export const LedgerEntryKinds = ["Accrual", "Taken", "Restored", "Forfeited", "Expired"] as const;
export type LedgerEntryKind = (typeof LedgerEntryKinds)[number];

export interface LedgerEntryState {
  id: number;
  kind: LedgerEntryKind;
  days: number;
  effectiveDate: DateOnly;
  period: number | null;
  leaveRequestId: number | null;
  description: string;
  postedAt: Date;
}

/** One movement on a leave account. Days are positive for credits and negative for debits. */
export class LedgerEntry extends Entity {
  static readonly DescriptionMaxLength = 200;

  readonly kind: LedgerEntryKind;
  readonly days: number;
  /** The day the movement applies to: the end of an accrual month, or the first day of the leave. */
  readonly effectiveDate: DateOnly;
  /** The month (as yyyymm) for accruals, forfeits and expiries. A month is never booked twice for the same kind. */
  readonly period: number | null;
  readonly leaveRequestId: number | null;
  readonly description: string;
  readonly postedAt: Date;

  private constructor(state: LedgerEntryState) {
    super(state.id);
    this.kind = state.kind;
    this.days = state.days;
    this.effectiveDate = state.effectiveDate;
    this.period = state.period;
    this.leaveRequestId = state.leaveRequestId;
    this.description = state.description;
    this.postedAt = state.postedAt;
  }

  static create(state: Omit<LedgerEntryState, "id">): LedgerEntry {
    return new LedgerEntry({ ...state, id: 0, description: Guard.text(state.description, "Description", LedgerEntry.DescriptionMaxLength) });
  }

  static restore(state: LedgerEntryState): LedgerEntry {
    return new LedgerEntry(state);
  }

  get isLeaveMovement(): boolean {
    return this.kind === "Taken" || this.kind === "Restored";
  }
}
