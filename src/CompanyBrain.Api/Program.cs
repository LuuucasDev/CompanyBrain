using System.Threading.RateLimiting;
using Anthropic;
using Anthropic.Core;
using CompanyBrain.Api;
using CompanyBrain.Core.Agent;
using CompanyBrain.Core.Data;
using CompanyBrain.Core.Insights;
using CompanyBrain.Core.Knowledge;
using CompanyBrain.Core.Tools;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.AI;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton(_ => DataGenerator.Generate());
builder.Services.AddSingleton(_ => DocumentIndex.FromMarkdownFiles(Path.Combine(AppContext.BaseDirectory, "documents")));
builder.Services.AddSingleton<BusinessTools>();
builder.Services.AddSingleton<InsightsService>();

var apiKey = builder.Configuration["Anthropic:ApiKey"];
if (string.IsNullOrWhiteSpace(apiKey))
{
    builder.Services.AddSingleton<IBrainAgent, DemoBrainAgent>();
    builder.Services.AddSingleton<IBriefWriter, TemplateBriefWriter>();
}
else
{
    builder.Services.AddChatClient(_ => new AnthropicClient(new ClientOptions { ApiKey = apiKey })
            .AsIChatClient(builder.Configuration["Anthropic:Model"] ?? "claude-sonnet-5-5", 4096))
        .UseFunctionInvocation(configure: f => f.MaximumIterationsPerRequest = 8) // agent loop: call tools until done
        .UseLogging()
        .UseOpenTelemetry(sourceName: "CompanyBrain.AI", configure: c => c.EnableSensitiveData = false);
    builder.Services.AddSingleton<IBrainAgent, ClaudeBrainAgent>();
    builder.Services.AddSingleton<IBriefWriter, ClaudeBriefWriter>();
}

builder.Services.AddSingleton<WeeklyInsightsJob>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<WeeklyInsightsJob>());

builder.Services.AddMcpServer(o => o.ServerInfo = new() { Name = "company-brain", Version = "1.0.0" })
    .WithHttpTransport(o => o.Stateless = true)
    .WithTools<McpBrainTools>();

builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("ai", ctx => RateLimitPartition.GetFixedWindowLimiter(ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 15, Window = TimeSpan.FromMinutes(1) }));
});

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseRateLimiter();
app.MapOpenApi();
app.MapScalarApiReference(o => o.WithTitle("CompanyBrain API"));
app.MapHealthChecks("/health");
app.MapGet("/", () => Results.Redirect("/scalar")).ExcludeFromDescription();
app.MapMcp("/mcp");

var api = app.MapGroup("/api/v1");

api.MapPost("/ask", async Task<Results<Ok<AgentAnswer>, ProblemHttpResult>> (AskRequest request, IBrainAgent agent, CancellationToken ct) =>
        string.IsNullOrWhiteSpace(request.Question) || request.Question.Length > 1000
            ? TypedResults.Problem("The question must have between 1 and 1000 characters.", statusCode: StatusCodes.Status400BadRequest)
            : TypedResults.Ok(await agent.AskAsync(request.Question.Trim(), ct)))
    .RequireRateLimiting("ai").WithTags("Agent")
    .WithSummary("Ask the company brain. The agent investigates data and documents with tools and returns every step it took.");

api.MapGet("/insights/weekly", async Task<Results<Ok<WeeklyReport>, ProblemHttpResult>> (string? date, InsightsService insights, CompanyData data, CancellationToken ct) =>
    {
        var day = date is null ? data.LastDay : DateOnly.TryParse(date, out var d) ? d : (DateOnly?)null;
        if (day is null || day < data.FirstDay.AddDays(28) || day > data.LastDay)
            return TypedResults.Problem($"Use a date between {data.FirstDay.AddDays(28):yyyy-MM-dd} and {data.LastDay:yyyy-MM-dd}.", statusCode: StatusCodes.Status400BadRequest);
        return TypedResults.Ok(await insights.BuildAsync(day.Value, ct));
    })
    .RequireRateLimiting("ai").WithTags("Insights")
    .WithSummary("Executive report for the week containing the date: anomalies detected statistically, explained with documents.");

api.MapGet("/insights/latest", Results<Ok<WeeklyReport>, NoContent> (WeeklyInsightsJob job) =>
        job.Latest is { } r ? TypedResults.Ok(r) : TypedResults.NoContent())
    .WithTags("Insights").WithSummary("Latest report produced by the weekly background job.");

api.MapGet("/tools", (BusinessTools tools) => BrainToolset.Create(tools).OfType<AIFunction>().Select(f => new { f.Name, f.Description, f.JsonSchema }))
    .WithTags("Agent").WithSummary("Tools available to the agent (also exposed via MCP at /mcp).");

app.Run();


public partial class Program;
