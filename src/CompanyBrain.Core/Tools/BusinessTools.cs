using System.ComponentModel;
using System.Globalization;
using CompanyBrain.Core.Data;
using CompanyBrain.Core.Knowledge;

namespace CompanyBrain.Core.Tools;

public sealed record RevenueRow(string Key, decimal Revenue, int Orders);
public sealed record RevenueComparison(string Key, decimal RevenueA, decimal RevenueB, decimal Delta, double DeltaPercent);
public sealed record TicketRow(string Key, int Tickets, string TopSubject);
public sealed record AtRiskCustomer(string CustomerId, string Name, string Region, string Plan, int OrdersLast30Days, double AvgOrdersPrevious90Days, double DropPercent, int TicketsLast30Days);

/// <summary>
/// Read-only, parameterised business queries. The same methods are exposed to the in-app agent
/// (function calling) and to external agents through the MCP server. The model never writes SQL:
/// it can only call these safe, typed functions.
/// </summary>
public sealed class BusinessTools(CompanyData data, DocumentIndex documents)
{
    private static readonly string[] GroupOptions = ["month", "week", "region", "plan", "channel"];

    [Description("Searches internal documents (postmortems, pricing notes, plans, playbooks). Use it to explain WHY numbers changed.")]
    public IReadOnlyList<DocumentHit> SearchDocuments(
        [Description("Keywords, e.g. 'South PIX outage March'.")] string query,
        [Description("Max results (1-6).")] int top = 4) =>
        documents.Search(query, Math.Clamp(top, 1, 6));

    [Description("Revenue and order count in a date range, grouped by month, week, region, plan or channel.")]
    public IReadOnlyList<RevenueRow> GetRevenue(
        [Description("Start date, yyyy-MM-dd (inclusive).")] string from,
        [Description("End date, yyyy-MM-dd (inclusive).")] string to,
        [Description("One of: month, week, region, plan, channel.")] string groupBy = "month",
        [Description("Optional region filter (North, Northeast, Midwest, Southeast, South).")] string? region = null) =>
        Filter(from, to, region).GroupBy(o => Key(o, groupBy))
            .Select(g => new RevenueRow(g.Key, g.Sum(o => o.Amount), g.Count()))
            .OrderBy(r => r.Key, StringComparer.Ordinal).ToList();

    [Description("Compares revenue between two periods (A = baseline, B = period of interest) grouped by a dimension. Use it to find where a drop or growth happened.")]
    public IReadOnlyList<RevenueComparison> CompareRevenue(string fromA, string toA, string fromB, string toB,
        [Description("One of: region, plan, channel.")] string groupBy = "region")
    {
        var a = Filter(fromA, toA, null).GroupBy(o => Key(o, groupBy)).ToDictionary(g => g.Key, g => g.Sum(o => o.Amount));
        var b = Filter(fromB, toB, null).GroupBy(o => Key(o, groupBy)).ToDictionary(g => g.Key, g => g.Sum(o => o.Amount));
        // Normalise by number of days so periods of different length are comparable.
        var daysA = Days(fromA, toA);
        var daysB = Days(fromB, toB);
        return a.Keys.Union(b.Keys)
            .Select(k =>
            {
                var ra = Math.Round(a.GetValueOrDefault(k) / daysA * daysB, 2);
                var rb = b.GetValueOrDefault(k);
                return new RevenueComparison(k, ra, rb, rb - ra, ra == 0 ? 0 : Math.Round((double)((rb - ra) / ra) * 100, 1));
            })
            .OrderBy(c => c.DeltaPercent).ToList();
    }

    [Description("Support ticket counts in a date range grouped by category, region or week, with the most frequent subject.")]
    public IReadOnlyList<TicketRow> GetTicketStats(string from, string to,
        [Description("One of: category, region, week.")] string groupBy = "category",
        [Description("Optional region filter.")] string? region = null)
    {
        var (f, t) = (Parse(from), Parse(to));
        return data.Tickets.Where(x => x.Date >= f && x.Date <= t && (region is null || x.Region.Equals(region, StringComparison.OrdinalIgnoreCase)))
            .GroupBy(x => groupBy switch { "region" => x.Region, "week" => WeekKey(x.Date), _ => x.Category })
            .Select(g => new TicketRow(g.Key, g.Count(), g.GroupBy(x => x.Subject).OrderByDescending(s => s.Count()).First().Key))
            .OrderByDescending(r => r.Tickets).ToList();
    }

    [Description("Customers at risk of churn as of a date: order volume down >40% vs previous 90-day average, or 3+ tickets in 30 days.")]
    public IReadOnlyList<AtRiskCustomer> GetCustomersAtRisk(string asOf, int limit = 10)
    {
        var d = Parse(asOf);
        var last30 = data.Orders.Where(o => o.Date > d.AddDays(-30) && o.Date <= d).GroupBy(o => o.CustomerId).ToDictionary(g => g.Key, g => g.Count());
        var prev90 = data.Orders.Where(o => o.Date > d.AddDays(-120) && o.Date <= d.AddDays(-30)).GroupBy(o => o.CustomerId).ToDictionary(g => g.Key, g => g.Count() / 3.0);
        var tickets = data.Tickets.Where(t => t.Date > d.AddDays(-30) && t.Date <= d).GroupBy(t => t.CustomerId).ToDictionary(g => g.Key, g => g.Count());

        return data.Customers
            .Select(c =>
            {
                var now = last30.GetValueOrDefault(c.Id);
                var before = prev90.GetValueOrDefault(c.Id);
                var drop = before == 0 ? 0 : Math.Round((1 - now / before) * 100, 1);
                return new AtRiskCustomer(c.Id, c.Name, c.Region, c.Plan, now, Math.Round(before, 1), drop, tickets.GetValueOrDefault(c.Id));
            })
            .Where(c => (c.AvgOrdersPrevious90Days >= 5 && c.DropPercent > 40) || c.TicketsLast30Days >= 3)
            .OrderByDescending(c => c.DropPercent + c.TicketsLast30Days * 10)
            .Take(Math.Clamp(limit, 1, 50)).ToList();
    }

    [Description("Date range covered by the data and the list of regions, plans and channels.")]
    public object GetDatasetInfo() => new
    {
        From = data.FirstDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        To = data.LastDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        Regions = Regions.All,
        Plans = new[] { "Basic", "Pro", "Enterprise" },
        Channels = new[] { "Pix", "Card", "Boleto" },
        Customers = data.Customers.Count,
        Documents = documents.Count,
    };

    private IEnumerable<Order> Filter(string from, string to, string? region)
    {
        var (f, t) = (Parse(from), Parse(to));
        return data.Orders.Where(o => o.Date >= f && o.Date <= t && (region is null || o.Region.Equals(region, StringComparison.OrdinalIgnoreCase)));
    }

    private static string Key(Order o, string groupBy) => groupBy.ToLowerInvariant() switch
    {
        "region" => o.Region,
        "plan" => o.Plan,
        "channel" => o.Channel,
        "week" => WeekKey(o.Date),
        "month" => o.Date.ToString("yyyy-MM", CultureInfo.InvariantCulture),
        _ => throw new ArgumentException($"groupBy must be one of: {string.Join(", ", GroupOptions)}."),
    };

    internal static string WeekKey(DateOnly d) => d.AddDays(-(((int)d.DayOfWeek + 6) % 7)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static decimal Days(string from, string to) => Parse(to).DayNumber - Parse(from).DayNumber + 1;

    public static DateOnly Parse(string date) =>
        DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d : throw new ArgumentException($"Invalid date '{date}'. Use yyyy-MM-dd.");
}
