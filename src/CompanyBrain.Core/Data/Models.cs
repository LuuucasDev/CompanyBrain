namespace CompanyBrain.Core.Data;

public static class Regions
{
    public static readonly string[] All = ["North", "Northeast", "Midwest", "Southeast", "South"];
}

public sealed record Order(int Id, DateOnly Date, string CustomerId, string Region, string Plan, string Channel, decimal Amount);

public sealed record Ticket(int Id, DateOnly Date, string CustomerId, string Region, string Category, string Subject);

public sealed record Customer(string Id, string Name, string Region, string Plan);

/// <summary>Read-only business data. In production this would be the data warehouse; here it is a generated dataset.</summary>
public sealed class CompanyData(IReadOnlyList<Customer> customers, IReadOnlyList<Order> orders, IReadOnlyList<Ticket> tickets)
{
    public IReadOnlyList<Customer> Customers { get; } = customers;
    public IReadOnlyList<Order> Orders { get; } = orders;
    public IReadOnlyList<Ticket> Tickets { get; } = tickets;
    public DateOnly FirstDay => Orders.Min(o => o.Date);
    public DateOnly LastDay => Orders.Max(o => o.Date);
}
