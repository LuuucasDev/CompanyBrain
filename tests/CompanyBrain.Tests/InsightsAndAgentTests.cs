using CompanyBrain.Core.Agent;
using CompanyBrain.Core.Insights;
using Microsoft.Extensions.AI;

namespace CompanyBrain.Tests;

public class InsightsAndAgentTests
{
    [Fact]
    public async Task Weekly_report_flags_the_outage_and_links_the_postmortem()
    {
        var service = new InsightsService(Fixture.Data, Fixture.Tools(), new TemplateBriefWriter());

        var report = await service.BuildAsync(new DateOnly(2026, 3, 12), TestContext.Current.CancellationToken);

        var drop = report.Findings.Should().Contain(f => f.Kind == "revenue_drop" && f.Title.Contains("South")).Subject;
        drop.Severity.Should().Be("high");
        drop.RelatedDocuments.Should().Contain(d => d.Document.StartsWith("Postmortem"));
        report.Findings.Should().Contain(f => f.Kind == "ticket_spike" && f.Title.StartsWith("Payments"));
        report.Findings.Should().NotContain(f => f.Title.Contains("Midwest"), "normal weekly noise must not be reported as an anomaly");
    }

    [Fact]
    public async Task Quiet_week_has_no_revenue_alerts()
    {
        var report = await new InsightsService(Fixture.Data, Fixture.Tools(), new TemplateBriefWriter())
            .BuildAsync(new DateOnly(2026, 2, 18), TestContext.Current.CancellationToken);

        report.Findings.Should().NotContain(f => f.Kind == "revenue_drop");
    }

    [Fact]
    public async Task Demo_agent_investigates_in_steps_and_explains_the_drop()
    {
        var answer = await new DemoBrainAgent(Fixture.Tools()).AskAsync("Why did sales drop in March?", TestContext.Current.CancellationToken);

        answer.Steps.Select(s => s.Tool).Should().Equal("compare_revenue", "compare_revenue", "get_ticket_stats", "search_documents");
        answer.Answer.Should().Contain("South").And.Contain("PagSul");
    }

    [Fact]
    public void Agent_toolset_exposes_typed_functions_with_descriptions()
    {
        var tools = BrainToolset.Create(Fixture.Tools()).OfType<AIFunction>().ToList();

        tools.Select(t => t.Name).Should().Contain(["search_documents", "compare_revenue", "get_customers_at_risk"]);
        tools.Should().OnlyContain(t => !string.IsNullOrWhiteSpace(t.Description));
        tools.Single(t => t.Name == "get_revenue").JsonSchema.ToString().Should().Contain("groupBy");
    }

    [Fact]
    public void Agent_steps_are_extracted_from_the_function_calling_transcript()
    {
        ChatMessage[] transcript =
        [
            new(ChatRole.Assistant, [new FunctionCallContent("c1", "compare_revenue", new Dictionary<string, object?> { ["groupBy"] = "region" })]),
            new(ChatRole.Tool, [new FunctionResultContent("c1", new[] { new { Key = "South" } })]),
            new(ChatRole.Assistant, "South dropped."),
        ];

        var steps = ClaudeBrainAgent.ExtractSteps(transcript);

        steps.Should().ContainSingle().Which.ResultPreview.Should().Contain("South");
    }
}
