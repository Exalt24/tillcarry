using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Tillcarry.Api.Auth;
using Tillcarry.Api.Exports;

namespace Tillcarry.Api.Tests;

[Trait("Category", "Integration")]
public class ReportTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private async Task<HttpResponseMessage> GetAsync(string url) =>
        await (await factory.ClientAsync(LabUsers.ManagerEmail)).GetAsync(url);

    [Fact]
    public async Task The_daily_report_equals_an_independent_recount_day_by_day_to_the_cent()
    {
        var json = await Json.ReadAsync(await GetAsync("/api/reports/daily-sales?from=2025-09-01&to=2025-09-30"));
        var days = json.GetProperty("days").EnumerateArray().ToList();

        var sales = await Raw.QueryAsync(
            "SELECT sale_id, CAST(sale_time AS date) FROM ospos.ospos_sales"
            + " WHERE sale_status = 0 AND sale_time >= '2025-09-01' AND sale_time < '2025-10-01'",
            r => (Id: r.GetInt32(0), Day: DateOnly.FromDateTime(r.GetDateTime(1))));
        var totals = await Recount.SalesAsync(sales.Select(s => s.Id).ToArray());
        var expected = sales.GroupBy(s => s.Day).OrderBy(g => g.Key).ToList();

        Assert.NotEmpty(expected);
        Assert.Equal(expected.Count, days.Count);
        for (var i = 0; i < expected.Count; i++)
        {
            Assert.Equal(expected[i].Key.ToString("yyyy-MM-dd"), days[i].GetProperty("day").GetString());
            Assert.Equal(expected[i].Count(), days[i].GetProperty("sales").GetInt32());
            Assert.Equal(expected[i].Sum(s => totals[s.Id].Total).ToString("F2"), days[i].GetProperty("revenue").GetString());
            Assert.Equal(expected[i].Sum(s => totals[s.Id].Paid).ToString("F2"), days[i].GetProperty("paid").GetString());
        }
    }

    [Fact]
    public async Task The_report_never_counts_suspended_or_cancelled_sales()
    {
        var json = await Json.ReadAsync(await GetAsync("/api/reports/daily-sales?from=1970-01-01&to=2026-12-31"));
        var counted = json.GetProperty("days").EnumerateArray().Sum(d => d.GetProperty("sales").GetInt64());

        var completed = await Raw.ScalarAsync("SELECT count(*) FROM ospos.ospos_sales WHERE sale_status = 0");
        var everything = await Raw.ScalarAsync("SELECT count(*) FROM ospos.ospos_sales");

        Assert.True(everything > completed);
        Assert.Equal(completed, counted);
    }

    [Theory]
    [InlineData("/api/reports/daily-sales")]
    [InlineData("/api/reports/daily-sales?from=2025-09-01")]
    [InlineData("/api/reports/daily-sales?from=09/01/2025&to=2025-09-30")]
    [InlineData("/api/reports/daily-sales?from=2025-09-30&to=2025-09-01")]
    public async Task A_bad_date_range_is_422(string url) =>
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await GetAsync(url)).StatusCode);
}

[Trait("Category", "Integration")]
public class ExportTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static async Task<JsonElement> WaitForAsync(Func<Task<JsonElement>> read, string wanted)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < deadline)
        {
            var json = await read();
            if (json.GetProperty("status").GetString() == wanted) return json;
            await Task.Delay(100);
        }

        throw new TimeoutException($"The export never reached {wanted}.");
    }

    [Fact]
    public async Task An_export_is_queued_with_202_then_built_by_the_worker_and_matches_the_report()
    {
        var manager = await factory.ClientAsync(LabUsers.ManagerEmail);
        var queued = await manager.PostAsJsonAsync("/api/exports", new { from = "2025-09-01", to = "2025-09-30" });

        Assert.Equal(HttpStatusCode.Accepted, queued.StatusCode);
        var created = await Json.ReadAsync(queued);
        Assert.Equal("queued", created.GetProperty("status").GetString());
        var id = created.GetProperty("id").GetInt64();

        var done = await WaitForAsync(async () => await Json.ReadAsync(await manager.GetAsync($"/api/exports/{id}")), "done");

        var report = await Json.ReadAsync(await manager.GetAsync("/api/reports/daily-sales?from=2025-09-01&to=2025-09-30"));
        var days = report.GetProperty("days").EnumerateArray().ToList();
        Assert.Equal(days.Count, done.GetProperty("rows").GetInt32());

        var lines = await File.ReadAllLinesAsync(Path.Combine(factory.ExportDirectory, $"daily-sales-{id}.csv"));
        Assert.Equal("day,sales,revenue,paid", lines[0]);
        Assert.Equal(days.Select(d => $"{d.GetProperty("day").GetString()},{d.GetProperty("sales").GetInt64()},{d.GetProperty("revenue").GetString()},{d.GetProperty("paid").GetString()}"),
            lines.Skip(1));
    }

    [Fact]
    public async Task A_range_over_one_year_is_422()
    {
        var manager = await factory.ClientAsync(LabUsers.ManagerEmail);

        var response = await manager.PostAsJsonAsync("/api/exports", new { from = "2024-01-01", to = "2025-06-01" });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
    }

    [Fact]
    public async Task A_redelivered_job_leaves_the_finished_file_alone()
    {
        var manager = await factory.ClientAsync(LabUsers.ManagerEmail);
        var id = (await Json.ReadAsync(await manager.PostAsJsonAsync("/api/exports", new { from = "2025-09-01", to = "2025-09-05" }))).GetProperty("id").GetInt64();
        await WaitForAsync(async () => await Json.ReadAsync(await manager.GetAsync($"/api/exports/{id}")), "done");
        var path = Path.Combine(factory.ExportDirectory, $"daily-sales-{id}.csv");
        await File.WriteAllTextAsync(path, "marker");

        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ExportProcessor>().RunAsync(id);

        Assert.Equal("marker", await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task A_job_that_gives_up_marks_the_export_failed_with_the_reason()
    {
        var blocker = Path.GetTempFileName();
        try
        {
            using var broken = new ApiFactory { ExportDirectory = Path.Combine(blocker, "cannot-exist-under-a-file") };
            var manager = await broken.ClientAsync(LabUsers.ManagerEmail);
            var id = (await Json.ReadAsync(await manager.PostAsJsonAsync("/api/exports", new { from = "2025-09-01", to = "2025-09-05" }))).GetProperty("id").GetInt64();

            var failed = await WaitForAsync(async () => await Json.ReadAsync(await manager.GetAsync($"/api/exports/{id}")), "failed");

            Assert.False(string.IsNullOrWhiteSpace(failed.GetProperty("error").GetString()));
        }
        finally
        {
            File.Delete(blocker);
        }
    }

    [Fact]
    public async Task A_restart_finishes_an_export_the_stopped_process_left_queued()
    {
        factory.CreateClient();
        var id = await Raw.ScalarAsync(
            "INSERT INTO dotnet_api.exports (user_id, from_date, to_date, status)"
            + " SELECT id, '2025-09-01', '2025-09-05', 'queued' FROM dotnet_api.users WHERE email = $1 RETURNING id",
            LabUsers.ManagerEmail);

        using var restarted = new ApiFactory();
        restarted.CreateClient();

        var deadline = DateTime.UtcNow.AddSeconds(30);
        string status = "queued";
        while (DateTime.UtcNow < deadline && status != "done")
        {
            await Task.Delay(100);
            status = (await Raw.QueryAsync("SELECT status FROM dotnet_api.exports WHERE id = $1", r => r.GetString(0), id))[0];
        }

        Assert.Equal("done", status);
    }
}
