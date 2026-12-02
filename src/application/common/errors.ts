export type FieldErrors = Record<string, string[]>;

/** The request is malformed or has invalid fields. Mapped to 400 with the field errors. */
export class RequestValidationError extends Error {
  readonly errors: FieldErrors;

  constructor(errors: FieldErrors) {
    super("One or more validation errors occurred.");
    this.name = "RequestValidationError";
    this.errors = errors;
  }

  static single(field: string, message: string): RequestValidationError {
    return new RequestValidationError({ [field]: [message] });
  }
}

/** A duplicate or a change that clashes with another one. Mapped to 409. */
export class ConflictError extends Error {
  constructor(message: string) {
    super(message);
    this.name = "ConflictError";
  }
}
