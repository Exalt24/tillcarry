using System.Globalization;

namespace Tillcarry.Api.Domain;

/// <summary>
/// Money is a decimal from the database column to the JSON string, never a double. The till's own
/// rule is read from its schema and data: discount_type 0 is a percent off the line, 1 is a fixed
/// amount off the line, and a line total is rounded to the cent, half away from zero (what
/// PostgreSQL's ROUND does, which is not what Math.Round does by default).
/// </summary>
public static class Money
{
    public const short PercentDiscount = 0;
    public const short FixedDiscount = 1;

    public static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    public static decimal LineTotal(decimal quantity, decimal unitPrice, decimal discount, short discountType)
    {
        var gross = quantity * unitPrice * (discountType == PercentDiscount ? 1m - discount / 100m : 1m);
        return Round(gross - (discountType == FixedDiscount ? discount : 0m));
    }

    /// <summary>A decimal as the exact string the API sends, so no client ever parses a float.</summary>
    public static string Text(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    public static string Cents(decimal value) => value.ToString("F2", CultureInfo.InvariantCulture);
}
