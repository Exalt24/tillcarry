using System.Globalization;

namespace Tillcarry.Api.Domain;

/// <summary>
/// Money is a decimal from the database column to the JSON string, never a double. The line rule is
/// the till's own (OSPOS 3.3.9, Sale_lib::get_item_discount): discount_type 0 is a percent off the
/// line, 1 is a fixed amount off each unit, and the discount is rounded to the cent before it comes
/// off. Rounding is half away from zero (what PostgreSQL's ROUND does, which is not what Math.Round
/// does by default).
/// </summary>
public static class Money
{
    public const short PercentDiscount = 0;
    public const short FixedDiscount = 1;

    public static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    public static decimal LineTotal(decimal quantity, decimal unitPrice, decimal discount, short discountType)
    {
        var offPerUnit = discountType == PercentDiscount ? unitPrice * discount / 100m : discount;
        return Round(quantity * unitPrice - Round(quantity * offPerUnit));
    }

    /// <summary>A decimal as the exact string the API sends, so no client ever parses a float.</summary>
    public static string Text(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    public static string Cents(decimal value) => value.ToString("F2", CultureInfo.InvariantCulture);
}
