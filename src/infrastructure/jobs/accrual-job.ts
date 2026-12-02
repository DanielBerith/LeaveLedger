import type { AccrualService } from "../../application/accruals/accrual-service.js";
import type { Clock } from "../../application/common/ports.js";
import { RepeatingJob, type JobLogger } from "./repeating-job.js";

export interface AccrualJobOptions {
  accruals: AccrualService;
  clock: Clock;
  intervalMs: number;
  logger?: JobLogger;
}

/** Checks on start-up and then at a fixed interval for ended months not yet run. */
export function createAccrualJob(options: AccrualJobOptions): RepeatingJob {
  const { accruals, logger } = options;
  return new RepeatingJob({
    name: "Monthly accrual job",
    clock: options.clock,
    firstDelayMs: () => 0,
    nextDelayMs: () => options.intervalMs,
    work: async () => {
      for (const run of await accruals.runDue()) {
        logger?.info(`Ran month end for ${run.period}: ${run.accountsAccrued} accounts accrued ${run.daysAccrued} days.`);
      }
    },
    ...(logger ? { logger } : {}),
  });
}
