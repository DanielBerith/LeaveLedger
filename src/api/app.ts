import Fastify, { type FastifyInstance, type FastifyServerOptions } from "fastify";
import type { Clock } from "../application/common/ports.js";
import type { Repositories } from "../application/repositories.js";
import { createServices, type Services } from "../application/services.js";
import { EventDispatcher } from "../infrastructure/events/event-dispatcher.js";
import type { AppDatabase } from "../infrastructure/persistence/database.js";
import { createRepositories } from "../infrastructure/persistence/repositories.js";
import { SqliteUnitOfWork } from "../infrastructure/persistence/unit-of-work.js";
import { registerJsonBodies } from "./http.js";
import { registerProblemHandling } from "./problems.js";
import { auditRoutes } from "./routes/audit-routes.js";
import { accrualRoutes, employeeRoutes, holidayRoutes, leaveRequestRoutes, leaveTypeRoutes } from "./routes/leave-routes.js";

export interface AppOptions {
  database: AppDatabase;
  clock: Clock;
  logger?: FastifyServerOptions["logger"];
}

export interface App {
  server: FastifyInstance;
  services: Services;
  /** Where subscribers to LeaveRequestSubmitted, LeaveRequestApproved and LeaveBalanceLow register. None are built yet. */
  events: EventDispatcher;
}

export function buildApp(options: AppOptions): App {
  const server = Fastify({ logger: options.logger ?? false });
  const events = new EventDispatcher((message, error) => server.log.error({ err: error }, message));
  const uow = new SqliteUnitOfWork<Repositories>(options.database, options.clock, events, createRepositories);
  const services = createServices(uow, options.clock);

  registerJsonBodies(server);
  registerProblemHandling(server);
  employeeRoutes(server, services);
  leaveTypeRoutes(server, services);
  holidayRoutes(server, services);
  leaveRequestRoutes(server, services);
  accrualRoutes(server, services);
  auditRoutes(server, services.audit);
  server.addHook("onClose", async () => options.database.close());
  return { server, services, events };
}
