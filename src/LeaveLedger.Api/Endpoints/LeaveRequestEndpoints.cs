using LeaveLedger.Application.Requests;

namespace LeaveLedger.Api.Endpoints;

public static class LeaveRequestEndpoints
{
    public static IEndpointRouteBuilder MapLeaveRequestEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/leave-requests").WithTags("Leave requests");

        group.MapGet("/", ([AsParameters] LeaveRequestQuery query, LeaveRequestService service, CancellationToken ct) =>
            service.ListAsync(query, ct));

        group.MapGet("/{id:int}", (int id, LeaveRequestService service, CancellationToken ct) =>
            service.GetAsync(id, ct));

        group.MapGet("/quote", ([AsParameters] LeaveQuoteQuery query, LeaveRequestService service, CancellationToken ct) =>
            service.QuoteAsync(query, ct));

        group.MapPost("/", async (SubmitLeaveRequest request, LeaveRequestService service, CancellationToken ct) =>
        {
            var submitted = await service.SubmitAsync(request, ct);
            return TypedResults.Created($"/api/leave-requests/{submitted.Id}", submitted);
        });

        group.MapPost("/{id:int}/approve", (int id, ApproveLeaveRequest? request, LeaveRequestService service, CancellationToken ct) =>
            service.ApproveAsync(id, request, ct));

        group.MapPost("/{id:int}/reject", (int id, RejectLeaveRequest request, LeaveRequestService service, CancellationToken ct) =>
            service.RejectAsync(id, request, ct));

        group.MapPost("/{id:int}/cancel", (int id, CancelLeaveRequest? request, LeaveRequestService service, CancellationToken ct) =>
            service.CancelAsync(id, request, ct));

        return app;
    }
}
