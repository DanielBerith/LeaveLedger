import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { created, fieldErrors, ok, problem } from "./support/client.js";
import { startApp, type TestApp } from "./support/harness.js";

const body = (number: string, overrides: Record<string, unknown> = {}) => ({
  employeeNumber: number,
  displayName: `Employee ${number}`,
  email: `${number.toLowerCase()}@example.com`,
  department: "Department A",
  startDate: "2026-03-01",
  ...overrides,
});

describe("employees", () => {
  let t: TestApp;

  beforeEach(async () => {
    t = await startApp();
  });

  afterEach(() => t.close());

  it("are created with a start date and a location", async () => {
    const response = await t.client.post("/api/employees", body("e-101", { email: "User101@Example.com " }));
    const employee = created(response);

    expect(response.location).toBe(`/api/employees/${employee.id}`);
    expect(employee).toEqual({
      id: employee.id,
      employeeNumber: "E-101",
      displayName: "Employee e-101",
      email: "user101@example.com",
      department: "Department A",
      startDate: "2026-03-01",
      isActive: true,
    });
    expect(await t.client.getOk(`/api/employees/${employee.id}`)).toEqual(employee);
  });

  it("report every missing field together", async () => {
    const response = problem(await t.client.post("/api/employees", {}), 400);
    expect(Object.keys(response.errors)).toEqual(["employeeNumber", "displayName", "email", "department", "startDate"]);
  });

  it("cannot start more than a year ahead", async () => {
    const response = problem(await t.client.post("/api/employees", body("E102", { startDate: "2027-03-18" })), 400);
    expect(fieldErrors(response, "startDate")).toEqual(["Must be on or before 2027-03-17."]);
    created(await t.client.post("/api/employees", body("E102", { startDate: "2027-03-17" })));
  });

  it("have unique numbers and email addresses", async () => {
    created(await t.client.post("/api/employees", body("E103")));
    expect(problem(await t.client.post("/api/employees", body("e103", { email: "other@example.com" })), 409).detail).toBe(
      "Employee number E103 is already in use.",
    );
    expect(problem(await t.client.post("/api/employees", body("E104", { email: "E103@example.com" })), 409).detail).toBe(
      "Email e103@example.com is already used by another employee.",
    );
  });

  it("can change their contact details, but not to another employee's email", async () => {
    const employee = created(await t.client.post("/api/employees", body("E105")));
    created(await t.client.post("/api/employees", body("E106")));

    const updated = ok(
      await t.client.put(`/api/employees/${employee.id}`, { displayName: "Employee 105", email: "user105@example.com", department: "Department B" }),
    );
    expect(updated).toMatchObject({ displayName: "Employee 105", email: "user105@example.com", department: "Department B", startDate: "2026-03-01" });

    const clash = await t.client.put(`/api/employees/${employee.id}`, { displayName: "Employee 105", email: "e106@example.com", department: "Department B" });
    expect(problem(clash, 409).detail).toBe("Email e106@example.com is already used by another employee.");
    expect((await t.client.getOk(`/api/employees/${employee.id}`)).email).toBe("user105@example.com");
  });

  it("are deactivated and activated once each", async () => {
    const employee = created(await t.client.post("/api/employees", body("E107")));
    expect(ok(await t.client.post(`/api/employees/${employee.id}/deactivate`)).isActive).toBe(false);
    const twice = problem(await t.client.post(`/api/employees/${employee.id}/deactivate`), 422);
    expect(twice).toMatchObject({ code: "employee_already_inactive", detail: "Employee E107 is already inactive." });
    expect(ok(await t.client.post(`/api/employees/${employee.id}/activate`)).isActive).toBe(true);
    expect(problem(await t.client.post(`/api/employees/${employee.id}/activate`), 422).code).toBe("employee_already_active");
  });

  it("answer 404 for an unknown id", async () => {
    expect(problem(await t.client.get("/api/employees/42"), 404).detail).toBe("Employee 42 was not found.");
    expect(problem(await t.client.put("/api/employees/42", { displayName: "A", email: "a@example.com", department: "B" }), 404).title).toBe("Not found.");
  });

  it("are listed by number and filtered by department, activity and start date", async () => {
    const a = created(await t.client.post("/api/employees", body("E203", { department: "Department A", startDate: "2024-05-01" })));
    const b = created(await t.client.post("/api/employees", body("E201", { department: "Department B", startDate: "2025-05-01" })));
    const c = created(await t.client.post("/api/employees", body("E202", { department: "Department B", startDate: "2026-02-01" })));
    ok(await t.client.post(`/api/employees/${c.id}/deactivate`));

    const ids = async (query: string) => (await t.client.getOk(`/api/employees?${query}`)).items.map((e: any) => e.id);
    expect(await ids("")).toEqual([b.id, c.id, a.id]);
    expect(await ids("department=department b")).toEqual([b.id, c.id]);
    expect(await ids("isActive=false")).toEqual([c.id]);
    expect(await ids("startedFrom=2025-01-01&startedTo=2025-12-31")).toEqual([b.id]);
  });

  it("are searched by number, name or email and paged", async () => {
    for (const number of ["E301", "E302", "E303"]) {
      created(await t.client.post("/api/employees", body(number)));
    }
    created(await t.client.post("/api/employees", body("X1", { email: "e3_04@example.com" })));

    const page = await t.client.getOk("/api/employees?search=e30&pageSize=2&page=2");
    expect(page).toMatchObject({ page: 2, pageSize: 2, totalCount: 3, totalPages: 2, hasPreviousPage: true, hasNextPage: false });
    expect(page.items.map((e: any) => e.employeeNumber)).toEqual(["E303"]);
    expect((await t.client.getOk("/api/employees?search=e3_")).items.map((e: any) => e.employeeNumber)).toEqual(["X1"]);
  });

  it("refuse an invalid list query", async () => {
    const response = problem(await t.client.get("/api/employees?startedFrom=2026-03-01&startedTo=2026-02-01&isActive=maybe"), 400);
    expect(response.errors).toEqual({ isActive: ["Must be true or false."] });
    const range = problem(await t.client.get("/api/employees?startedFrom=2026-03-01&startedTo=2026-02-01"), 400);
    expect(range.errors).toEqual({ startedTo: ["Must be on or after startedFrom."] });
  });
});
