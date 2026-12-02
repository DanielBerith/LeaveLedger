using LeaveLedger.Application.Accruals;
using LeaveLedger.Application.Audit;

namespace LeaveLedger.Api.Endpoints;

public static class AccrualEndpoints
{
    public static IEndpointRouteBuilder MapAccrualEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/accruals").WithTags("Accruals");

        group.MapPost("/run", async (RunAccrualRequest? request, AccrualService service, CancellationToken ct) =>
        {
            var run = await service.RunAsync(request, ct);
            return TypedResults.Created($"/api/accruals/runs/{run.Id}", run);
        });

        group.MapGet("/runs", ([AsParameters] AccrualRunQuery query, AccrualService service, CancellationToken ct) =>
            service.ListAsync(query, ct));

        group.MapGet("/runs/{id:int}", (int id, AccrualService service, CancellationToken ct) =>
            service.GetAsync(id, ct));

        return app;
    }
}

public static class AuditEndpoints
{
    public static IEndpointRouteBuilder MapAuditEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGroup("/api/audit")
            .WithTags("Audit")
            .MapGet("/", ([AsParameters] AuditQuery query, AuditService service, CancellationToken ct) =>
                service.ListAsync(query, ct));

        return app;
    }
}
