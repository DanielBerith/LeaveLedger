import { isWeekend, type DateOnly } from "../common/dates.js";
import { AggregateRoot } from "../common/entity.js";
import { Guard } from "../common/guard.js";

export interface PublicHolidayState {
  id: number;
  version: number;
  date: DateOnly;
  name: string;
}

/** A day in the holiday calendar. Holidays are not counted as working days. */
export class PublicHoliday extends AggregateRoot {
  static readonly NameMaxLength = 100;

  #date: DateOnly;
  #name: string;

  private constructor(state: PublicHolidayState) {
    super(state.id, state.version);
    this.#date = state.date;
    this.#name = state.name;
  }

  static create(date: DateOnly, name: string): PublicHoliday {
    return new PublicHoliday({ id: 0, version: 0, date, name: Guard.text(name, "Name", PublicHoliday.NameMaxLength) });
  }

  static restore(state: PublicHolidayState): PublicHoliday {
    return new PublicHoliday(state);
  }

  get date(): DateOnly { return this.#date; }
  get name(): string { return this.#name; }

  get fallsOnWeekend(): boolean {
    return isWeekend(this.#date);
  }

  change(date: DateOnly, name: string): void {
    this.#name = Guard.text(name, "Name", PublicHoliday.NameMaxLength);
    this.#date = date;
  }
}
