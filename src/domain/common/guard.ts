import { BusinessRuleError } from "./errors.js";
import { LeaveDays } from "./leave-days.js";

export const Guard = {
  text(value: string | null | undefined, field: string, maxLength: number): string {
    const trimmed = value?.trim() ?? "";
    if (trimmed.length === 0) {
      throw new BusinessRuleError("required", `${field} is required.`);
    }
    if (trimmed.length > maxLength) {
      throw new BusinessRuleError("too_long", `${field} must be at most ${maxLength} characters.`);
    }
    return trimmed;
  },

  optionalText(value: string | null | undefined, field: string, maxLength: number): string | null {
    return value === null || value === undefined || value.trim().length === 0 ? null : Guard.text(value, field, maxLength);
  },

  /** A number of days above zero with at most two decimals. */
  positiveDays(value: number, field: string): number {
    if (!Number.isFinite(value) || value <= 0) {
      throw new BusinessRuleError("invalid_days", `${field} must be greater than zero.`);
    }
    if (!LeaveDays.hasValidScale(value)) {
      throw new BusinessRuleError("invalid_days", `${field} can have at most ${LeaveDays.decimals} decimals.`);
    }
    return value;
  },
};
