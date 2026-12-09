using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Tillcarry.Api.Auth;
using Tillcarry.Api.Data;
using Tillcarry.Api.Domain;

namespace Tillcarry.Api.Controllers;

[ApiController]
[Route("api/tokens")]
public sealed class TokensController(TillDbContext db, PasswordService passwords, IOptions<AuthOptions> options) : ControllerBase
{
    public const string LoginLimiter = "login";
    private const string BadCredentials = "These credentials do not match.";

    /// <summary>Email and password for a token. Its abilities come from the role at this moment.</summary>
    [HttpPost]
    [EnableRateLimiting(LoginLimiter)]
    public async Task<IActionResult> Store([FromBody] LoginRequest request, CancellationToken ct)
    {
        var email = request.Email!.Trim().ToLowerInvariant();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Email.ToLower() == email, ct);

        // One answer for an unknown email and a wrong password.
        if (!passwords.Verify(user, request.Password!))
            return UnprocessableEntity(new { message = BadCredentials, errors = new { email = new[] { BadCredentials } } });

        var abilities = Abilities.For(user!.Role);
        var plain = TokenHasher.NewToken();
        var expires = DateTimeOffset.UtcNow.AddDays(options.Value.TokenDays);
        db.ApiTokens.Add(new ApiToken
        {
            UserId = user.Id,
            Name = request.Device!,
            TokenHash = TokenHasher.Hash(plain),
            Abilities = string.Join(',', abilities),
            ExpiresAt = expires,
        });
        await db.SaveChangesAsync(ct);

        return StatusCode(StatusCodes.Status201Created, new TokenDto(plain, abilities, expires));
    }

    /// <summary>Revokes the token in use.</summary>
    [HttpDelete]
    [Authorize]
    public async Task<IActionResult> Destroy(CancellationToken ct)
    {
        var id = long.Parse(User.FindFirstValue(TokenAuth.TokenIdClaim)!);
        await db.ApiTokens.Where(t => t.Id == id).ExecuteDeleteAsync(ct);
        return NoContent();
    }
}
