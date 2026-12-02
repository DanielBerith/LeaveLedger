using System.Net;
using System.Text;
using LeaveLedger.IntegrationTests.Infrastructure;

namespace LeaveLedger.IntegrationTests;

public class ProblemDetailsTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task Unknown_route_returns_404()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/api/does-not-exist")).StatusCode);
    }

    [Fact]
    public async Task Malformed_json_returns_400()
    {
        using var content = new StringContent("{ \"employeeId\": ", Encoding.UTF8, "application/json");

        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostAsync("/api/leave-requests", content)).StatusCode);
    }

    [Fact]
    public async Task Unknown_enum_value_in_a_query_returns_400()
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.GetAsync("/api/leave-requests?status=Archived")).StatusCode);
    }

    [Fact]
    public async Task Validation_problem_uses_the_standard_shape()
    {
        var problem = await (await _client.PostJsonAsync("/api/holidays", new { name = "" })).ProblemAsync(HttpStatusCode.BadRequest);

        Assert.Equal(400, problem.GetProperty("status").GetInt32());
        Assert.Equal("One or more validation errors occurred.", problem.GetProperty("title").GetString());
        Assert.True(problem.TryGetProperty("errors", out _));
    }

    [Fact]
    public async Task Open_api_document_is_served()
    {
        var response = await _client.GetAsync("/openapi/v1.json");

        await response.ShouldHaveStatusAsync(HttpStatusCode.OK);
        Assert.Contains("/api/leave-requests/{id}/approve", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }
}
