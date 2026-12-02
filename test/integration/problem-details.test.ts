import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { problem } from "./support/client.js";
import { startApp, type TestApp } from "./support/harness.js";

describe("problem details", () => {
  let t: TestApp;

  beforeEach(async () => {
    t = await startApp();
  });

  afterEach(() => t.close());

  it("answers 404 for an unknown route", async () => {
    const body = problem(await t.client.get("/api/does-not-exist"), 404);
    expect(body.detail).toBe("No endpoint answers GET /api/does-not-exist.");
  });

  it("answers 400 for malformed JSON", async () => {
    const body = problem(await t.client.raw("POST", "/api/holidays", '{ "date": '), 400);
    expect(body.title).toBe("The request could not be read.");
  });

  it("answers 415 for a body that is not JSON", async () => {
    problem(await t.client.raw("POST", "/api/holidays", "date=2026-04-08", "application/x-www-form-urlencoded"), 415);
  });

  it("does not match a route with an id that is not a positive whole number", async () => {
    problem(await t.client.get("/api/leave-requests/abc"), 404);
    problem(await t.client.get("/api/employees/0/balances"), 404);
    problem(await t.client.post("/api/leave-requests/1.5/approve"), 404);
  });

  it("answers 400 for an unknown value in a query", async () => {
    const body = problem(await t.client.get("/api/leave-requests?status=Pending"), 400);
    expect(body.errors).toEqual({ status: ["Must be one of: Submitted, Approved, Rejected, Cancelled."] });
  });

  it("uses the standard shape for validation problems", async () => {
    const body = problem(await t.client.post("/api/leave-types", { code: "" }), 400);
    expect(body).toMatchObject({ status: 400, title: "One or more validation errors occurred." });
    expect(body.type).toContain("rfc9110");
    expect(Object.keys(body.errors)).toEqual(["code", "name", "monthlyAccrualRate"]);
  });

  it("treats a body that is not an object as a validation problem", async () => {
    const body = problem(await t.client.raw("POST", "/api/leave-requests", "[1, 2]"), 400);
    expect(body.errors.body).toEqual(["Must be an object."]);
  });

  it("uses 422 with a code for broken business rules", async () => {
    const body = problem(await t.api.runAccrual(2026, 4), 422);
    expect(body).toMatchObject({ status: 422, title: "A business rule was broken.", code: "month_not_ended" });
    expect(body.type).toContain("rfc4918");
  });
});
