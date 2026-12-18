using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace CompanyBrain.Tests;

public class ApiTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task Ask_returns_answer_and_the_steps_taken()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/ask", new { question = "Which customers are at risk of churn?" }, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        body.GetProperty("steps")[0].GetProperty("tool").GetString().Should().Be("get_customers_at_risk");
        body.GetProperty("generatedBy").GetString().Should().Be("demo-planner");
    }

    [Fact]
    public async Task Weekly_insights_validate_the_date()
    {
        (await _client.GetAsync("/api/v1/insights/weekly?date=2026-03-12", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await _client.GetAsync("/api/v1/insights/weekly?date=2030-01-01", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Mcp_server_lists_the_business_tools()
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = JsonContent.Create(new { jsonrpc = "2.0", id = 1, method = "tools/list", @params = new { } }),
        };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");

        var response = await _client.SendAsync(request, TestContext.Current.CancellationToken);
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        text.Should().Contain("\"search_documents\"").And.Contain("\"compare_revenue\"").And.Contain("readOnlyHint");
    }
}
