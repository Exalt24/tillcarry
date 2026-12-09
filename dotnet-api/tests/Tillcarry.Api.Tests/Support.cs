using System.Data.Common;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Tillcarry.Api.Auth;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Tillcarry.Api.Tests;

/// <summary>Counts the commands EF sends, so a test can pin how many queries an endpoint costs.</summary>
public sealed class QueryCounter : DbCommandInterceptor
{
    private int _count;
    public int Count => _count;
    public void Reset() => Interlocked.Exchange(ref _count, 0);

    public override InterceptionResult<DbDataReader> ReaderExecuting(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Interlocked.Increment(ref _count);
        return result;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _count);
        return ValueTask.FromResult(result);
    }
}

/// <summary>The real application in memory, on the lab PostgreSQL the repository's compose file runs.</summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    public string ExportDirectory { get; init; } = Path.Combine(Path.GetTempPath(), "tillcarry-exports-" + Guid.NewGuid().ToString("N"));
    public int LoginLimit { get; init; } = 100000;
    public QueryCounter Queries { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("Lab:SeedUsers", "true");
        builder.UseSetting("Auth:LoginLimitPerMinute", LoginLimit.ToString());
        builder.UseSetting("Exports:Directory", ExportDirectory);
        builder.UseSetting("Exports:BackoffSeconds:0", "0");
        builder.UseSetting("Exports:BackoffSeconds:1", "0");
        builder.ConfigureServices(s => s.AddSingleton<IInterceptor>(Queries));
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing) return;
        if (Directory.Exists(ExportDirectory)) Directory.Delete(ExportDirectory, true);
        try
        {
            // Tokens and exports are throw-away test state; the till data is never written.
            Raw.ExecuteAsync("DELETE FROM dotnet_api.exports; DELETE FROM dotnet_api.api_tokens").GetAwaiter().GetResult();
        }
        catch (PostgresException)
        {
            // The host never started, so the schema was never created.
        }
    }

    public async Task<HttpClient> ClientAsync(string? email = null)
    {
        var client = CreateClient();
        if (email is not null)
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await TokenAsync(client, email));
        return client;
    }

    public static async Task<string> TokenAsync(HttpClient client, string email)
    {
        var response = await client.PostAsJsonAsync("/api/tokens", new { email, password = LabUsers.Password, device = "tests" });
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("token").GetString()!;
    }
}

/// <summary>Plain SQL straight to the database, so a test can recount without using the code under test.</summary>
public static class Raw
{
    public static string ConnectionString => new NpgsqlConnectionStringBuilder
    {
        Host = Environment.GetEnvironmentVariable("TILLCARRY_PG_HOST") ?? "127.0.0.1",
        Port = int.Parse(Environment.GetEnvironmentVariable("TILLCARRY_PG_PORT") ?? "15432"),
        Username = Environment.GetEnvironmentVariable("TILLCARRY_PG_USER") ?? "postgres",
        Password = Environment.GetEnvironmentVariable("TILLCARRY_PG_PASSWORD") ?? "lab-only",
        Database = Environment.GetEnvironmentVariable("TILLCARRY_PG_DATABASE") ?? "tillcarry",
    }.ConnectionString;

    public static async Task<List<T>> QueryAsync<T>(string sql, Func<NpgsqlDataReader, T> map, params object[] args)
    {
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        foreach (var a in args) cmd.Parameters.Add(new NpgsqlParameter { Value = a });
        await using var reader = await cmd.ExecuteReaderAsync();
        var rows = new List<T>();
        while (await reader.ReadAsync()) rows.Add(map(reader));
        return rows;
    }

    public static async Task<long> ScalarAsync(string sql, params object[] args)
    {
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        foreach (var a in args) cmd.Parameters.Add(new NpgsqlParameter { Value = a });
        return Convert.ToInt64(await cmd.ExecuteScalarAsync());
    }

    public static async Task ExecuteAsync(string sql, params object[] args)
    {
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        foreach (var a in args) cmd.Parameters.Add(new NpgsqlParameter { Value = a });
        await cmd.ExecuteNonQueryAsync();
    }
}

public static class Json
{
    public static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }
}
