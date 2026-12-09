namespace Tillcarry.Api.Domain;

public static class LikeEscape
{
    public const string EscapeChar = "\\";

    /// <summary>The caller's own %, _ and backslash match literally instead of acting as wildcards.</summary>
    public static string Escape(string input) =>
        input.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    public static string Contains(string input) => "%" + Escape(input.ToLowerInvariant()) + "%";
}
