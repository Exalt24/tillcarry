using System.Text.Json;
using Tillcarry.Api.Auth;

namespace Tillcarry.Api.Tests;

/// <summary>
/// The seeded till data holds no fixed discounts, so these tests add one sale that does and remove it
/// again. The expected figures are the till's own, worked by hand from OSPOS 3.3.9's
/// Sale_lib::get_item_discount: a fixed discount comes off each unit, and the discount is rounded to
/// the cent before it comes off.
/// </summary>
[Trait("Category", "Integration")]
public class DiscountRuleTests(ApiFactory factory) : IClassFixture<ApiFactory>, IAsyncLifetime
{
    private const int SaleId = 900000001;

    /// <summary>Later than any seeded sale, so it is first in the list and alone on its day.</summary>
    private const string Day = "2099-01-01";

    private const string Total = "291.25";

    private static readonly string[] LineTotals = ["219.54", "4.88", "74.83", "-8.00"];

    public async Task InitializeAsync()
    {
        await DisposeAsync();
        await Raw.ExecuteAsync(
            "INSERT INTO ospos.ospos_sales (sale_id, sale_time, employee_id, sale_status)"
            + $" SELECT {SaleId}, '{Day} 12:00:00', min(person_id), 0 FROM ospos.ospos_employees");

        // quantity, unit price, discount, discount type (0 percent, 1 fixed)
        string[] lines =
        [
            "3.000, 1.00, 83.18, 10.00, 1",  // 10.00 off each of three
            "0.500, 1.00, 10.01, 0.25, 1",   // 0.125 off, taken as 0.13
            "1.000, 1.00, 83.15, 10.00, 0",  // 8.315 off, taken as 8.32
            "-2.000, 1.00, 5.00, 1.00, 1",   // a return gives back 4.00 a unit, what was paid
        ];
        for (var i = 0; i < lines.Length; i++)
            await Raw.ExecuteAsync(
                "INSERT INTO ospos.ospos_sales_items (sale_id, item_id, line, quantity_purchased, item_cost_price,"
                + " item_unit_price, discount, discount_type, item_location)"
                + $" SELECT {SaleId}, (SELECT min(item_id) FROM ospos.ospos_items), {i + 1}, {lines[i]},"
                + " (SELECT min(location_id) FROM ospos.ospos_stock_locations)");
    }

    public async Task DisposeAsync()
    {
        await Raw.ExecuteAsync($"DELETE FROM ospos.ospos_sales_items WHERE sale_id = {SaleId}");
        await Raw.ExecuteAsync($"DELETE FROM ospos.ospos_sales WHERE sale_id = {SaleId}");
    }

    private async Task<JsonElement> GetAsync(string url, string email = LabUsers.CashierEmail) =>
        await Json.ReadAsync(await (await factory.ClientAsync(email)).GetAsync(url));

    [Fact]
    public async Task The_sale_detail_takes_a_fixed_discount_off_each_unit()
    {
        var detail = await GetAsync($"/api/sales/{SaleId}");

        Assert.Equal(LineTotals, detail.GetProperty("lines").EnumerateArray().Select(l => l.GetProperty("line_total").GetString()));
        Assert.Equal(Total, detail.GetProperty("total").GetString());
    }

    [Fact]
    public async Task The_sale_list_takes_a_fixed_discount_off_each_unit()
    {
        var newest = (await GetAsync("/api/sales?per_page=1")).GetProperty("data")[0];

        Assert.Equal(SaleId, newest.GetProperty("sale_id").GetInt32());
        Assert.Equal(Total, newest.GetProperty("total").GetString());
    }

    [Fact]
    public async Task The_daily_report_takes_a_fixed_discount_off_each_unit()
    {
        var report = await GetAsync($"/api/reports/daily-sales?from={Day}&to={Day}", LabUsers.ManagerEmail);

        var day = Assert.Single(report.GetProperty("days").EnumerateArray().ToList());
        Assert.Equal(Total, day.GetProperty("revenue").GetString());
    }

    [Fact]
    public async Task The_independent_recount_agrees_with_the_till()
    {
        var recount = await Recount.SalesAsync([SaleId]);

        Assert.Equal(decimal.Parse(Total), recount[SaleId].Total);
    }
}
