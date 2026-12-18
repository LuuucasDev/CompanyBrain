using System.ComponentModel;
using CompanyBrain.Core.Knowledge;
using CompanyBrain.Core.Tools;
using ModelContextProtocol.Server;

namespace CompanyBrain.Api;

/// <summary>
/// Model Context Protocol server: the same business tools the in-app agent uses, available to
/// Claude Desktop, Claude Code, IDEs or any MCP-compatible agent at /mcp.
/// </summary>
[McpServerToolType]
public sealed class McpBrainTools(BusinessTools tools)
{
    [McpServerTool(Name = "search_documents", ReadOnly = true), Description("Searches Northwind Pay internal documents (postmortems, pricing notes, plans, playbooks).")]
    public IReadOnlyList<DocumentHit> SearchDocuments([Description("Keywords")] string query, int top = 4) => tools.SearchDocuments(query, top);

    [McpServerTool(Name = "get_revenue", ReadOnly = true), Description("Revenue and orders in a date range (yyyy-MM-dd) grouped by month, week, region, plan or channel.")]
    public IReadOnlyList<RevenueRow> GetRevenue(string from, string to, string groupBy = "month", string? region = null) => tools.GetRevenue(from, to, groupBy, region);

    [McpServerTool(Name = "compare_revenue", ReadOnly = true), Description("Compares revenue between a baseline period A and a period B (dates yyyy-MM-dd), grouped by region, plan or channel.")]
    public IReadOnlyList<RevenueComparison> CompareRevenue(string fromA, string toA, string fromB, string toB, string groupBy = "region") => tools.CompareRevenue(fromA, toA, fromB, toB, groupBy);

    [McpServerTool(Name = "get_ticket_stats", ReadOnly = true), Description("Support ticket counts in a date range grouped by category, region or week.")]
    public IReadOnlyList<TicketRow> GetTicketStats(string from, string to, string groupBy = "category", string? region = null) => tools.GetTicketStats(from, to, groupBy, region);

    [McpServerTool(Name = "get_customers_at_risk", ReadOnly = true), Description("Customers at risk of churn as of a date (yyyy-MM-dd).")]
    public IReadOnlyList<AtRiskCustomer> GetCustomersAtRisk(string asOf, int limit = 10) => tools.GetCustomersAtRisk(asOf, limit);

    [McpServerTool(Name = "get_dataset_info", ReadOnly = true), Description("Date range and dimensions available in the company data.")]
    public object GetDatasetInfo() => tools.GetDatasetInfo();
}
