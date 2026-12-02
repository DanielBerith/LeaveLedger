import { AggregateRoot } from "../common/entity.js";
import { BusinessRuleError } from "../common/errors.js";
import { Guard } from "../common/guard.js";
import { AccrualRules, type AccrualSettings } from "./accrual-rules.js";

export interface LeaveTypeState {
  id: number;
  version: number;
  code: string;
  name: string;
  rules: AccrualSettings;
  isActive: boolean;
}

export class LeaveType extends AggregateRoot {
  static readonly CodeMaxLength = 20;
  static readonly NameMaxLength = 100;

  #code: string;
  #name: string;
  #rules: AccrualRules;
  #isActive: boolean;

  private constructor(id: number, version: number, code: string, name: string, rules: AccrualRules, isActive: boolean) {
    super(id, version);
    this.#code = code;
    this.#name = name;
    this.#rules = rules;
    this.#isActive = isActive;
  }

  static create(code: string, name: string, settings: AccrualSettings): LeaveType {
    return new LeaveType(
      0,
      0,
      Guard.text(code, "Code", LeaveType.CodeMaxLength).toUpperCase(),
      Guard.text(name, "Name", LeaveType.NameMaxLength),
      AccrualRules.create(settings),
      true,
    );
  }

  static restore(state: LeaveTypeState): LeaveType {
    return new LeaveType(state.id, state.version, state.code, state.name, AccrualRules.create(state.rules), state.isActive);
  }

  get code(): string { return this.#code; }
  get name(): string { return this.#name; }
  get rules(): AccrualRules { return this.#rules; }
  get isActive(): boolean { return this.#isActive; }

  /** Checks the name and rules before changing either. */
  update(name: string, settings: AccrualSettings): void {
    const rules = AccrualRules.create(settings);
    this.#name = Guard.text(name, "Name", LeaveType.NameMaxLength);
    this.#rules = rules;
  }

  deactivate(): void {
    if (!this.#isActive) {
      throw new BusinessRuleError("leave_type_already_inactive", `Leave type ${this.#code} is already inactive.`);
    }
    this.#isActive = false;
  }

  activate(): void {
    if (this.#isActive) {
      throw new BusinessRuleError("leave_type_already_active", `Leave type ${this.#code} is already active.`);
    }
    this.#isActive = true;
  }
}
