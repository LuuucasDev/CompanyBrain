using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using CompanyBrain.Core.Knowledge;
using CompanyBrain.Core.Tools;

namespace CompanyBrain.Core.Agent;

/// <summary>
/// Offline agent for demo mode: a deterministic planner that chooses tools by intent and composes the
/// answer from their results. It shows the same multi-step investigation the LLM agent performs.
/// </summary>
public sealed class DemoBrainAgent(BusinessTools tools) : IBrainAgent
{
    private static readonly Dictionary<string, int> Months = new(StringComparer.OrdinalIgnoreCase)
    {
        ["january"] = 1, ["janeiro"] = 1, ["february"] = 2, ["fevereiro"] = 2, ["march"] = 3, ["marco"] = 3, ["março"] = 3,
        ["april"] = 4, ["abril"] = 4, ["may"] = 5, ["maio"] = 5, ["june"] = 6, ["junho"] = 6,
    };

    public Task<AgentAnswer> AskAsync(string question, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var steps = new List<ToolCall>();
        T Call<T>(string name, object args, Func<T> run)
        {
            var result = run();
            var json = JsonSerializer.Serialize(result);
            steps.Add(new ToolCall(name, JsonSerializer.Serialize(args), json.Length > 300 ? json[..300] + "…" : json));
            return result;
        }

        var q = question.ToLowerInvariant();
        var month = Months.FirstOrDefault(m => q.Contains(m.Key, StringComparison.Ordinal)).Value;
        var sb = new StringBuilder();

        if (month > 0 && (q.Contains("drop", StringComparison.Ordinal) || q.Contains("fell", StringComparison.Ordinal) || q.Contains("caí", StringComparison.Ordinal) || q.Contains("cai", StringComparison.Ordinal) || q.Contains("why", StringComparison.Ordinal) || q.Contains("por que", StringComparison.Ordinal)))
        {
            var (fromB, toB) = MonthRange(month);
            var (fromA, toA) = MonthRange(month - 1);
            var cmp = Call("compare_revenue", new { fromA, toA, fromB, toB, groupBy = "region" }, () => tools.CompareRevenue(fromA, toA, fromB, toB, "region"));
            var worst = cmp[0];
            var channels = Call("compare_revenue", new { fromA, toA, fromB, toB, groupBy = "channel" }, () => tools.CompareRevenue(fromA, toA, fromB, toB, "channel"));
            var tickets = Call("get_ticket_stats", new { from = fromB, to = toB, groupBy = "category", region = worst.Key }, () => tools.GetTicketStats(fromB, toB, "category", worst.Key));
            var docs = Call("search_documents", new { query = $"{worst.Key} {channels[0].Key} {MonthName(month)} outage revenue" }, () => tools.SearchDocuments($"{worst.Key} {channels[0].Key} {MonthName(month)} outage revenue", 2));

            sb.AppendLine(CultureInfo.InvariantCulture, $"The biggest change in {MonthName(month)} was in the **{worst.Key}** region ({worst.DeltaPercent:+0.0;-0.0}% vs {MonthName(month - 1)}, adjusted for days).");
            sb.AppendLine();
            sb.AppendLine(CultureInfo.InvariantCulture, $"- Revenue {worst.Key}: R$ {worst.RevenueB:N0} vs R$ {worst.RevenueA:N0} expected.");
            sb.AppendLine(CultureInfo.InvariantCulture, $"- Weakest channel overall: {channels[0].Key} ({channels[0].DeltaPercent:+0.0;-0.0}%).");
            if (tickets.Count > 0) sb.AppendLine(CultureInfo.InvariantCulture, $"- Support in {worst.Key}: {tickets[0].Tickets} {tickets[0].Key} tickets, mostly \"{tickets[0].TopSubject}\".");
            if (docs.Count > 0) sb.AppendLine(CultureInfo.InvariantCulture, $"- Explanation: {FirstSentence(docs[0].Text)} ({docs[0].Document} › {docs[0].Section})");
        }
        else if (q.Contains("churn", StringComparison.Ordinal) || q.Contains("risk", StringComparison.Ordinal) || q.Contains("risco", StringComparison.Ordinal))
        {
            var info = tools.GetDatasetInfo();
            var asOf = (string)info.GetType().GetProperty("To")!.GetValue(info)!;
            var risk = Call("get_customers_at_risk", new { asOf, limit = 5 }, () => tools.GetCustomersAtRisk(asOf, 5));
            var plan = risk.Count > 0 ? risk[0].Plan : "Basic";
            var docs = Call("search_documents", new { query = $"churn {plan} plan price" }, () => tools.SearchDocuments($"churn {plan} plan price", 2));
            sb.AppendLine(CultureInfo.InvariantCulture, $"{risk.Count} customers stand out as churn risks as of {asOf}:");
            foreach (var c in risk) sb.AppendLine(CultureInfo.InvariantCulture, $"- {c.Name} ({c.Region}, {c.Plan}): orders -{c.DropPercent:0}%, {c.TicketsLast30Days} tickets in 30 days.");
            if (docs.Count > 0) sb.AppendLine(CultureInfo.InvariantCulture, $"\nContext: {FirstSentence(docs[0].Text)} ({docs[0].Document} › {docs[0].Section})");
        }
        else if (q.Contains("ticket", StringComparison.Ordinal) || q.Contains("suporte", StringComparison.Ordinal) || q.Contains("support", StringComparison.Ordinal))
        {
            var (from, to) = month > 0 ? MonthRange(month) : ("2026-01-01", "2026-06-30");
            var stats = Call("get_ticket_stats", new { from, to, groupBy = "category" }, () => tools.GetTicketStats(from, to));
            sb.AppendLine(CultureInfo.InvariantCulture, $"Support tickets from {from} to {to}:");
            foreach (var s in stats) sb.AppendLine(CultureInfo.InvariantCulture, $"- {s.Key}: {s.Tickets} (most common: \"{s.TopSubject}\")");
        }
        else if (q.Contains("revenue", StringComparison.Ordinal) || q.Contains("receita", StringComparison.Ordinal) || q.Contains("vendas", StringComparison.Ordinal) || q.Contains("sales", StringComparison.Ordinal))
        {
            var rows = Call("get_revenue", new { from = "2026-01-01", to = "2026-06-30", groupBy = "month" }, () => tools.GetRevenue("2026-01-01", "2026-06-30", "month"));
            sb.AppendLine("Monthly revenue:");
            foreach (var r in rows) sb.AppendLine(CultureInfo.InvariantCulture, $"- {r.Key}: R$ {r.Revenue:N0} ({r.Orders} orders)");
        }
        else
        {
            var docs = Call("search_documents", new { query = question }, () => tools.SearchDocuments(question, 3));
            sb.AppendLine(docs.Count == 0 ? "I could not find information about this in the company's data or documents."
                : $"{FirstSentence(docs[0].Text)} ({docs[0].Document} › {docs[0].Section})");
        }

        return Task.FromResult(new AgentAnswer(question, sb.ToString().Trim(), steps, "demo-planner", sw.ElapsedMilliseconds));
    }

    private static (string From, string To) MonthRange(int month)
    {
        var first = new DateOnly(2026, Math.Max(1, month), 1);
        var last = first.AddMonths(1).AddDays(-1);
        return (first.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), last.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
    }

    private static string MonthName(int month) => CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(Math.Max(1, month));

    private static string FirstSentence(string text)
    {
        var i = text.IndexOf(". ", StringComparison.Ordinal);
        return i < 0 ? text : text[..(i + 1)];
    }
}
