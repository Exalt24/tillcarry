using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Tillcarry.Api.Data;

namespace Tillcarry.Api.Auth;

public static class TokenAuth
{
    public const string Scheme = "Token";
    public const string AbilityClaim = "ability";
    public const string TokenIdClaim = "token_id";
}

/// <summary>Reads "Authorization: Bearer ..." and finds the unexpired token row by its hash.</summary>
public sealed class TokenAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return AuthenticateResult.NoResult();

        var hash = TokenHasher.Hash(header["Bearer ".Length..].Trim());
        var db = Context.RequestServices.GetRequiredService<TillDbContext>();
        var now = DateTimeOffset.UtcNow;
        var token = await db.ApiTokens.AsNoTracking().Include(t => t.User)
            .FirstOrDefaultAsync(t => t.TokenHash == hash && t.ExpiresAt > now, Context.RequestAborted);
        if (token?.User is null)
            return AuthenticateResult.Fail("The token is unknown, revoked or expired.");

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, token.UserId.ToString()),
            new(ClaimTypes.Role, token.User.Role),
            new(TokenAuth.TokenIdClaim, token.Id.ToString()),
        };
        claims.AddRange(token.Abilities.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(a => new Claim(TokenAuth.AbilityClaim, a)));

        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, TokenAuth.Scheme));
        return AuthenticateResult.Success(new AuthenticationTicket(principal, TokenAuth.Scheme));
    }

    protected override async Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        await Response.WriteAsJsonAsync(new { message = "Unauthenticated." });
    }

    protected override async Task HandleForbiddenAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        await Response.WriteAsJsonAsync(new { message = "Invalid ability provided." });
    }
}
