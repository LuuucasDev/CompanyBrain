using System.Diagnostics;
using System.Text.Json;
using CompanyBrain.Core.Insights;
using CompanyBrain.Core.Tools;
using Microsoft.Extensions.AI;

namespace CompanyBrain.Core.Agent;

public sealed record ToolCall(string Tool, string Arguments, string ResultPreview);

public sealed record AgentAnswer(string Question, string Answer, IReadOnlyList<ToolCall> Steps, string GeneratedBy, long ElapsedMs);

public interface IBrainAgent
{
    Task<AgentAnswer> AskAsync(string question, CancellationToken ct);
}

public static class BrainToolset
{
    /// <summary>Exposes BusinessTools methods to the model as AIFunctions (names, descriptions and JSON schemas are generated from the C# signatures).</summary>
    public static IList<AITool> Create(BusinessTools tools) =>
    [
        AIFunctionFactory.Create(tools.SearchDocuments, "search_documents"),
        AIFunctionFactory.Create(tools.GetRevenue, "get_revenue"),
        AIFunctionFactory.Create(tools.CompareRevenue, "compare_revenue"),
        AIFunctionFactory.Create(tools.GetTicketStats, "get_ticket_stats"),
        AIFunctionFactory.Create(tools.GetCustomersAtRisk, "get_customers_at_risk"),
        AIFunctionFactory.Create(tools.GetDatasetInfo, "get_dataset_info"),
    ];
}

/// <summary>
/// Tool-using agent: Claude decides which business functions to call (possibly several, in sequence),
/// the FunctionInvokingChatClient executes them, and the final answer cites numbers and documents.
/// Every step is returned so users can audit how the answer was built.
/// </summary>
public sealed class ClaudeBrainAgent(IChatClient chat, BusinessTools tools) : IBrainAgent
{
    internal const string SystemPrompt = """
        You are the company brain of Northwind Pay, a Brazilian payments company.
        You answer questions from managers by investigating the company's data and documents with the tools provided.
        - Always ground answers in tool results. Never invent numbers.
        - For "why" questions: first locate where the change happened (compare_revenue / get_ticket_stats), then look for the explanation in documents (search_documents).
        - Call get_dataset_info first if you are unsure about the available date range.
        - Answer in the language of the question. Start with a one-sentence conclusion, then the evidence as short bullets with figures, then cite documents as (Document › Section).
        - If the data cannot answer the question, say so.
        """;

    public async Task<AgentAnswer> AskAsync(string question, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var options = new ChatOptions { Tools = BrainToolset.Create(tools), Temperature = 0 };
        var response = await chat.GetResponseAsync([new(ChatRole.System, SystemPrompt), new(ChatRole.User, question)], options, ct);
        return new AgentAnswer(question, response.Text, ExtractSteps(response.Messages), "claude", sw.ElapsedMilliseconds);
    }

    public static IReadOnlyList<ToolCall> ExtractSteps(IEnumerable<ChatMessage> messages)
    {
        var contents = messages.SelectMany(m => m.Contents).ToList();
        var results = contents.OfType<FunctionResultContent>().ToDictionary(r => r.CallId, r => r.Result);
        return contents.OfType<FunctionCallContent>()
            .Select(c => new ToolCall(c.Name, JsonSerializer.Serialize(c.Arguments), Preview(results.GetValueOrDefault(c.CallId))))
            .ToList();
    }

    private static string Preview(object? result)
    {
        var json = result is null ? "null" : result as string ?? JsonSerializer.Serialize(result);
        return json.Length > 300 ? json[..300] + "…" : json;
    }
}

public sealed class ClaudeBriefWriter(IChatClient chat) : IBriefWriter
{
    public string Name => "claude";

    public async Task<WeeklyBrief> WriteAsync(string weekStart, decimal revenue, double change, IReadOnlyList<Finding> findings, CancellationToken ct)
    {
        var payload = JsonSerializer.Serialize(new { weekStart, revenue, changeVsPrevious4WeeksPercent = change, findings }, JsonSerializerOptions.Web);
        var response = await chat.GetResponseAsync<WeeklyBrief>(
        [
            new(ChatRole.System, "Você escreve o resumo executivo semanal para a diretoria de uma empresa de pagamentos. Use apenas os achados fornecidos (detectados estatisticamente) e os documentos relacionados para explicar causas. Seja direto, use números, escreva em português."),
            new(ChatRole.User, payload),
        ], new ChatOptions { Temperature = 0.2f }, cancellationToken: ct);
        return response.Result;
    }
}
