import type { FastifyInstance } from "fastify";
import type { Services } from "../../application/services.js";
import { actorOf, created, idParam } from "../http.js";

export function employeeRoutes(app: FastifyInstance, { employees, balances }: Services): void {
  const base = "/api/employees";
  app.get(base, async (request) => employees.list(request.query));
  app.get(`${base}/:id`, async (request) => employees.get(idParam(request)));
  app.post(base, async (request, reply) => created(reply, base, await employees.create(actorOf(request), request.body)));
  app.put(`${base}/:id`, async (request) => employees.update(actorOf(request), idParam(request), request.body));
  app.post(`${base}/:id/deactivate`, async (request) => employees.deactivate(actorOf(request), idParam(request)));
  app.post(`${base}/:id/activate`, async (request) => employees.activate(actorOf(request), idParam(request)));
  app.get(`${base}/:id/balances`, async (request) => balances.balances(idParam(request), request.query));
  app.get(`${base}/:id/ledger`, async (request) => balances.ledger(idParam(request), request.query));
}

export function leaveTypeRoutes(app: FastifyInstance, { leaveTypes }: Services): void {
  const base = "/api/leave-types";
  app.get(base, async (request) => leaveTypes.list(request.query));
  app.get(`${base}/:id`, async (request) => leaveTypes.get(idParam(request)));
  app.post(base, async (request, reply) => created(reply, base, await leaveTypes.create(actorOf(request), request.body)));
  app.put(`${base}/:id`, async (request) => leaveTypes.update(actorOf(request), idParam(request), request.body));
  app.post(`${base}/:id/deactivate`, async (request) => leaveTypes.deactivate(actorOf(request), idParam(request)));
  app.post(`${base}/:id/activate`, async (request) => leaveTypes.activate(actorOf(request), idParam(request)));
}

export function holidayRoutes(app: FastifyInstance, { holidays }: Services): void {
  const base = "/api/holidays";
  app.get(base, async (request) => holidays.list(request.query));
  app.get(`${base}/working-days`, async (request) => holidays.workingDays(request.query));
  app.get(`${base}/:id`, async (request) => holidays.get(idParam(request)));
  app.post(base, async (request, reply) => created(reply, base, await holidays.create(actorOf(request), request.body)));
  app.put(`${base}/:id`, async (request) => holidays.update(actorOf(request), idParam(request), request.body));
  app.delete(`${base}/:id`, async (request, reply) => {
    await holidays.delete(actorOf(request), idParam(request));
    return reply.code(204).send();
  });
}

export function leaveRequestRoutes(app: FastifyInstance, { requests }: Services): void {
  const base = "/api/leave-requests";
  app.get(base, async (request) => requests.list(request.query));
  app.get(`${base}/quote`, async (request) => requests.quote(request.query));
  app.get(`${base}/:id`, async (request) => requests.get(idParam(request)));
  app.post(base, async (request, reply) => created(reply, base, await requests.submit(actorOf(request), request.body)));
  app.post(`${base}/:id/approve`, async (request) => requests.approve(actorOf(request), idParam(request), request.body));
  app.post(`${base}/:id/reject`, async (request) => requests.reject(actorOf(request), idParam(request), request.body));
  app.post(`${base}/:id/cancel`, async (request) => requests.cancel(actorOf(request), idParam(request), request.body));
}

export function accrualRoutes(app: FastifyInstance, { accruals }: Services): void {
  const base = "/api/accruals";
  app.post(`${base}/run`, async (request, reply) => created(reply, `${base}/runs`, await accruals.run(actorOf(request), request.body)));
  app.get(`${base}/runs`, async (request) => accruals.list(request.query));
  app.get(`${base}/runs/:id`, async (request) => accruals.get(idParam(request)));
}
