using System.Text.Json.Serialization;
using LeaveLedger.Api.Endpoints;
using LeaveLedger.Api.Http;
using LeaveLedger.Application;
using LeaveLedger.Application.Abstractions;
using LeaveLedger.Infrastructure;
using LeaveLedger.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddOpenApi();
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.MapOpenApi();

app.MapEmployeeEndpoints();
app.MapLeaveTypeEndpoints();
app.MapHolidayEndpoints();
app.MapLeaveRequestEndpoints();
app.MapAccrualEndpoints();
app.MapAuditEndpoints();

await app.Services.InitialiseDatabaseAsync();
await app.RunAsync();
