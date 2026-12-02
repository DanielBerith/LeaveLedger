import { buildApp, type App } from "../../../src/api/app.js";
import { dateOf, type DateOnly } from "../../../src/domain/common/dates.js";
import { applyMigrations, openDatabase, type AppDatabase } from "../../../src/infrastructure/persistence/database.js";
import { seedSampleData } from "../../../src/infrastructure/seeding/sample-data.js";
import { ManualClock } from "../../../src/infrastructure/time/clocks.js";
import { created, EventRecorder, ok, TestClient, uniqueCode, type ApiResponse } from "./client.js";

/** A Monday. The seed data's accrual runs then go from January 2024 to February 2026. */
export const StartTime = new Date("2026-03-16T09:00:00Z");
export const Today: DateOnly = dateOf(StartTime);

export interface TestApp {
  app: App;
  database: AppDatabase;
  clock: ManualClock;
  client: TestClient;
  api: LeaveApi;
  events: EventRecorder;
  close(): Promise<void>;
}

/** A fresh app on an in-memory database with a manual clock, with every domain event recorded. */
export async function startApp(options: { seed?: boolean; actor?: string } = {}): Promise<TestApp> {
  const database = openDatabase(":memory:");
  applyMigrations(database);
  const clock = new ManualClock(StartTime);
  const app = buildApp({ database, clock });
  const events = new EventRecorder();
  for (const type of ["LeaveRequestSubmitted", "LeaveRequestApproved", "LeaveBalanceLow"]) {
    app.events.register(type, events.handle);
  }
  if (options.seed) {
    await seedSampleData(app.services, clock);
  }
  await app.server.ready();
  const client = new TestClient(app.server, options.actor ?? "tester");
  return { app, database, clock, client, api: new LeaveApi(client), events, close: () => app.server.close() };
}

export interface LeaveTypeInput {
  monthlyAccrualRate?: number;
  carryOverLimit?: number | null;
  carryOverExpiryMonths?: number | null;
  lowBalanceThreshold?: number | null;
}

export interface RequestInput {
  startDate?: DateOnly;
  endDate?: DateOnly;
  reason?: string | null;
}

export class LeaveApi {
  readonly client: TestClient;

  constructor(client: TestClient) {
    this.client = client;
  }

  async createEmployee(options: { startDate?: DateOnly; department?: string } = {}): Promise<any> {
    const number = uniqueCode("E");
    return created(
      await this.client.post("/api/employees", {
        employeeNumber: number,
        displayName: `Employee ${number}`,
        email: `${number.toLowerCase()}@example.com`,
        department: options.department ?? "Department A",
        startDate: options.startDate ?? "2025-01-01",
      }),
    );
  }

  async createLeaveType(input: LeaveTypeInput = {}): Promise<any> {
    const code = uniqueCode("T");
    return created(
      await this.client.post("/api/leave-types", {
        code,
        name: `Leave type ${code}`,
        monthlyAccrualRate: input.monthlyAccrualRate ?? 2,
        carryOverLimit: input.carryOverLimit === undefined ? 5 : input.carryOverLimit,
        carryOverExpiryMonths: input.carryOverExpiryMonths === undefined ? 3 : input.carryOverExpiryMonths,
        lowBalanceThreshold: input.lowBalanceThreshold === undefined ? 3 : input.lowBalanceThreshold,
      }),
    );
  }

  runAccrual(year?: number, month?: number): Promise<ApiResponse> {
    return this.client.post("/api/accruals/run", year === undefined ? undefined : { year, month });
  }

  async accrue(year: number, month: number): Promise<any> {
    return created(await this.runAccrual(year, month));
  }

  /** A new employee and leave type, with February 2026 accrued at the given rate. */
  async employeeWithBalance(rate = 10, input: LeaveTypeInput = {}): Promise<{ employee: any; leaveType: any }> {
    const employee = await this.createEmployee();
    const leaveType = await this.createLeaveType({ ...input, monthlyAccrualRate: rate });
    await this.accrue(2026, 2);
    return { employee, leaveType };
  }

  submit(employeeId: number, leaveTypeId: number, input: RequestInput = {}): Promise<ApiResponse> {
    return this.client.post("/api/leave-requests", {
      employeeId,
      leaveTypeId,
      startDate: input.startDate ?? "2026-03-23",
      endDate: input.endDate ?? input.startDate ?? "2026-03-24",
      reason: input.reason === undefined ? "Holiday" : input.reason,
    });
  }

  async submitted(employeeId: number, leaveTypeId: number, input: RequestInput = {}): Promise<any> {
    return created(await this.submit(employeeId, leaveTypeId, input));
  }

  async approved(employeeId: number, leaveTypeId: number, input: RequestInput = {}): Promise<any> {
    const request = await this.submitted(employeeId, leaveTypeId, input);
    return ok(await this.approve(request.id));
  }

  approve(id: number, comment: string | null = null): Promise<ApiResponse> {
    return this.client.post(`/api/leave-requests/${id}/approve`, { comment });
  }

  reject(id: number, reason: string | null): Promise<ApiResponse> {
    return this.client.post(`/api/leave-requests/${id}/reject`, { reason });
  }

  cancel(id: number, reason: string | null = null): Promise<ApiResponse> {
    return this.client.post(`/api/leave-requests/${id}/cancel`, { reason });
  }

  quote(employeeId: number, leaveTypeId: number, startDate: DateOnly, endDate: DateOnly): Promise<any> {
    return this.client.getOk(`/api/leave-requests/quote?employeeId=${employeeId}&leaveTypeId=${leaveTypeId}&startDate=${startDate}&endDate=${endDate}`);
  }

  async balance(employeeId: number, leaveTypeId: number, year?: number): Promise<any> {
    const balances = await this.client.getOk(`/api/employees/${employeeId}/balances${year === undefined ? "" : `?year=${year}`}`);
    return balances.balances.find((b: any) => b.leaveTypeId === leaveTypeId);
  }

  ledger(employeeId: number, query = ""): Promise<any> {
    return this.client.getOk(`/api/employees/${employeeId}/ledger${query ? `?${query}` : ""}`);
  }

  async auditOf(entityType: string, entityId: number): Promise<any[]> {
    return (await this.client.getOk(`/api/audit?entityType=${entityType}&entityId=${entityId}&pageSize=100`)).items;
  }
}
