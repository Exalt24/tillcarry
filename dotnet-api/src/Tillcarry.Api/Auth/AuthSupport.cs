using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Tillcarry.Api.Data;
using Tillcarry.Api.Domain;

namespace Tillcarry.Api.Auth;

public sealed class AuthOptions
{
    /// <summary>Failed or successful, a client address gets this many sign-in tries a minute.</summary>
    public int LoginLimitPerMinute { get; set; } = 5;

    public int TokenDays { get; set; } = 7;
}

public sealed class LabOptions
{
    /// <summary>Creates the two lab accounts at start up. Off unless the lab stack asks for it.</summary>
    public bool SeedUsers { get; set; }
}

public static class TokenHasher
{
    /// <summary>Only the hash of a token is stored, so a copy of the table cannot sign anyone in.</summary>
    public static string Hash(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    public static string NewToken() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
        .Replace('+', '-').Replace('/', '_').TrimEnd('=');
}

public sealed class PasswordService
{
    private readonly PasswordHasher<AppUser> _hasher = new();
    private readonly AppUser _nobody = new();
    private readonly string _dummyHash;

    public PasswordService() => _dummyHash = _hasher.HashPassword(_nobody, "not-a-real-password");

    public string Hash(string password) => _hasher.HashPassword(new AppUser(), password);

    /// <summary>The same hashing work runs whether the email exists or not.</summary>
    public bool Verify(AppUser? user, string password)
    {
        var result = _hasher.VerifyHashedPassword(user ?? _nobody, user?.PasswordHash ?? _dummyHash, password);
        return user is not null && result != PasswordVerificationResult.Failed;
    }
}

public static class LabUsers
{
    public const string ManagerEmail = "manager@tillcarry.test";
    public const string CashierEmail = "cashier@tillcarry.test";
    public const string Password = "lab-only";

    public static async Task SeedAsync(TillDbContext db, PasswordService passwords, CancellationToken ct = default)
    {
        await Upsert(db, passwords, ManagerEmail, "Lab manager", Roles.Manager, ct);
        await Upsert(db, passwords, CashierEmail, "Lab cashier", Roles.Cashier, ct);
    }

    private static async Task Upsert(TillDbContext db, PasswordService passwords, string email, string name, string role, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Email == email, ct);
        if (user is null)
        {
            db.Users.Add(new AppUser { Name = name, Email = email, Role = role, PasswordHash = passwords.Hash(Password) });
        }
        else
        {
            user.Role = role;
        }

        await db.SaveChangesAsync(ct);
    }
}
