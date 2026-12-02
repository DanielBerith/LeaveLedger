import { z } from "zod";
import { AccrualSchedule } from "../../domain/accruals/accrual-schedule.js";
import { AccrualRun, AccrualTriggers, type AccrualRunCounts, type AccrualTrigger } from "../../domain/accruals/accrual-run.js";
import { MonthEndProcessor } from "../../domain/accruals/month-end-processor.js";
import { addDays, dateOf } from "../../domain/common/dates.js";
import { BusinessRuleError } from "../../domain/common/errors.js";
import { YearMonth } from "../../domain/common/year-month.js";
import { mapPage, type Paged } from "../common/paging.js";
import { SystemActor, type Transaction } from "../common/ports.js";
import { integer, object, pagingShape, parse, query, type CrossCheck } from "../common/validation.js";
import { found, type AppUnitOfWork, type Repositories } from "../repositories.js";

export interface AccrualRunDto extends AccrualRunCounts {
  id: number;
  period: string;
  trigger: AccrualTrigger;
  runBy: string;
  ranAt: Date;
}

export function toAccrualRunDto(run: AccrualRun): AccrualRunDto {
  return { id: run.id, period: run.month.toString(), trigger: run.trigger, runBy: run.runBy, ranAt: run.ranAt, ...run.counts };
}

const year = () => integer(YearMonth.MinYear, YearMonth.MaxYear);

export const runAccrualRequest = object({
  year: year().nullish(),
  month: integer(1, 12).nullish(),
});

/** A month is given as a year and a month together, or not at all. */
export const yearAndMonthTogether: CrossCheck = (raw, add) => {
  const given = (field: string) => raw[field] !== undefined && raw[field] !== null;
  if (given("month") && !given("year")) {
    add("year", "Required when month is given.");
  }
  if (given("year") && !given("month")) {
    add("month", "Required when year is given.");
  }
};

export const accrualRunQuery = z.object({
  year: query.integer(YearMonth.MinYear, YearMonth.MaxYear),
  trigger: query.oneOf(AccrualTriggers),
  ...pagingShape,
});

const entityName = "Accrual run";

/** Each account accrues a month at most once, so a month can safely be run again. */
export class AccrualService {
  readonly #uow: AppUnitOfWork;
  readonly #processor: MonthEndProcessor;

  constructor(uow: AppUnitOfWork, processor = new MonthEndProcessor()) {
    this.#uow = uow;
    this.#processor = processor;
  }

  run(actor: string, input: unknown): Promise<AccrualRunDto> {
    const request = parse(runAccrualRequest, input, yearAndMonthTogether);
    return this.#uow.write(actor, (tx) => {
      const month =
        request.year != null && request.month != null ? new YearMonth(request.year, request.month) : YearMonth.of(dateOf(tx.now)).previous();
      return this.#runMonth(tx, month, "Manual");
    });
  }

  /** Runs every ended month that has not been run yet, oldest first. Used by the scheduled job. */
  async runDue(): Promise<AccrualRunDto[]> {
    const due = this.#uow.read((tx) => {
      const last = tx.accrualRuns.lastPeriod();
      return AccrualSchedule.dueMonths(dateOf(tx.now), last === null ? null : YearMonth.fromKey(last));
    });
    const runs: AccrualRunDto[] = [];
    for (const month of due) {
      runs.push(await this.#uow.write(SystemActor, (tx) => this.#runMonth(tx, month, "Scheduled")));
    }
    return runs;
  }

  list(input: unknown): Paged<AccrualRunDto> {
    const filter = parse(accrualRunQuery, input);
    return this.#uow.read((tx) => mapPage(tx.accrualRuns.list(filter), toAccrualRunDto));
  }

  get(id: number): AccrualRunDto {
    return this.#uow.read((tx) => toAccrualRunDto(found(tx.accrualRuns.get(id), entityName, id)));
  }

  #runMonth(tx: Transaction<Repositories>, month: YearMonth, trigger: AccrualTrigger): AccrualRunDto {
    if (!AccrualSchedule.hasEnded(month, dateOf(tx.now))) {
      throw new BusinessRuleError(
        "month_not_ended",
        `${String(month)} has not ended yet. It can be run from ${addDays(month.lastDay, 1)}.`,
      );
    }
    const accounts = tx.leaveAccounts.all();
    const result = this.#processor.process(month, tx.employees.all(), tx.leaveTypes.all(), accounts, tx.now);
    for (const account of result.newAccounts) {
      tx.leaveAccounts.add(account);
    }
    const run = tx.accrualRuns.add(AccrualRun.record(result, trigger, tx.actor, tx.now));
    tx.save();
    return toAccrualRunDto(run);
  }
}
