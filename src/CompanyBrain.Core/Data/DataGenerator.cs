namespace CompanyBrain.Core.Data;

/// <summary>
/// Deterministic synthetic dataset (Jan–Jun 2026) for "Northwind Pay", with two real stories hidden in it
/// that the documents explain: a PIX outage in the South (Mar 9–20) and a Basic plan price increase (Apr 1).
/// </summary>
public static class DataGenerator
{
    public static readonly DateOnly Start = new(2026, 1, 5);
    public static readonly DateOnly End = new(2026, 6, 28);
    public static readonly DateOnly OutageStart = new(2026, 3, 9);
    public static readonly DateOnly OutageEnd = new(2026, 3, 20);
    public static readonly DateOnly PriceChange = new(2026, 4, 1);

    private static readonly Dictionary<string, (int Customers, double PixShare)> RegionProfile = new()
    {
        ["Southeast"] = (120, 0.45), ["South"] = (60, 0.75), ["Northeast"] = (60, 0.70), ["Midwest"] = (35, 0.50), ["North"] = (25, 0.55),
    };

    private static readonly (string Plan, decimal Ticket, double Weight)[] Plans = [("Basic", 49m, 0.55), ("Pro", 180m, 0.35), ("Enterprise", 900m, 0.10)];
    private static readonly string[] TicketCategories = ["Payments", "Billing", "Login", "Bug", "Feature"];

    public static CompanyData Generate(int seed = 42)
    {
        var rng = new Random(seed);
        var customers = new List<Customer>();
        foreach (var (region, profile) in RegionProfile)
        {
            for (var i = 0; i < profile.Customers; i++)
            {
                var r = rng.NextDouble();
                var plan = r < Plans[0].Weight ? "Basic" : r < Plans[0].Weight + Plans[1].Weight ? "Pro" : "Enterprise";
                customers.Add(new Customer($"C{customers.Count + 1:0000}", $"Merchant {customers.Count + 1}", region, plan));
            }
        }

        var orders = new List<Order>();
        var tickets = new List<Ticket>();
        for (var day = Start; day <= End; day = day.AddDays(1))
        {
            var growth = 1 + (day.DayNumber - Start.DayNumber) / 365.0 * 0.25; // ~25% yearly growth
            var weekend = day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? 0.6 : 1.0;
            var northeastBoost = day >= new DateOnly(2026, 2, 1) ? 1.15 : 1.0; // new sales team

            foreach (var c in customers)
            {
                var plan = Plans.First(p => p.Plan == c.Plan);
                var daily = (c.Plan == "Enterprise" ? 0.9 : c.Plan == "Pro" ? 0.7 : 0.5) * growth * weekend * (c.Region == "Northeast" ? northeastBoost : 1);
                if (c.Plan == "Basic" && day >= PriceChange) daily *= 0.86; // churn after the price increase

                var count = Poisson(rng, daily);
                for (var k = 0; k < count; k++)
                {
                    var channel = rng.NextDouble() < RegionProfile[c.Region].PixShare ? "Pix" : rng.NextDouble() < 0.8 ? "Card" : "Boleto";
                    var outage = c.Region == "South" && channel == "Pix" && day >= OutageStart && day <= OutageEnd;
                    if (outage && rng.NextDouble() < 0.8) continue; // 80% of PIX attempts failed
                    var amount = Math.Round(plan.Ticket * (decimal)(0.6 + rng.NextDouble() * 0.8) * (c.Plan == "Basic" && day >= PriceChange ? 1.2m : 1m), 2);
                    orders.Add(new Order(orders.Count + 1, day, c.Id, c.Region, c.Plan, channel, amount));
                }

                var ticketRate = 0.012 * (c.Plan == "Basic" && day >= PriceChange && day < PriceChange.AddDays(30) ? 2.0 : 1.0);
                if (c.Region == "South" && day >= OutageStart && day <= OutageEnd) ticketRate += 0.10;
                if (rng.NextDouble() < ticketRate)
                {
                    var category = c.Region == "South" && day >= OutageStart && day <= OutageEnd && rng.NextDouble() < 0.85 ? "Payments"
                        : c.Plan == "Basic" && day >= PriceChange && day < PriceChange.AddDays(30) && rng.NextDouble() < 0.5 ? "Billing"
                        : TicketCategories[rng.Next(TicketCategories.Length)];
                    tickets.Add(new Ticket(tickets.Count + 1, day, c.Id, c.Region, category, Subject(category, rng)));
                }
            }
        }
        return new CompanyData(customers, orders, tickets);
    }

    private static string Subject(string category, Random rng) => category switch
    {
        "Payments" => rng.Next(2) == 0 ? "Customers cannot pay with PIX at checkout" : "PIX payment timing out",
        "Billing" => rng.Next(2) == 0 ? "Why did my monthly fee increase?" : "Invoice amount is different",
        "Login" => "Cannot log in to the dashboard",
        "Bug" => "Report export shows wrong totals",
        _ => "Feature request: recurring payments",
    };

    private static int Poisson(Random rng, double lambda)
    {
        var l = Math.Exp(-lambda);
        var k = 0;
        var p = 1.0;
        do { k++; p *= rng.NextDouble(); } while (p > l);
        return k - 1;
    }
}
