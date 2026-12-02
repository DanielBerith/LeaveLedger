using LeaveLedger.Application.LeaveTypes;

namespace LeaveLedger.Api.Endpoints;

public static class LeaveTypeEndpoints
{
    public static IEndpointRouteBuilder MapLeaveTypeEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/leave-types").WithTags("Leave types");

        group.MapGet("/", ([AsParameters] LeaveTypeQuery query, LeaveTypeService service, CancellationToken ct) =>
            service.ListAsync(query, ct));

        group.MapGet("/{id:int}", (int id, LeaveTypeService service, CancellationToken ct) =>
            service.GetAsync(id, ct));

        group.MapPost("/", async (CreateLeaveTypeRequest request, LeaveTypeService service, CancellationToken ct) =>
        {
            var leaveType = await service.CreateAsync(request, ct);
            return TypedResults.Created($"/api/leave-types/{leaveType.Id}", leaveType);
        });

        group.MapPut("/{id:int}", (int id, UpdateLeaveTypeRequest request, LeaveTypeService service, CancellationToken ct) =>
            service.UpdateAsync(id, request, ct));

        group.MapPost("/{id:int}/deactivate", (int id, LeaveTypeService service, CancellationToken ct) =>
            service.DeactivateAsync(id, ct));

        group.MapPost("/{id:int}/activate", (int id, LeaveTypeService service, CancellationToken ct) =>
            service.ActivateAsync(id, ct));

        return app;
    }
}
