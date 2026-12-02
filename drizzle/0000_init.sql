CREATE TABLE `accrual_runs` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`version` integer NOT NULL,
	`period` integer NOT NULL,
	`trigger` text NOT NULL,
	`run_by` text NOT NULL,
	`ran_at` text NOT NULL,
	`accounts_accrued` integer NOT NULL,
	`days_accrued` real NOT NULL,
	`already_accrued` integer NOT NULL,
	`not_started` integer NOT NULL,
	`employees_inactive` integer NOT NULL,
	`previous_year_open` integer NOT NULL,
	`accounts_closed` integer NOT NULL,
	`days_forfeited` real NOT NULL,
	`carry_overs_expired` integer NOT NULL,
	`days_expired` real NOT NULL
);
--> statement-breakpoint
CREATE INDEX `ix_accrual_runs_period` ON `accrual_runs` (`period`);--> statement-breakpoint
CREATE TABLE `audit_entries` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`entity_type` text NOT NULL,
	`entity_id` text NOT NULL,
	`action` text NOT NULL,
	`summary` text NOT NULL,
	`changes` text NOT NULL,
	`actor` text NOT NULL,
	`occurred_at` text NOT NULL
);
--> statement-breakpoint
CREATE INDEX `ix_audit_entries_entity` ON `audit_entries` (`entity_type`,`entity_id`);--> statement-breakpoint
CREATE INDEX `ix_audit_entries_occurred_at` ON `audit_entries` (`occurred_at`);--> statement-breakpoint
CREATE TABLE `employees` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`version` integer NOT NULL,
	`employee_number` text NOT NULL,
	`display_name` text NOT NULL,
	`email` text NOT NULL,
	`department` text NOT NULL,
	`start_date` text NOT NULL,
	`is_active` integer NOT NULL
);
--> statement-breakpoint
CREATE UNIQUE INDEX `ux_employees_employee_number` ON `employees` (`employee_number`);--> statement-breakpoint
CREATE UNIQUE INDEX `ux_employees_email` ON `employees` (`email`);--> statement-breakpoint
CREATE TABLE `holidays` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`version` integer NOT NULL,
	`date` text NOT NULL,
	`name` text NOT NULL
);
--> statement-breakpoint
CREATE UNIQUE INDEX `ux_holidays_date` ON `holidays` (`date`);--> statement-breakpoint
CREATE TABLE `leave_accounts` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`version` integer NOT NULL,
	`employee_id` integer NOT NULL,
	`leave_type_id` integer NOT NULL,
	`balance` real NOT NULL,
	`pending_days` real NOT NULL,
	`last_accrued_period` integer,
	`closed_through_year` integer,
	`carried_over_days` real NOT NULL,
	`carry_over_expires_on` text,
	FOREIGN KEY (`employee_id`) REFERENCES `employees`(`id`) ON UPDATE no action ON DELETE no action,
	FOREIGN KEY (`leave_type_id`) REFERENCES `leave_types`(`id`) ON UPDATE no action ON DELETE no action
);
--> statement-breakpoint
CREATE UNIQUE INDEX `ux_leave_accounts_employee_leave_type` ON `leave_accounts` (`employee_id`,`leave_type_id`);--> statement-breakpoint
CREATE TABLE `leave_requests` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`version` integer NOT NULL,
	`employee_id` integer NOT NULL,
	`leave_type_id` integer NOT NULL,
	`start_date` text NOT NULL,
	`end_date` text NOT NULL,
	`working_days` real NOT NULL,
	`reason` text,
	`status` text NOT NULL,
	`submitted_by` text NOT NULL,
	`submitted_at` text NOT NULL,
	`decided_by` text,
	`decided_at` text,
	`decision_comment` text,
	`cancelled_by` text,
	`cancelled_at` text,
	`cancellation_reason` text,
	FOREIGN KEY (`employee_id`) REFERENCES `employees`(`id`) ON UPDATE no action ON DELETE no action,
	FOREIGN KEY (`leave_type_id`) REFERENCES `leave_types`(`id`) ON UPDATE no action ON DELETE no action
);
--> statement-breakpoint
CREATE INDEX `ix_leave_requests_employee_status` ON `leave_requests` (`employee_id`,`status`);--> statement-breakpoint
CREATE INDEX `ix_leave_requests_start_date` ON `leave_requests` (`start_date`);--> statement-breakpoint
CREATE TABLE `leave_types` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`version` integer NOT NULL,
	`code` text NOT NULL,
	`name` text NOT NULL,
	`monthly_accrual_rate` real NOT NULL,
	`carry_over_limit` real,
	`carry_over_expiry_months` integer,
	`low_balance_threshold` real,
	`is_active` integer NOT NULL
);
--> statement-breakpoint
CREATE UNIQUE INDEX `ux_leave_types_code` ON `leave_types` (`code`);--> statement-breakpoint
CREATE TABLE `ledger_entries` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`leave_account_id` integer NOT NULL,
	`kind` text NOT NULL,
	`days` real NOT NULL,
	`effective_date` text NOT NULL,
	`period` integer,
	`leave_request_id` integer,
	`description` text NOT NULL,
	`posted_at` text NOT NULL,
	FOREIGN KEY (`leave_account_id`) REFERENCES `leave_accounts`(`id`) ON UPDATE no action ON DELETE no action
);
--> statement-breakpoint
CREATE UNIQUE INDEX `ux_ledger_entries_account_kind_period` ON `ledger_entries` (`leave_account_id`,`kind`,`period`);--> statement-breakpoint
CREATE INDEX `ix_ledger_entries_account_date` ON `ledger_entries` (`leave_account_id`,`effective_date`);