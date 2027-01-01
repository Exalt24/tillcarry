using System;
using System.Collections.Generic;
using System.Linq;
using Tillcarry.Legacy.Data;

namespace Tillcarry.Legacy
{
    public static class Money
    {
        // A line total, by the till's rule (OSPOS 3.3.9, Sale_lib::get_item_discount): a percent comes off the line, a fixed
        // amount comes off each unit, and the discount is rounded to the cent before it is taken off.
        public static decimal LineTotal(SaleItem i)
        {
            var offPerUnit = i.DiscountType == 0 ? i.UnitPrice * i.Discount / 100m : i.Discount;
            return Cents(i.Quantity * i.UnitPrice - Cents(i.Quantity * offPerUnit));
        }

        // Halfway goes away from zero because that is what the till and its reports have always shown; Math.Round alone goes to the even neighbour.
        static decimal Cents(decimal value)
        {
            return Math.Round(value, 2, MidpointRounding.AwayFromZero);
        }

        // Payments minus refunds.
        public static decimal Paid(IEnumerable<Payment> payments)
        {
            return payments.Sum(p => p.Kind == 1 ? -p.Amount : p.Amount);
        }
    }
}

