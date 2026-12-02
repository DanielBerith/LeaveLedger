import { z } from "zod";
import { LeaveDays } from "../../domain/common/leave-days.js";
import { AccrualRules, type AccrualSettings } from "../../domain/leave-types/accrual-rules.js";
import { LeaveType } from "../../domain/leave-types/leave-type.js";
import { ConflictError } from "../common/errors.js";
import { mapPage, type Paged } from "../common/paging.js";
import { number, object, optionalNumber, pagingShape, parse, query, text, type CrossCheck } from "../common/validation.js";
import { found, type AppUnitOfWork } from "../repositories.js";

export interface LeaveTypeDto {
  id: number;
  code: string;
  name: string;
  monthlyAccrualRate: number;
  carryOverLimit: number | null;
  carryOverExpiryMonths: number | null;
  lowBalanceThreshold: number | null;
  isActive: boolean;
}

export function toLeaveTypeDto(leaveType: LeaveType): LeaveTypeDto {
  return { id: leaveType.id, code: leaveType.code, name: leaveType.name, ...leaveType.rules.toSettings(), isActive: leaveType.isActive };
}

const codePattern = /^[A-Za-z0-9_-]{2,}$/;

const leaveTypeCode = text(LeaveType.CodeMaxLength).superRefine((value, ctx) => {
  if (value.length > 0 && value.length <= LeaveType.CodeMaxLength && !codePattern.test(value)) {
    ctx.addIssue({ code: "custom", message: "Must be at least 2 characters: letters, digits, dashes or underscores." });
  }
});

const days = { minInclusive: true, min: 0, max: AccrualRules.MaxDays, decimals: LeaveDays.decimals };

const rules = {
  monthlyAccrualRate: number({ min: 0, max: AccrualRules.MaxMonthlyRate, decimals: LeaveDays.decimals }),
  carryOverLimit: optionalNumber(days),
  carryOverExpiryMonths: optionalNumber({ integer: true, between: [1, AccrualRules.MaxExpiryMonths] }),
  lowBalanceThreshold: optionalNumber(days),
};

/** Nothing carries over with a limit of zero, so there is nothing to expire. */
export const expiryNeedsLimit: CrossCheck = (raw, add) => {
  const months = raw["carryOverExpiryMonths"];
  if (months !== null && months !== undefined && raw["carryOverLimit"] === 0) {
    add("carryOverExpiryMonths", "Needs a carry-over limit above zero.");
  }
};

export const createLeaveTypeRequest = object({ code: leaveTypeCode, name: text(LeaveType.NameMaxLength), ...rules });
export const updateLeaveTypeRequest = object({ name: text(LeaveType.NameMaxLength), ...rules });
export const leaveTypeQuery = z.object({ search: query.text(100), isActive: query.boolean(), ...pagingShape });

type RulesRequest = z.output<typeof updateLeaveTypeRequest>;

function settingsOf(request: RulesRequest): AccrualSettings {
  return {
    monthlyAccrualRate: request.monthlyAccrualRate,
    carryOverLimit: request.carryOverLimit,
    carryOverExpiryMonths: request.carryOverExpiryMonths,
    lowBalanceThreshold: request.lowBalanceThreshold,
  };
}

export const LeaveTypeEntity = "Leave type";

export class LeaveTypeService {
  readonly #uow: AppUnitOfWork;

  constructor(uow: AppUnitOfWork) {
    this.#uow = uow;
  }

  list(input: unknown): Paged<LeaveTypeDto> {
    const filter = parse(leaveTypeQuery, input);
    return this.#uow.read((tx) => mapPage(tx.leaveTypes.list(filter), toLeaveTypeDto));
  }

  get(id: number): LeaveTypeDto {
    return this.#uow.read((tx) => toLeaveTypeDto(found(tx.leaveTypes.get(id), LeaveTypeEntity, id)));
  }

  create(actor: string, input: unknown): Promise<LeaveTypeDto> {
    const request = parse(createLeaveTypeRequest, input, expiryNeedsLimit);
    return this.#uow.write(actor, (tx) => {
      const leaveType = LeaveType.create(request.code, request.name, settingsOf(request));
      if (tx.leaveTypes.codeTaken(leaveType.code)) {
        throw new ConflictError(`Leave type code ${leaveType.code} is already in use.`);
      }
      tx.leaveTypes.add(leaveType);
      tx.save();
      return toLeaveTypeDto(leaveType);
    });
  }

  /** Changes apply from the next accrual or year end; existing ledger entries are not recalculated. */
  update(actor: string, id: number, input: unknown): Promise<LeaveTypeDto> {
    const request = parse(updateLeaveTypeRequest, input, expiryNeedsLimit);
    return this.#change(actor, id, (leaveType) => leaveType.update(request.name, settingsOf(request)));
  }

  deactivate(actor: string, id: number): Promise<LeaveTypeDto> {
    return this.#change(actor, id, (leaveType) => leaveType.deactivate());
  }

  activate(actor: string, id: number): Promise<LeaveTypeDto> {
    return this.#change(actor, id, (leaveType) => leaveType.activate());
  }

  #change(actor: string, id: number, change: (leaveType: LeaveType) => void): Promise<LeaveTypeDto> {
    return this.#uow.write(actor, (tx) => {
      const leaveType = found(tx.leaveTypes.get(id), LeaveTypeEntity, id);
      change(leaveType);
      return toLeaveTypeDto(leaveType);
    });
  }
}
