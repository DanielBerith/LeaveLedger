using LeaveLedger.Application.Balances;
using LeaveLedger.Application.Employees;

namespace LeaveLedger.Api.Endpoints;

public static class EmployeeEndpoints
{
    public static IEndpointRouteBuilder MapEmployeeEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/employees").WithTags("Employees");

        group.MapGet("/", ([AsParameters] EmployeeQuery query, EmployeeService service, CancellationToken ct) =>
            service.ListAsync(query, ct));

        group.MapGet("/{id:int}", (int id, EmployeeService service, CancellationToken ct) =>
            service.GetAsync(id, ct));

        group.MapPost("/", async (CreateEmployeeRequest request, EmployeeService service, CancellationToken ct) =>
        {
            var employee = await service.CreateAsync(request, ct);
            return TypedResults.Created($"/api/employees/{employee.Id}", employee);
        });

        group.MapPut("/{id:int}", (int id, UpdateEmployeeRequest request, EmployeeService service, CancellationToken ct) =>
            service.UpdateAsync(id, request, ct));

        group.MapPost("/{id:int}/deactivate", (int id, EmployeeService service, CancellationToken ct) =>
            service.DeactivateAsync(id, ct));

        group.MapPost("/{id:int}/activate", (int id, EmployeeService service, CancellationToken ct) =>
            service.ActivateAsync(id, ct));

        group.MapGet("/{id:int}/balances", (int id, [AsParameters] BalanceQuery query, BalanceService service, CancellationToken ct) =>
            service.GetBalancesAsync(id, query, ct));

        group.MapGet("/{id:int}/ledger", (int id, [AsParameters] LedgerQuery query, BalanceService service, CancellationToken ct) =>
            service.GetLedgerAsync(id, query, ct));

        return app;
    }
}
