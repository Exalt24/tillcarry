using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Tillcarry.Api.Auth;
using Tillcarry.Api.Data;

namespace Tillcarry.Api.Tests;

[Trait("Category", "Integration")]
public class AuthorizationTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Report = "/api/reports/daily-sales?from=2025-09-01&to=2025-09-30";

    [Fact]
    public async Task A_cashier_gets_403_on_the_report_and_a_manager_gets_200()
    {
        var cashier = await factory.ClientAsync(LabUsers.CashierEmail);
        var manager = await factory.ClientAsync(LabUsers.ManagerEmail);

        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.GetAsync(Report)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync(Report)).StatusCode);
    }

    [Fact]
    public async Task A_cashier_gets_403_on_the_export_and_a_manager_gets_202()
    {
        var cashier = await factory.ClientAsync(LabUsers.CashierEmail);
        var manager = await factory.ClientAsync(LabUsers.ManagerEmail);
        var body = new { from = "2025-09-01", to = "2025-09-30" };

        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.PostAsJsonAsync("/api/exports", body)).StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, (await manager.PostAsJsonAsync("/api/exports", body)).StatusCode);
    }

    [Fact]
    public async Task A_cashier_cannot_read_an_export_even_one_that_exists()
    {
        var manager = await factory.ClientAsync(LabUsers.ManagerEmail);
        var created = await Json.ReadAsync(await manager.PostAsJsonAsync("/api/exports", new { from = "2025-09-01", to = "2025-09-02" }));
        var cashier = await factory.ClientAsync(LabUsers.CashierEmail);

        var response = await cashier.GetAsync($"/api/exports/{created.GetProperty("id").GetInt64()}");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task A_cashier_never_sees_cost_price_and_a_manager_does()
    {
        var cashier = await factory.ClientAsync(LabUsers.CashierEmail);
        var manager = await factory.ClientAsync(LabUsers.ManagerEmail);

        var cashierItem = (await Json.ReadAsync(await cashier.GetAsync("/api/items?per_page=1"))).GetProperty("data")[0];
        var managerItem = (await Json.ReadAsync(await manager.GetAsync("/api/items?per_page=1"))).GetProperty("data")[0];

        Assert.False(cashierItem.TryGetProperty("cost_price", out _));
        Assert.True(managerItem.TryGetProperty("cost_price", out var cost));
        Assert.Matches(@"^\d+\.\d{2}$", cost.GetString());
    }

    [Fact]
    public async Task A_cashier_can_read_items_and_sales()
    {
        var cashier = await factory.ClientAsync(LabUsers.CashierEmail);

        Assert.Equal(HttpStatusCode.OK, (await cashier.GetAsync("/api/items")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await cashier.GetAsync("/api/sales")).StatusCode);
    }

    [Fact]
    public async Task One_manager_cannot_read_another_managers_export()
    {
        const string other = "second-manager@tillcarry.test";
        var hash = new PasswordService().Hash(LabUsers.Password);
        await Raw.ExecuteAsync(
            "INSERT INTO dotnet_api.users (name, email, password_hash, role) VALUES ('Second manager', $1, $2, 'manager') ON CONFLICT DO NOTHING",
            other, hash);
        try
        {
            var first = await factory.ClientAsync(LabUsers.ManagerEmail);
            var second = await factory.ClientAsync(other);
            var created = await Json.ReadAsync(await first.PostAsJsonAsync("/api/exports", new { from = "2025-09-01", to = "2025-09-02" }));
            var url = $"/api/exports/{created.GetProperty("id").GetInt64()}";

            Assert.Equal(HttpStatusCode.OK, (await first.GetAsync(url)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await second.GetAsync(url)).StatusCode);
        }
        finally
        {
            await Raw.ExecuteAsync("DELETE FROM dotnet_api.users WHERE email = $1", other);
        }
    }

    [Fact]
    public async Task A_missing_export_is_404_for_a_manager()
    {
        var manager = await factory.ClientAsync(LabUsers.ManagerEmail);

        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync("/api/exports/999999999")).StatusCode);
    }
}

[Trait("Category", "Integration")]
public class ReadOnlyTillDataTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Saving_a_change_to_the_till_data_is_refused()
    {
        factory.CreateClient();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TillDbContext>();
        // Inside a transaction that is always rolled back, so even a broken guard cannot change the till data.
        await using var tx = await db.Database.BeginTransactionAsync();
        try
        {
            var item = db.Items.First();
            item.Name = "changed";

            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        }
        finally
        {
            await tx.RollbackAsync();
        }
    }

    [Fact]
    public async Task The_api_tables_live_in_their_own_schema_and_the_till_schema_gains_none()
    {
        factory.CreateClient();

        Assert.Equal(3, await Raw.ScalarAsync(
            "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'dotnet_api' AND table_name IN ('users', 'api_tokens', 'exports')"));
        Assert.Equal(0, await Raw.ScalarAsync(
            "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'ospos' AND table_name IN ('users', 'api_tokens', 'exports')"));
    }
}
