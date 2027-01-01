using System.Net;
using System.Text.Json;
using Tillcarry.Api.Auth;

namespace Tillcarry.Api.Tests;

/// <summary>A second way to total a sale: raw rows and plain decimal arithmetic, none of the API's own code.</summary>
public static class Recount
{
    public sealed record SaleTotals(decimal Total, decimal Paid);

    public static decimal Line(decimal quantity, decimal price, decimal discount, short type)
    {
        // The till's rule: a percent of the line, or a fixed amount for each unit, rounded to the cent before it comes off.
        var off = type == 0 ? quantity * price * discount / 100m : quantity * discount;
        return Cent(quantity * price - Cent(off));
    }

    private static decimal Cent(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    public static async Task<Dictionary<int, SaleTotals>> SalesAsync(int[] saleIds)
    {
        var total = saleIds.ToDictionary(id => id, _ => 0m);
        var paid = saleIds.ToDictionary(id => id, _ => 0m);

        var lines = await Raw.QueryAsync(
            "SELECT sale_id, quantity_purchased, item_unit_price, discount, discount_type FROM ospos.ospos_sales_items WHERE sale_id = ANY($1)",
            r => (Sale: r.GetInt32(0), Line: Line(r.GetDecimal(1), r.GetDecimal(2), r.GetDecimal(3), r.GetInt16(4))), saleIds);
        foreach (var l in lines) total[l.Sale] += l.Line;

        var payments = await Raw.QueryAsync(
            "SELECT sale_id, payment_amount, cash_refund FROM ospos.ospos_sales_payments WHERE sale_id = ANY($1)",
            r => (Sale: r.GetInt32(0), Net: r.GetDecimal(1) - r.GetDecimal(2)), saleIds);
        foreach (var p in payments) paid[p.Sale] += p.Net;

        return saleIds.ToDictionary(id => id, id => new SaleTotals(total[id], paid[id]));
    }
}

[Trait("Category", "Integration")]
public class CatalogTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private async Task<JsonElement> GetAsync(string url, string email = LabUsers.CashierEmail) =>
        await Json.ReadAsync(await (await factory.ClientAsync(email)).GetAsync(url));

    [Fact]
    public async Task The_catalogue_is_paged_25_to_a_page_by_default()
    {
        var json = await GetAsync("/api/items");

        Assert.Equal(25, json.GetProperty("data").GetArrayLength());
        Assert.Equal(25, json.GetProperty("meta").GetProperty("per_page").GetInt32());
        Assert.Equal(1, json.GetProperty("meta").GetProperty("current_page").GetInt32());
    }

    [Fact]
    public async Task Deleted_items_are_never_listed()
    {
        var live = await Raw.ScalarAsync("SELECT count(*) FROM ospos.ospos_items WHERE NOT deleted");
        var all = await Raw.ScalarAsync("SELECT count(*) FROM ospos.ospos_items");
        var json = await GetAsync("/api/items?per_page=1");

        Assert.True(all > live, "the seed should hold deleted items for this test to mean something");
        Assert.Equal(live, json.GetProperty("meta").GetProperty("total").GetInt64());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public async Task A_page_size_outside_1_to_100_is_422(int perPage)
    {
        var response = await (await factory.ClientAsync(LabUsers.CashierEmail)).GetAsync($"/api/items?per_page={perPage}");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.True((await Json.ReadAsync(response)).GetProperty("errors").TryGetProperty("per_page", out _));
    }

    [Fact]
    public async Task The_category_filter_matches_the_database()
    {
        var expected = await Raw.ScalarAsync("SELECT count(*) FROM ospos.ospos_items WHERE NOT deleted AND category = 'Hardware'");
        var json = await GetAsync("/api/items?category=Hardware&per_page=100");

        Assert.Equal(expected, json.GetProperty("meta").GetProperty("total").GetInt64());
        Assert.All(json.GetProperty("data").EnumerateArray(), i => Assert.Equal("Hardware", i.GetProperty("category").GetString()));
    }

    [Fact]
    public async Task The_name_search_ignores_case_and_matches_the_database()
    {
        var word = (await Raw.QueryAsync("SELECT name FROM ospos.ospos_items WHERE NOT deleted ORDER BY item_id LIMIT 1", r => r.GetString(0)))[0][..5];
        var expected = await Raw.ScalarAsync(
            "SELECT count(*) FROM ospos.ospos_items WHERE NOT deleted AND lower(name) LIKE '%' || lower($1) || '%'", word);

        var json = await GetAsync($"/api/items?q={Uri.EscapeDataString(word.ToUpperInvariant())}&per_page=100");

        Assert.True(expected >= 1);
        Assert.Equal(expected, json.GetProperty("meta").GetProperty("total").GetInt64());
    }

    [Theory]
    [InlineData("%")]
    [InlineData("_")]
    public async Task A_typed_wildcard_matches_literally_so_it_finds_nothing(string term)
    {
        Assert.Equal(0, await Raw.ScalarAsync("SELECT count(*) FROM ospos.ospos_items WHERE name LIKE '%\\%%' OR name LIKE '%\\_%'"));

        var json = await GetAsync($"/api/items?q={Uri.EscapeDataString(term)}");

        Assert.Equal(0, json.GetProperty("meta").GetProperty("total").GetInt64());
    }

    [Fact]
    public async Task Unit_prices_are_exact_decimal_strings()
    {
        var json = await GetAsync("/api/items?per_page=100");

        Assert.All(json.GetProperty("data").EnumerateArray(), i =>
        {
            Assert.Equal(JsonValueKind.String, i.GetProperty("unit_price").ValueKind);
            Assert.Matches(@"^\d+\.\d{2}$", i.GetProperty("unit_price").GetString());
        });
    }
}

[Trait("Category", "Integration")]
public class SalesTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private async Task<JsonElement> GetAsync(string url) =>
        await Json.ReadAsync(await (await factory.ClientAsync(LabUsers.CashierEmail)).GetAsync(url));

    [Fact]
    public async Task Only_completed_sales_are_listed_newest_first()
    {
        var completed = await Raw.ScalarAsync("SELECT count(*) FROM ospos.ospos_sales WHERE sale_status = 0");
        var everything = await Raw.ScalarAsync("SELECT count(*) FROM ospos.ospos_sales");
        var json = await GetAsync("/api/sales?per_page=100");

        Assert.True(everything > completed);
        Assert.Equal(completed, json.GetProperty("meta").GetProperty("total").GetInt64());
        var times = json.GetProperty("data").EnumerateArray().Select(s => s.GetProperty("sale_time").GetDateTimeOffset()).ToList();
        Assert.Equal(times.OrderByDescending(t => t), times);
    }

    [Fact]
    public async Task Sale_totals_equal_an_independent_recount_to_the_cent()
    {
        var json = await GetAsync("/api/sales?per_page=100");
        var sales = json.GetProperty("data").EnumerateArray().ToList();
        var recount = await Recount.SalesAsync(sales.Select(s => s.GetProperty("sale_id").GetInt32()).ToArray());

        Assert.Equal(100, sales.Count);
        foreach (var s in sales)
        {
            var id = s.GetProperty("sale_id").GetInt32();
            Assert.Equal(recount[id].Total, decimal.Parse(s.GetProperty("total").GetString()!));
            Assert.Equal(recount[id].Paid, decimal.Parse(s.GetProperty("paid").GetString()!));
        }
    }

    [Fact]
    public async Task The_list_and_the_detail_agree_on_every_sale_of_the_first_pages()
    {
        var list = new List<JsonElement>();
        foreach (var page in new[] { 1, 2, 3 })
            list.AddRange((await GetAsync($"/api/sales?per_page=50&page={page}")).GetProperty("data").EnumerateArray());

        foreach (var s in list)
        {
            var detail = await GetAsync($"/api/sales/{s.GetProperty("sale_id").GetInt32()}");
            Assert.Equal(decimal.Parse(s.GetProperty("total").GetString()!), decimal.Parse(detail.GetProperty("total").GetString()!));
            Assert.Equal(decimal.Parse(s.GetProperty("paid").GetString()!), decimal.Parse(detail.GetProperty("paid").GetString()!));
        }
    }

    [Fact]
    public async Task A_sale_detail_carries_item_names_ordered_lines_and_exact_line_totals()
    {
        var id = await Raw.ScalarAsync(
            "SELECT s.sale_id FROM ospos.ospos_sales s JOIN ospos.ospos_sales_items l ON l.sale_id = s.sale_id"
            + " WHERE s.sale_status = 0 AND l.discount_type = 0 AND l.discount > 0 GROUP BY s.sale_id HAVING count(*) >= 3 ORDER BY s.sale_id LIMIT 1");

        var detail = await GetAsync($"/api/sales/{id}");

        var lines = detail.GetProperty("lines").EnumerateArray().ToList();
        Assert.True(lines.Count >= 3);
        Assert.All(lines, l => Assert.False(string.IsNullOrEmpty(l.GetProperty("name").GetString())));
        Assert.Equal(lines.Select(l => l.GetProperty("line").GetInt32()).OrderBy(x => x), lines.Select(l => l.GetProperty("line").GetInt32()));
        Assert.Contains(lines, l => l.GetProperty("discount_type").GetString() == "percent");
        var recounted = lines.Sum(l => Recount.Line(
            decimal.Parse(l.GetProperty("quantity").GetString()!), decimal.Parse(l.GetProperty("unit_price").GetString()!),
            decimal.Parse(l.GetProperty("discount").GetString()!), 0));
        Assert.Equal(recounted, decimal.Parse(detail.GetProperty("total").GetString()!));
        Assert.True(detail.GetProperty("payments").GetArrayLength() >= 1);
    }

    [Fact]
    public async Task An_unknown_sale_is_404()
    {
        var client = await factory.ClientAsync(LabUsers.CashierEmail);

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/sales/999999999")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/sales/abc")).StatusCode);
    }

    [Fact]
    public async Task The_sale_list_costs_the_same_number_of_queries_for_5_rows_or_100()
    {
        var client = await factory.ClientAsync(LabUsers.CashierEmail);

        factory.Queries.Reset();
        await client.GetAsync("/api/sales?per_page=5");
        var small = factory.Queries.Count;

        factory.Queries.Reset();
        await client.GetAsync("/api/sales?per_page=100");
        var large = factory.Queries.Count;

        Assert.Equal(small, large);
    }

    [Fact]
    public async Task One_sale_with_many_lines_costs_the_same_queries_as_one_with_a_single_line_and_item_names_still_load()
    {
        var one = await Raw.ScalarAsync("SELECT sale_id FROM ospos.ospos_sales_items GROUP BY sale_id HAVING count(*) = 1 ORDER BY sale_id LIMIT 1");
        var many = await Raw.ScalarAsync("SELECT sale_id FROM ospos.ospos_sales_items GROUP BY sale_id HAVING count(*) = 5 ORDER BY sale_id LIMIT 1");
        var client = await factory.ClientAsync(LabUsers.CashierEmail);

        factory.Queries.Reset();
        await client.GetAsync($"/api/sales/{one}");
        var single = factory.Queries.Count;

        factory.Queries.Reset();
        var response = await client.GetAsync($"/api/sales/{many}");
        var multiple = factory.Queries.Count;

        Assert.Equal(single, multiple);
        Assert.All((await Json.ReadAsync(response)).GetProperty("lines").EnumerateArray(),
            l => Assert.False(string.IsNullOrEmpty(l.GetProperty("name").GetString())));
    }
}
