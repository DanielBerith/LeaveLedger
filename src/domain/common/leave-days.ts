import { hasAtMostDecimals, round } from "./numbers.js";

/** Leave is counted in days with at most two decimals. */
export const LeaveDays = {
  decimals: 2,

  round(value: number): number {
    return round(value, LeaveDays.decimals);
  },

  hasValidScale(value: number): boolean {
    return hasAtMostDecimals(value, LeaveDays.decimals);
  },

  /** 1.75, 1.5 or 5: no trailing zeros. */
  format(value: number): string {
    return String(LeaveDays.round(value) + 0);
  },
};
