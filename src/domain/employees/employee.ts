import type { DateOnly } from "../common/dates.js";
import { AggregateRoot } from "../common/entity.js";
import { BusinessRuleError } from "../common/errors.js";
import { Guard } from "../common/guard.js";

export interface EmployeeState {
  id: number;
  version: number;
  employeeNumber: string;
  displayName: string;
  email: string;
  department: string;
  startDate: DateOnly;
  isActive: boolean;
}

export class Employee extends AggregateRoot {
  static readonly NumberMaxLength = 20;
  static readonly DisplayNameMaxLength = 100;
  static readonly EmailMaxLength = 254;
  static readonly DepartmentMaxLength = 100;

  #employeeNumber: string;
  #displayName: string;
  #email: string;
  #department: string;
  #startDate: DateOnly;
  #isActive: boolean;

  private constructor(state: EmployeeState) {
    super(state.id, state.version);
    this.#employeeNumber = state.employeeNumber;
    this.#displayName = state.displayName;
    this.#email = state.email;
    this.#department = state.department;
    this.#startDate = state.startDate;
    this.#isActive = state.isActive;
  }

  static create(employeeNumber: string, displayName: string, email: string, department: string, startDate: DateOnly): Employee {
    const employee = new Employee({
      id: 0,
      version: 0,
      employeeNumber: Guard.text(employeeNumber, "Employee number", Employee.NumberMaxLength).toUpperCase(),
      displayName: "",
      email: "",
      department: "",
      startDate,
      isActive: true,
    });
    employee.updateDetails(displayName, email, department);
    return employee;
  }

  static restore(state: EmployeeState): Employee {
    return new Employee(state);
  }

  get employeeNumber(): string { return this.#employeeNumber; }
  get displayName(): string { return this.#displayName; }
  get email(): string { return this.#email; }
  get department(): string { return this.#department; }
  /** First day of employment. Accrual starts in this month and leave cannot be taken before it. */
  get startDate(): DateOnly { return this.#startDate; }
  get isActive(): boolean { return this.#isActive; }

  hasStartedBy(date: DateOnly): boolean {
    return this.#startDate <= date;
  }

  /** Checks all three values before changing any of them. */
  updateDetails(displayName: string, email: string, department: string): void {
    const name = Guard.text(displayName, "Display name", Employee.DisplayNameMaxLength);
    const address = Guard.text(email, "Email", Employee.EmailMaxLength).toLowerCase();
    const team = Guard.text(department, "Department", Employee.DepartmentMaxLength);
    this.#displayName = name;
    this.#email = address;
    this.#department = team;
  }

  deactivate(): void {
    if (!this.#isActive) {
      throw new BusinessRuleError("employee_already_inactive", `Employee ${this.#employeeNumber} is already inactive.`);
    }
    this.#isActive = false;
  }

  activate(): void {
    if (this.#isActive) {
      throw new BusinessRuleError("employee_already_active", `Employee ${this.#employeeNumber} is already active.`);
    }
    this.#isActive = true;
  }
}
