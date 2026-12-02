using LeaveLedger.Application.Holidays;

namespace LeaveLedger.Api.Endpoints;

public static class HolidayEndpoints
{
    public static IEndpointRouteBuilder MapHolidayEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/holidays").WithTags("Holiday calendar");

        group.MapGet("/", ([AsParameters] HolidayQuery query, HolidayService service, CancellationToken ct) =>
            service.ListAsync(query, ct));

        group.MapGet("/{id:int}", (int id, HolidayService service, CancellationToken ct) =>
            service.GetAsync(id, ct));

        group.MapPost("/", async (HolidayRequest request, HolidayService service, CancellationToken ct) =>
        {
            var holiday = await service.CreateAsync(request, ct);
            return TypedResults.Created($"/api/holidays/{holiday.Id}", holiday);
        });

        group.MapPut("/{id:int}", (int id, HolidayRequest request, HolidayService service, CancellationToken ct) =>
            service.UpdateAsync(id, request, ct));

        group.MapDelete("/{id:int}", async (int id, HolidayService service, CancellationToken ct) =>
        {
            await service.DeleteAsync(id, ct);
            return TypedResults.NoContent();
        });

        group.MapGet("/working-days", ([AsParameters] WorkingDaysQuery query, HolidayService service, CancellationToken ct) =>
            service.WorkingDaysAsync(query, ct));

        return app;
    }
}
