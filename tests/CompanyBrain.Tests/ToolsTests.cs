using CompanyBrain.Core.Data;

namespace CompanyBrain.Tests;

public class ToolsTests
{
    private readonly Core.Tools.BusinessTools _tools = Fixture.Tools();

    [Fact]
    public void Dataset_is_deterministic() =>
        DataGenerator.Generate().Orders.Sum(o => o.Amount).Should().Be(Fixture.Data.Orders.Sum(o => o.Amount));

    [Fact]
    public void Outage_week_shows_south_as_the_biggest_revenue_drop()
    {
        var cmp = _tools.CompareRevenue("2026-02-09", "2026-03-08", "2026-03-09", "2026-03-20", "region");

        cmp[0].Key.Should().Be("South");
        cmp[0].DeltaPercent.Should().BeLessThan(-30);
    }

    [Fact]
    public void Outage_shows_up_as_payments_tickets_in_the_south()
    {
        var stats = _tools.GetTicketStats("2026-03-09", "2026-03-20", "category", "South");

        stats[0].Key.Should().Be("Payments");
        stats[0].TopSubject.Should().Contain("PIX");
    }

    [Fact]
    public void Document_search_finds_the_postmortem()
    {
        var hits = _tools.SearchDocuments("South PIX outage March");

        hits[0].Document.Should().StartWith("Postmortem");
    }

    [Fact]
    public void Invalid_arguments_fail_with_clear_messages()
    {
        var badDate = () => _tools.GetRevenue("03/2026", "2026-03-31");
        var badGroup = () => _tools.GetRevenue("2026-03-01", "2026-03-31", "country");

        badDate.Should().Throw<ArgumentException>().WithMessage("*yyyy-MM-dd*");
        badGroup.Should().Throw<ArgumentException>().WithMessage("*groupBy*");
    }
}
