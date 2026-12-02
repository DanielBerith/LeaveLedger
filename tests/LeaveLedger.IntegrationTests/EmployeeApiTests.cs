using System.Net;
using LeaveLedger.Application.Common;
using LeaveLedger.Application.Employees;
using LeaveLedger.IntegrationTests.Infrastructure;

namespace LeaveLedger.IntegrationTests;

public class EmployeeApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api();

    [Fact]
    public async Task Created_employee_has_a_start_date_and_a_location()
    {
        var response = await _api.Client.PostJsonAsync(
            "/api/employees",
            new CreateEmployeeRequest("e-201", "Employee 201", "User201@Example.com", "Department A", new DateOnly(2026, 2, 16)));

        var employee = await response.ReadAsync<EmployeeDto>(HttpStatusCode.Created);
        Assert.Equal($"/api/employees/{employee.Id}", response.Headers.Location?.OriginalString);
        Assert.Equal(("E-201", "user201@example.com", new DateOnly(2026, 2, 16), true), (employee.EmployeeNumber, employee.Email, employee.StartDate, employee.IsActive));
        Assert.Equal(employee, await _api.Client.GetOkAsync<EmployeeDto>($"/api/employees/{employee.Id}"));
    }

    [Fact]
    public async Task Missing_fields_are_reported_together()
    {
        var problem = await (await _api.Client.PostJsonAsync("/api/employees", new CreateEmployeeRequest(null, null, "bad", null, null)))
            .ProblemAsync(HttpStatusCode.BadRequest);

        foreach (var field in new[] { "employeeNumber", "displayName", "email", "department", "startDate" })
        {
            Assert.NotEmpty(problem.FieldErrors(field));
        }
    }

    [Fact]
    public async Task Start_date_more_than_a_year_ahead_is_refused()
    {
        var problem = await (await _api.Client.PostJsonAsync(
                "/api/employees",
                new CreateEmployeeRequest("E-202", "Employee 202", "user202@example.com", "Department A", new DateOnly(2027, 3, 18))))
            .ProblemAsync(HttpStatusCode.BadRequest);

        Assert.Equal(["Must be on or before 2027-03-17."], problem.FieldErrors("startDate"));
    }

    [Fact]
    public async Task Employee_numbers_and_emails_are_unique()
    {
        var existing = await _api.CreateEmployeeAsync();

        var sameNumber = await _api.Client.PostJsonAsync(
            "/api/employees",
            new CreateEmployeeRequest(existing.EmployeeNumber.ToLowerInvariant(), "Employee X", "other1@example.com", "Department A", TestApi.DefaultStartDate));
        var sameEmail = await _api.Client.PostJsonAsync(
            "/api/employees",
            new CreateEmployeeRequest(TestApi.UniqueCode("E"), "Employee Y", existing.Email.ToUpperInvariant(), "Department A", TestApi.DefaultStartDate));

        await sameNumber.ProblemAsync(HttpStatusCode.Conflict);
        await sameEmail.ProblemAsync(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Update_changes_contact_details()
    {
        var employee = await _api.CreateEmployeeAsync();

        var updated = await (await _api.Client.PutJsonAsync($"/api/employees/{employee.Id}", new UpdateEmployeeRequest("Employee Renamed", "renamed1@example.com", "Department B")))
            .ReadAsync<EmployeeDto>();

        Assert.Equal(("Employee Renamed", "renamed1@example.com", "Department B"), (updated.DisplayName, updated.Email, updated.Department));
        Assert.Equal(employee.StartDate, updated.StartDate);
    }

    [Fact]
    public async Task Update_cannot_take_another_employees_email()
    {
        var first = await _api.CreateEmployeeAsync();
        var second = await _api.CreateEmployeeAsync();

        var response = await _api.Client.PutJsonAsync($"/api/employees/{second.Id}", new UpdateEmployeeRequest("Employee", first.Email, "Department A"));

        await response.ProblemAsync(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Deactivate_and_activate_change_the_flag_once()
    {
        var employee = await _api.CreateEmployeeAsync();

        var inactive = await (await _api.Client.PostAsync($"/api/employees/{employee.Id}/deactivate", null)).ReadAsync<EmployeeDto>();
        var again = await (await _api.Client.PostAsync($"/api/employees/{employee.Id}/deactivate", null)).ProblemAsync(HttpStatusCode.UnprocessableEntity);
        var active = await (await _api.Client.PostAsync($"/api/employees/{employee.Id}/activate", null)).ReadAsync<EmployeeDto>();

        Assert.False(inactive.IsActive);
        Assert.Equal("employee_already_inactive", again.Code());
        Assert.True(active.IsActive);
    }

    [Fact]
    public async Task Unknown_employee_is_not_found()
    {
        var problem = await (await _api.Client.GetAsync("/api/employees/999999")).ProblemAsync(HttpStatusCode.NotFound);

        Assert.Equal("Employee 999999 was not found.", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task List_filters_by_department_activity_and_start_date()
    {
        var department = TestApi.UniqueCode("Dept ");
        var early = await _api.CreateEmployeeAsync(new DateOnly(2024, 1, 1), department);
        var late = await _api.CreateEmployeeAsync(new DateOnly(2026, 1, 1), department);
        var inactive = await _api.CreateEmployeeAsync(new DateOnly(2025, 1, 1), department);
        await _api.Client.PostAsync($"/api/employees/{inactive.Id}/deactivate", null);

        var all = await _api.Client.GetOkAsync<PagedResult<EmployeeDto>>($"/api/employees?department={Uri.EscapeDataString(department)}");
        var active = await _api.Client.GetOkAsync<PagedResult<EmployeeDto>>($"/api/employees?department={Uri.EscapeDataString(department)}&isActive=true");
        var started2025OrLater = await _api.Client.GetOkAsync<PagedResult<EmployeeDto>>(
            $"/api/employees?department={Uri.EscapeDataString(department)}&startedFrom=2025-01-01&startedTo=2026-12-31");

        Assert.Equal(3, all.TotalCount);
        Assert.Equal([early.Id, late.Id], active.Items.Select(e => e.Id).Order());
        Assert.Equal([late.Id, inactive.Id], started2025OrLater.Items.Select(e => e.Id).Order());
    }

    [Fact]
    public async Task List_searches_numbers_and_pages()
    {
        var first = await _api.CreateEmployeeAsync();
        await _api.CreateEmployeeAsync();

        var found = await _api.Client.GetOkAsync<PagedResult<EmployeeDto>>($"/api/employees?search={first.EmployeeNumber[1..]}");
        var page = await _api.Client.GetOkAsync<PagedResult<EmployeeDto>>("/api/employees?pageSize=1&page=2");

        Assert.Equal(first.Id, Assert.Single(found.Items).Id);
        Assert.Single(page.Items);
        Assert.True(page.HasPreviousPage);
    }
}
