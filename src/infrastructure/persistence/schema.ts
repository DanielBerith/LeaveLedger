import { index, integer, real, sqliteTable, text, uniqueIndex } from "drizzle-orm/sqlite-core";

export const auditEntries = sqliteTable(
  "audit_entries",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    entityType: text("entity_type").notNull(),
    entityId: text("entity_id").notNull(),
    action: text("action").notNull(),
    summary: text("summary").notNull(),
    changes: text("changes").notNull(),
    actor: text("actor").notNull(),
    occurredAt: text("occurred_at").notNull(),
  },
  (t) => [index("ix_audit_entries_entity").on(t.entityType, t.entityId), index("ix_audit_entries_occurred_at").on(t.occurredAt)],
);

export const employees = sqliteTable(
  "employees",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    version: integer("version").notNull(),
    employeeNumber: text("employee_number").notNull(),
    displayName: text("display_name").notNull(),
    email: text("email").notNull(),
    department: text("department").notNull(),
    startDate: text("start_date").notNull(),
    isActive: integer("is_active", { mode: "boolean" }).notNull(),
  },
  (t) => [uniqueIndex("ux_employees_employee_number").on(t.employeeNumber), uniqueIndex("ux_employees_email").on(t.email)],
);

export const leaveTypes = sqliteTable(
  "leave_types",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    version: integer("version").notNull(),
    code: text("code").notNull(),
    name: text("name").notNull(),
    monthlyAccrualRate: real("monthly_accrual_rate").notNull(),
    carryOverLimit: real("carry_over_limit"),
    carryOverExpiryMonths: integer("carry_over_expiry_months"),
    lowBalanceThreshold: real("low_balance_threshold"),
    isActive: integer("is_active", { mode: "boolean" }).notNull(),
  },
  (t) => [uniqueIndex("ux_leave_types_code").on(t.code)],
);

export const holidays = sqliteTable(
  "holidays",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    version: integer("version").notNull(),
    date: text("date").notNull(),
    name: text("name").notNull(),
  },
  (t) => [uniqueIndex("ux_holidays_date").on(t.date)],
);

export const leaveAccounts = sqliteTable(
  "leave_accounts",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    version: integer("version").notNull(),
    employeeId: integer("employee_id")
      .notNull()
      .references(() => employees.id),
    leaveTypeId: integer("leave_type_id")
      .notNull()
      .references(() => leaveTypes.id),
    balance: real("balance").notNull(),
    pendingDays: real("pending_days").notNull(),
    lastAccruedPeriod: integer("last_accrued_period"),
    closedThroughYear: integer("closed_through_year"),
    carriedOverDays: real("carried_over_days").notNull(),
    carryOverExpiresOn: text("carry_over_expires_on"),
  },
  (t) => [uniqueIndex("ux_leave_accounts_employee_leave_type").on(t.employeeId, t.leaveTypeId)],
);

export const ledgerEntries = sqliteTable(
  "ledger_entries",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    leaveAccountId: integer("leave_account_id")
      .notNull()
      .references(() => leaveAccounts.id),
    kind: text("kind").notNull(),
    days: real("days").notNull(),
    effectiveDate: text("effective_date").notNull(),
    period: integer("period"),
    leaveRequestId: integer("leave_request_id"),
    description: text("description").notNull(),
    postedAt: text("posted_at").notNull(),
  },
  // SQLite treats nulls as distinct, so only entries with a period are unique per kind: a month is booked once.
  (t) => [
    uniqueIndex("ux_ledger_entries_account_kind_period").on(t.leaveAccountId, t.kind, t.period),
    index("ix_ledger_entries_account_date").on(t.leaveAccountId, t.effectiveDate),
  ],
);

export const leaveRequests = sqliteTable(
  "leave_requests",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    version: integer("version").notNull(),
    employeeId: integer("employee_id")
      .notNull()
      .references(() => employees.id),
    leaveTypeId: integer("leave_type_id")
      .notNull()
      .references(() => leaveTypes.id),
    startDate: text("start_date").notNull(),
    endDate: text("end_date").notNull(),
    workingDays: real("working_days").notNull(),
    reason: text("reason"),
    status: text("status").notNull(),
    submittedBy: text("submitted_by").notNull(),
    submittedAt: text("submitted_at").notNull(),
    decidedBy: text("decided_by"),
    decidedAt: text("decided_at"),
    decisionComment: text("decision_comment"),
    cancelledBy: text("cancelled_by"),
    cancelledAt: text("cancelled_at"),
    cancellationReason: text("cancellation_reason"),
  },
  (t) => [index("ix_leave_requests_employee_status").on(t.employeeId, t.status), index("ix_leave_requests_start_date").on(t.startDate)],
);

export const accrualRuns = sqliteTable(
  "accrual_runs",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    version: integer("version").notNull(),
    period: integer("period").notNull(),
    trigger: text("trigger").notNull(),
    runBy: text("run_by").notNull(),
    ranAt: text("ran_at").notNull(),
    accountsAccrued: integer("accounts_accrued").notNull(),
    daysAccrued: real("days_accrued").notNull(),
    alreadyAccrued: integer("already_accrued").notNull(),
    notStarted: integer("not_started").notNull(),
    employeesInactive: integer("employees_inactive").notNull(),
    previousYearOpen: integer("previous_year_open").notNull(),
    accountsClosed: integer("accounts_closed").notNull(),
    daysForfeited: real("days_forfeited").notNull(),
    carryOversExpired: integer("carry_overs_expired").notNull(),
    daysExpired: real("days_expired").notNull(),
  },
  (t) => [index("ix_accrual_runs_period").on(t.period)],
);
