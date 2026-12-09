namespace Tillcarry.Api.Domain;

public static class Roles
{
    public const string Manager = "manager";
    public const string Cashier = "cashier";
}

public static class Abilities
{
    public const string ItemsRead = "items:read";
    public const string SalesRead = "sales:read";
    public const string ReportsRead = "reports:read";
    public const string ExportsCreate = "exports:create";

    public static readonly string[] All = [ItemsRead, SalesRead, ReportsRead, ExportsCreate];

    /// <summary>What a token may do is decided once, here, from the role at the moment it is issued.</summary>
    public static string[] For(string role) => role == Roles.Manager
        ? [ItemsRead, SalesRead, ReportsRead, ExportsCreate]
        : [ItemsRead, SalesRead];
}

public static class ExportAccess
{
    /// <summary>A manager sees only the exports they asked for, not another manager's.</summary>
    public static bool CanView(long userId, long exportOwnerId) => exportOwnerId == userId;
}
