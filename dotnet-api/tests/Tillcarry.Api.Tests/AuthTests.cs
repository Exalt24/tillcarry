using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Tillcarry.Api.Auth;

namespace Tillcarry.Api.Tests;

[Trait("Category", "Integration")]
public class AuthTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task A_manager_gets_a_token_with_four_abilities()
    {
        var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/tokens", new { email = LabUsers.ManagerEmail, password = LabUsers.Password, device = "tests" });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await Json.ReadAsync(response);
        Assert.False(string.IsNullOrEmpty(json.GetProperty("token").GetString()));
        Assert.Equal(["items:read", "sales:read", "reports:read", "exports:create"],
            json.GetProperty("abilities").EnumerateArray().Select(a => a.GetString()!).ToArray());
    }

    [Fact]
    public async Task A_cashier_gets_a_token_with_two_abilities()
    {
        var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/tokens", new { email = LabUsers.CashierEmail, password = LabUsers.Password, device = "tests" });

        var json = await Json.ReadAsync(response);
        Assert.Equal(["items:read", "sales:read"], json.GetProperty("abilities").EnumerateArray().Select(a => a.GetString()!).ToArray());
    }

    [Fact]
    public async Task A_token_expires_in_seven_days()
    {
        var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/tokens", new { email = LabUsers.ManagerEmail, password = LabUsers.Password, device = "tests" });

        var expires = (await Json.ReadAsync(response)).GetProperty("expires_at").GetDateTimeOffset();
        Assert.InRange((expires - DateTimeOffset.UtcNow).TotalDays, 6.99, 7.01);
    }

    [Fact]
    public async Task A_wrong_password_and_an_unknown_email_get_the_same_answer()
    {
        var client = factory.CreateClient();
        var wrong = await client.PostAsJsonAsync("/api/tokens", new { email = LabUsers.ManagerEmail, password = "nope", device = "tests" });
        var unknown = await client.PostAsJsonAsync("/api/tokens", new { email = "nobody@tillcarry.test", password = "nope", device = "tests" });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, unknown.StatusCode);
        Assert.Equal(await wrong.Content.ReadAsStringAsync(), await unknown.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_sign_in_with_missing_fields_names_them()
    {
        var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/tokens", new { email = "not-an-email" });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var errors = (await Json.ReadAsync(response)).GetProperty("errors");
        Assert.True(errors.TryGetProperty("email", out _));
        Assert.True(errors.TryGetProperty("password", out _));
        Assert.True(errors.TryGetProperty("device", out _));
    }

    [Fact]
    public async Task A_request_without_a_token_is_refused_with_401()
    {
        var response = await factory.CreateClient().GetAsync("/api/items");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task A_made_up_token_is_refused_with_401()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "made-up");

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/items")).StatusCode);
    }

    [Fact]
    public async Task A_revoked_token_stops_working()
    {
        var client = await factory.ClientAsync(LabUsers.CashierEmail);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/items")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync("/api/tokens")).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/items")).StatusCode);
    }

    [Fact]
    public async Task An_expired_token_stops_working()
    {
        var token = TokenHasher.NewToken();
        await Raw.ExecuteAsync(
            "INSERT INTO dotnet_api.api_tokens (user_id, name, token_hash, abilities, expires_at)"
            + " SELECT id, 'old', $1, 'items:read', now() - interval '1 minute' FROM dotnet_api.users WHERE email = $2",
            TokenHasher.Hash(token), LabUsers.CashierEmail);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/items")).StatusCode);
    }

    [Fact]
    public async Task Only_the_hash_of_a_token_is_stored()
    {
        var token = await ApiFactory.TokenAsync(factory.CreateClient(), LabUsers.CashierEmail);

        Assert.Equal(0, await Raw.ScalarAsync("SELECT count(*) FROM dotnet_api.api_tokens WHERE token_hash = $1", token));
        Assert.Equal(1, await Raw.ScalarAsync("SELECT count(*) FROM dotnet_api.api_tokens WHERE token_hash = $1", TokenHasher.Hash(token)));
    }
}

[Trait("Category", "Integration")]
public class RateLimitTests
{
    [Fact]
    public async Task The_sign_in_route_answers_429_after_five_tries()
    {
        using var factory = new ApiFactory { LoginLimit = 5 };
        var client = factory.CreateClient();
        var codes = new List<HttpStatusCode>();

        for (var i = 0; i < 6; i++)
        {
            var response = await client.PostAsJsonAsync("/api/tokens", new { email = LabUsers.ManagerEmail, password = "wrong", device = "tests" });
            codes.Add(response.StatusCode);
        }

        Assert.All(codes.Take(5), c => Assert.Equal(HttpStatusCode.UnprocessableEntity, c));
        Assert.Equal(HttpStatusCode.TooManyRequests, codes[5]);
    }
}
