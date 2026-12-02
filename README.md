# LeaveLedger

Leave management with accrual rules. Employees earn leave every month according to the rules of
each leave type, unused days are carried over or forfeited at the end of the year, and carried-over
days expire if they are not used in time. Leave requests count working days only, using a holiday
calendar, and are refused when they exceed the balance or overlap another request. Every change to
a balance is a ledger entry, so each employee has a balance and a ledger per leave type.

Backend only: a .NET 10 minimal API with EF Core and SQLite, split into Domain, Application,
Infrastructure and Api projects, with xUnit unit and integration tests.

## What is built

- **Employees with a start date**: create, update, deactivate and activate. Employee numbers and
  email addresses are unique. The start date can be at most a year ahead. Leave cannot start
  before it, and accrual begins in the month it falls in.
- **Leave types with accrual rules**: a code, a name and rules:
  - a monthly accrual rate (above 0, at most 10 days, two decimals)
  - an optional carry-over limit (no limit carries everything, 0 carries nothing)
  - an optional carry-over expiry of 1 to 12 months
  - an optional low-balance threshold

  Rate changes apply from the next accrual. Inactive types stop accruing and cannot be requested.
- **Monthly accrual that never accrues the same month twice**: a run for a month gives every
  active employee the monthly rate of every active leave type.
  - **New starters**: someone who starts during the month gets a share for the days employed,
    rounded to two decimals. Someone who has not started yet gets nothing.
  - **Inactive employees** are skipped.
  - **No double accrual**: each account remembers the last month it accrued, and a unique index
    on the ledger enforces the same rule in the database. Running a month again only accrues the
    accounts that missed it, such as employees added since. A later month cannot be accrued before
    an earlier year has been closed.
  - **Ended months only**: a month can only be run once it has ended.
  - **The run record**: each run is stored with its counts (accrued, already accrued, not started,
    inactive, previous year open, accounts closed, days forfeited, days expired).
- **Year end and expiry**:
  - **Year end**: the December run closes the year. Days above the carry-over limit are forfeited
    on 31 December.
  - **Expiry**: carried-over days that have not been used by the end of the expiry month expire in
    that month's run.
  - **Order of use**: leave taken between 1 January and the expiry date uses the carried-over days
    first.
- **The accrual job**: a background service checks every hour (configurable). It runs each ended
  month since the last run, up to the previous month and at most 12 months at a time. Its runs are
  recorded with the trigger `Scheduled` and the actor `system`. Runs can also be started by hand
  through the API.
- **Holiday calendar**: public holidays with a date and a name, at most one per date, with a flag
  for holidays that fall on a weekend. A working-days endpoint counts calendar days, working days
  and weekend days for a range of up to 366 days and lists the holidays in it.
- **Leave requests that count working days only**: weekends and public holidays are not counted.
  - **Refusals**: a request is refused with `422` and the full list of problems when:
    - `employee_inactive`: the employee is inactive
    - `leave_type_inactive`: the leave type is inactive
    - `before_start_date`: the leave starts before the employee's start date
    - `no_working_days`: the range has no working days
    - `overlapping_request`: it overlaps a submitted or approved request of the same employee, of
      any leave type
    - `insufficient_balance`: it needs more days than are available

    A quote endpoint runs the same checks without creating anything.
  - **Pending days**: a submitted request holds its days, so the same days cannot be requested
    twice. Available = balance − pending.
- **Approve, reject, cancel**:
  - **Approve** books the days as a `Taken` ledger entry dated the first day of leave. It takes an
    optional comment.
  - **Reject** needs a reason and releases the held days.
  - **Cancel** takes an optional reason:
    - A submitted request releases its held days.
    - Approved leave that has not started gets its days back as a `Restored` ledger entry.
    - Approved leave that has already started cannot be cancelled (`leave_already_started`).
  - **Statuses**: `Submitted → Approved | Rejected | Cancelled`, `Approved → Cancelled`. Any other
    change is refused with `409 Conflict`.
- **Balance and ledger per employee**:
  - **The balance**, for each leave type:
    - balance, pending and available
    - accrued, taken, forfeited and expired in a chosen year
    - days carried over and when they expire
    - the last accrued month
    - whether the balance is below the low-balance threshold
  - **The ledger**:
    - Entry kinds: `Accrual`, `Taken`, `Restored`, `Forfeited` and `Expired`.
    - Entries are listed in date order with a running balance, plus the opening and closing
      balance of each account for the range.
    - Filters: leave type, kind, date range.
- **Audit trail**: every insert, update and delete of every entity is written to an audit table in
  the same transaction. Each entry records the changed values, the actor (from the `X-Actor`
  header) and the time. Status changes are summarised as "Status changed from X to Y".
- **Domain events**: they are dispatched after the transaction commits to any registered
  `IDomainEventHandler<TEvent>`.
  - `LeaveRequestSubmitted` and `LeaveRequestApproved` are raised by the request.
  - `LeaveBalanceLow` is raised when a balance crosses below the leave type's threshold, whether
    through approved leave, a year-end forfeit or an expiry.

  No handlers are registered yet; they are the hook for the features below.
- **Lists**: every list endpoint supports filters plus `page` and `pageSize` (max 100). Results
  include `items`, `page`, `pageSize`, `totalCount`, `totalPages`, `hasPreviousPage` and
  `hasNextPage`.
- **Optimistic concurrency**: every aggregate has a version number. When two requests change the
  same leave account at once, the second gets `409 Conflict` instead of spending the same days.
- **Seed data** covering each case above. It is built relative to today's date.
  - **Employees**:
    - E001 is long-serving.
    - E002 started in the middle of a month three months ago.
    - E003 started this month and has no balance yet.
    - E004 is inactive.
    - E005 starts next month.
  - **Leave types**:
    - `ANNUAL` carries over 5 days that expire after 3 months, with a low-balance threshold of 3.
    - `SICK` carries over everything.
    - `STUDY` carries over nothing.
    - `LEGACY` is inactive.
  - **Holidays** cover each year, plus a mid-week "Company Day" next month.
  - **Accrual runs** go from January of the year before last March up to last month. They include
    two year ends with forfeited days and one expiry of carried-over days.
  - **Requests** cover every status:
    - leave already taken
    - approved leave spanning the Company Day
    - a submitted request
    - an approved request that was cancelled and restored
    - an approved request that takes E002 below the low-balance threshold
    - a rejected request

## Not built yet

These are deliberately left for later. The domain events above and the design leave room for
them: days are decimal, and decisions record who made them.

- Half days
- Approval chains
- Team clash limits
- Leave payout
- Notifications
- Payroll export

Authentication is also outside the current scope: the `X-Actor` header only labels audit
entries and decisions.

## Requirements

- .NET 10 SDK (10.0.100 or later)

## Build, run and test

From the repository root:

```bash
dotnet build
dotnet test
dotnet run --project src/LeaveLedger.Api --launch-profile http
```

The API listens on `http://localhost:5081`. The OpenAPI document is at
`http://localhost:5081/openapi/v1.json`.

On start-up the API:

1. Applies the EF Core migrations to a SQLite file named `leaveledger.db`. With `dotnet run`, the
   file is created in `src/LeaveLedger.Api`.
2. Loads the seed data if the database is empty.
3. Starts the accrual job.

Delete the file to start over.

Settings in `src/LeaveLedger.Api/appsettings.json`:

| Setting | Default | Meaning |
| --- | --- | --- |
| `ConnectionStrings:LeaveLedger` | `Data Source=leaveledger.db` | SQLite database file |
| `Database:ApplyMigrations` | `true` | Apply migrations on start-up |
| `Database:SeedSampleData` | `true` | Load sample data into an empty database |
| `AccrualJob:Enabled` | `true` | Run the monthly accrual job in the background |
| `AccrualJob:CheckInterval` | `01:00:00` | How often the job looks for ended months |

To add a migration after changing the model:

```bash
dotnet tool restore
dotnet ef migrations add <Name> -p src/LeaveLedger.Infrastructure -s src/LeaveLedger.Api -o Persistence/Migrations
```

## Example requests

The ids below are those of the seed data: employee 1 is E001, 2 is E002; leave type 1 is
`ANNUAL`, 2 is `SICK`.

```bash
# Balances of an employee, and the ledger of one leave type
curl "http://localhost:5081/api/employees/1/balances"
curl "http://localhost:5081/api/employees/1/ledger?leaveTypeId=1"

# Working days in a range, excluding weekends and holidays
curl "http://localhost:5081/api/holidays/working-days?from=2027-01-01&to=2027-01-31"

# Check a request without submitting it, then submit it
curl "http://localhost:5081/api/leave-requests/quote?employeeId=2&leaveTypeId=2&startDate=2027-02-01&endDate=2027-02-02"
curl -X POST http://localhost:5081/api/leave-requests -H "X-Actor: employee2" \
     -H "Content-Type: application/json" \
     -d '{"employeeId":2,"leaveTypeId":2,"startDate":"2027-02-01","endDate":"2027-02-02","reason":"Appointment"}'

# Approve, reject or cancel
curl -X POST http://localhost:5081/api/leave-requests/4/approve -H "X-Actor: manager1" \
     -H "Content-Type: application/json" -d '{"comment":"Enjoy"}'
curl -X POST http://localhost:5081/api/leave-requests/8/reject -H "X-Actor: manager1" \
     -H "Content-Type: application/json" -d '{"reason":"Team is short that week"}'
curl -X POST http://localhost:5081/api/leave-requests/6/cancel \
     -H "Content-Type: application/json" -d '{"reason":"Plans changed"}'

# Run the accrual for the previous month, or for a given month
curl -X POST http://localhost:5081/api/accruals/run
curl -X POST http://localhost:5081/api/accruals/run -H "Content-Type: application/json" -d '{"year":2026,"month":11}'
curl "http://localhost:5081/api/accruals/runs"

# Audit history of one request
curl "http://localhost:5081/api/audit?entityType=LeaveRequest&entityId=4"
```

## Endpoints

| Method | Path | Purpose |
| --- | --- | --- |
| GET | `/api/employees` | List (`search`, `department`, `isActive`, `startedFrom`, `startedTo`, paging) |
| GET | `/api/employees/{id}` | Get one |
| POST | `/api/employees` | Create |
| PUT | `/api/employees/{id}` | Update name, email, department |
| POST | `/api/employees/{id}/deactivate`, `/activate` | Change the active flag |
| GET | `/api/employees/{id}/balances` | Balance per leave type (`year` for the yearly figures) |
| GET | `/api/employees/{id}/ledger` | Ledger with running balance (`leaveTypeId`, `kind`, `from`, `to`, paging) |
| GET | `/api/leave-types` | List (`search`, `isActive`, paging) |
| GET | `/api/leave-types/{id}` | Get one |
| POST | `/api/leave-types` | Create with accrual rules |
| PUT | `/api/leave-types/{id}` | Rename and change rules |
| POST | `/api/leave-types/{id}/deactivate`, `/activate` | Change the active flag |
| GET | `/api/holidays` | List (`year`, `from`, `to`, `search`, paging) |
| GET | `/api/holidays/{id}` | Get one |
| POST | `/api/holidays` | Add a holiday |
| PUT | `/api/holidays/{id}` | Move or rename a holiday |
| DELETE | `/api/holidays/{id}` | Remove a holiday |
| GET | `/api/holidays/working-days` | Working days in a range (`from`, `to`) |
| GET | `/api/leave-requests` | List (`employeeId`, `leaveTypeId`, `status`, `from`, `to`, paging) |
| GET | `/api/leave-requests/{id}` | Request with allowed next statuses |
| GET | `/api/leave-requests/quote` | Working days, balance and problems for a request (`employeeId`, `leaveTypeId`, `startDate`, `endDate`) |
| POST | `/api/leave-requests` | Submit (422 with problems if refused) |
| POST | `/api/leave-requests/{id}/approve` | Approve (optional `comment`) |
| POST | `/api/leave-requests/{id}/reject` | Reject (`reason` required) |
| POST | `/api/leave-requests/{id}/cancel` | Cancel (optional `reason`) |
| POST | `/api/accruals/run` | Run the accrual for a month (optional `year` and `month`, default the previous month) |
| GET | `/api/accruals/runs` | Accrual runs (`year`, `trigger`, paging) |
| GET | `/api/accruals/runs/{id}` | Get one run |
| GET | `/api/audit` | Audit entries (`entityType`, `entityId`, `action`, `actor`, `from`, `to`, paging) |

Errors use problem details:

- `400`: invalid input, with field errors.
- `404`: unknown records.
- `409`: invalid status changes, duplicates and stale updates.
- `422`: broken business rules, with a `code`. A refused leave request also carries a `problems`
  list.

## Project layout

```
src/
  LeaveLedger.Domain          Entities, accrual rules, working-day calendar, request checks, month-end processing, ledger statements
  LeaveLedger.Application     Use cases, validation, paging, DTOs
  LeaveLedger.Infrastructure  EF Core context, audit trail, event dispatch, accrual job, migrations, seed data
  LeaveLedger.Api             Minimal API endpoints and error mapping
tests/
  LeaveLedger.UnitTests         Domain and validation rules, no database
  LeaveLedger.IntegrationTests  The HTTP API and the accrual job against a real SQLite database
```

The calculation and rule logic lives in plain classes without database access:

- `AccrualRules`
- `WorkingDayCalendar`
- `LeaveRequestEvaluator`
- `MonthEndProcessor`
- `AccrualSchedule`
- `LedgerStatement`
- the status transition table

Endpoints only bind the request and call an application service. Times come from `TimeProvider`,
so tests use a fake clock.

## License

Released under the MIT License. See [LICENSE](LICENSE).
