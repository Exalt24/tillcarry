using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Options;
using Npgsql;
using Tillcarry.Api.Auth;
using Tillcarry.Api.Controllers;
using Tillcarry.Api.Data;
using Tillcarry.Api.Domain;
using Tillcarry.Api.Exports;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

builder.Services.Configure<AuthOptions>(config.GetSection("Auth"));
builder.Services.Configure<LabOptions>(config.GetSection("Lab"));
builder.Services.Configure<ExportOptions>(config.GetSection("Exports"));

builder.Services.AddDbContext<TillDbContext>((sp, o) => o
    .UseNpgsql(ConnectionString(config))
    .AddInterceptors(sp.GetServices<IInterceptor>().ToArray()));

builder.Services.AddSingleton<PasswordService>();
builder.Services.AddSingleton<ExportQueue>();
builder.Services.AddScoped<ExportProcessor>();
builder.Services.AddHostedService<ExportWorker>();

builder.Services.AddAuthentication(TokenAuth.Scheme).AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, TokenAuthenticationHandler>(TokenAuth.Scheme, null);
builder.Services.AddAuthorization(o =>
{
    foreach (var ability in Abilities.All)
        o.AddPolicy(ability, p => p.RequireAuthenticatedUser().RequireClaim(TokenAuth.AbilityClaim, ability));
});

// Five sign-in tries a minute per client address: enough for a person, too slow to guess passwords.
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy(TokensController.LoginLimiter, http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "local",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = http.RequestServices.GetRequiredService<IOptions<AuthOptions>>().Value.LoginLimitPerMinute,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
        }));
});

builder.Services.AddControllers()
    .AddJsonOptions(o => o.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower)
    .ConfigureApiBehaviorOptions(o => o.InvalidModelStateResponseFactory = ctx =>
    {
        var errors = ctx.ModelState.Where(kv => kv.Value?.Errors.Count > 0).ToDictionary(
            kv => JsonNamingPolicy.SnakeCaseLower.ConvertName(kv.Key.Split('.').Last()),
            kv => kv.Value!.Errors.Select(e => string.IsNullOrEmpty(e.ErrorMessage) ? "The value is not valid." : e.ErrorMessage).ToArray());
        return new UnprocessableEntityObjectResult(new { message = errors.Values.First()[0], errors });
    });

var app = builder.Build();

// The API's own tables are created next to the till data, never inside it. The lab accounts only on request.
await using (var scope = app.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<TillDbContext>();
    await AppSchema.EnsureAsync(db);
    if (app.Configuration.GetSection("Lab").Get<LabOptions>()?.SeedUsers == true)
        await LabUsers.SeedAsync(db, scope.ServiceProvider.GetRequiredService<PasswordService>());
}

app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapGet("/up", () => Results.Ok(new { status = "ok" }));
app.MapControllers();

app.Run();

// The lab database from the repository's docker-compose.yml unless the environment says otherwise.
static string ConnectionString(IConfiguration c)
{
    var explicitString = c.GetConnectionString("Postgres");
    if (!string.IsNullOrEmpty(explicitString)) return explicitString;

    return new NpgsqlConnectionStringBuilder
    {
        Host = c["TILLCARRY_PG_HOST"] ?? "127.0.0.1",
        Port = int.Parse(c["TILLCARRY_PG_PORT"] ?? "15432"),
        Username = c["TILLCARRY_PG_USER"] ?? "postgres",
        Password = c["TILLCARRY_PG_PASSWORD"] ?? "lab-only",
        Database = c["TILLCARRY_PG_DATABASE"] ?? "tillcarry",
    }.ConnectionString;
}

public partial class Program;
