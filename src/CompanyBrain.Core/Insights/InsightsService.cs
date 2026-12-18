using System.ComponentModel;
using System.Globalization;
using CompanyBrain.Core.Data;
using CompanyBrain.Core.Knowledge;
using CompanyBrain.Core.Tools;

namespace CompanyBrain.Core.Insights;

public sealed record Finding(string Kind, string Severity, string Title, string Detail, IReadOnlyList<DocumentHit> RelatedDocuments);

[Description("Relatório executivo semanal.")]
public sealed record WeeklyBrief(
    [property: Description("Manchete de uma frase com o fato mais importante da semana.")] string Headline,
    [property: Description("3 a 6 bullets com os destaques, cada um com número e causa provável.")] IReadOnlyList<string> Highlights,
    [property: Description("Ações recomendadas, objetivas, com responsável sugerido.")] IReadOnlyList<string> RecommendedActions);

public sealed record WeeklyReport(string WeekStart, string WeekEnd, decimal Revenue, double RevenueChangePercent, IReadOnlyList<Finding> Findings, WeeklyBrief Brief, string WrittenBy);

public interface IBriefWriter
{
    string Name { get; }
    Task<WeeklyBrief> WriteAsync(string weekStart, decimal revenue, double change, IReadOnlyList<Finding> findings, CancellationToken ct);
}

/// <summary>
/// Detection is deterministic (statistics over the data); the LLM only writes the narrative.
/// Each finding is enriched with the documents that most likely explain it.
/// </summary>
public sealed class InsightsService(CompanyData data, BusinessTools tools, IBriefWriter writer)
{
    public const double RegionDropThreshold = -30;
    public const double TicketSpikeThreshold = 50;

    public async Task<WeeklyReport> BuildAsync(DateOnly anyDayInWeek, CancellationToken ct)
    {
        var start = BusinessTools.Parse(BusinessTools.WeekKey(anyDayInWeek));
        var end = start.AddDays(6);
        var (prevStart, prevEnd) = (start.AddDays(-28), start.AddDays(-1)); // 4-week baseline
        static string S(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        var findings = new List<Finding>();

        foreach (var r in tools.CompareRevenue(S(prevStart), S(prevEnd), S(start), S(end), "region").Where(r => r.DeltaPercent <= RegionDropThreshold))
        {
            findings.Add(new("revenue_drop", r.DeltaPercent <= -30 ? "high" : "medium", $"Revenue in {r.Key} down {Math.Abs(r.DeltaPercent):0}%",
                $"R$ {r.RevenueB:N0} this week vs R$ {r.RevenueA:N0} weekly average in the previous 4 weeks.",
                Related(tools.SearchDocuments($"{r.Key} revenue drop {start:MMMM} outage", 4), r.Key)));
        }

        var now = tools.GetTicketStats(S(start), S(end));
        var before = tools.GetTicketStats(S(prevStart), S(prevEnd)).ToDictionary(t => t.Key, t => t.Tickets / 4.0);
        foreach (var t in now)
        {
            var baseline = before.GetValueOrDefault(t.Key);
            var change = baseline == 0 ? 100 : (t.Tickets - baseline) / baseline * 100;
            if (t.Tickets >= 10 && change >= TicketSpikeThreshold)
            {
                var regions = tools.GetTicketStats(S(start), S(end), "region", null);
                findings.Add(new("ticket_spike", change >= 150 ? "high" : "medium", $"{t.Key} tickets up {change:0}%",
                    $"{t.Tickets} tickets vs {baseline:0} weekly average. Most common: \"{t.TopSubject}\". Top region: {(regions.Count > 0 ? regions[0].Key : "n/a")}.",
                    Related(tools.SearchDocuments($"{t.Key} {t.TopSubject}", 4), null)));
            }
        }

        var atRisk = tools.GetCustomersAtRisk(S(end), 50);
        if (atRisk.Count > 0)
        {
            var byPlan = atRisk.GroupBy(c => c.Plan).OrderByDescending(g => g.Count()).First();
            findings.Add(new("churn_risk", atRisk.Count >= 15 ? "high" : "medium", $"{atRisk.Count} customers at risk of churn",
                $"Most at-risk customers are on the {byPlan.Key} plan ({byPlan.Count()}). Top: {string.Join(", ", atRisk.Take(3).Select(c => $"{c.Name} ({c.Region}, -{c.DropPercent:0}%)"))}.",
                Related(tools.SearchDocuments($"churn {byPlan.Key} plan price", 4), byPlan.Key)));
        }

        return await FinishAsync(start, end, prevStart, prevEnd, findings, ct);
    }

    /// <summary>One section per document, and only documents that mention the subject of the finding.</summary>
    private static List<DocumentHit> Related(IReadOnlyList<DocumentHit> hits, string? mustMention) =>
        hits.Where(h => mustMention is null || h.Text.Contains(mustMention, StringComparison.OrdinalIgnoreCase) || h.Document.Contains(mustMention, StringComparison.OrdinalIgnoreCase))
            .GroupBy(h => h.Document).Select(g => g.First()).Take(2).ToList();

    private async Task<WeeklyReport> FinishAsync(DateOnly start, DateOnly end, DateOnly prevStart, DateOnly prevEnd, List<Finding> findings, CancellationToken ct)
    {
        static string S(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var revenue = data.Orders.Where(o => o.Date >= start && o.Date <= end).Sum(o => o.Amount);
        var baselineRevenue = data.Orders.Where(o => o.Date >= prevStart && o.Date <= prevEnd).Sum(o => o.Amount) / 4;
        var change2 = baselineRevenue == 0 ? 0 : Math.Round((double)((revenue - baselineRevenue) / baselineRevenue) * 100, 1);

        var brief = await writer.WriteAsync(S(start), revenue, change2, findings, ct);
        return new WeeklyReport(S(start), S(end), revenue, change2, findings, brief, writer.Name);
    }
}

/// <summary>Template-based brief for demo mode (no API key).</summary>
public sealed class TemplateBriefWriter : IBriefWriter
{
    public string Name => "template";

    public Task<WeeklyBrief> WriteAsync(string weekStart, decimal revenue, double change, IReadOnlyList<Finding> findings, CancellationToken ct)
    {
        var top = findings.OrderBy(f => f.Severity == "high" ? 0 : 1).FirstOrDefault();
        var headline = top is null ? $"Semana estável: receita de R$ {revenue:N0} ({change:+0.0;-0.0}% vs média)." : $"{top.Title} — {top.Detail}";
        var highlights = findings.Select(f => $"{f.Title}: {f.Detail}" + (f.RelatedDocuments.Count > 0 ? $" (ver: {f.RelatedDocuments[0].Document})" : string.Empty)).ToList();
        var actions = findings.Select(f => f.Kind switch
        {
            "revenue_drop" => "Payments Platform: confirmar a causa da queda e o status do plano de ação do incidente relacionado.",
            "ticket_spike" => "Suporte: abrir incidente se o volume continuar acima do normal e priorizar a fila da categoria.",
            _ => "Customer Success: contatar os clientes em risco com maior volume ainda esta semana.",
        }).Distinct().ToList();
        return Task.FromResult(new WeeklyBrief(headline, highlights.Count > 0 ? highlights : ["Nenhuma anomalia relevante detectada."], actions));
    }
}
