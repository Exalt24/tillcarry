using System;
using System.Collections.Generic;
using System.Linq;
using Tillcarry.Legacy.Data;

namespace Tillcarry.Legacy
{
    public static class Money
    {
        // A line total: percent or fixed discount off quantity times price, rounded to the cent.
        public static decimal LineTotal(SaleItem i)
        {
            var gross = i.Quantity * i.UnitPrice;
            var net = i.DiscountType == 0 ? gross * (1m - i.Discount / 100m) : gross - i.Discount;
            return Math.Round(net, 2);
        }

        // Payments minus refunds.
        public static decimal Paid(IEnumerable<Payment> payments)
        {
            return payments.Sum(p => p.Kind == 1 ? -p.Amount : p.Amount);
        }
    }
}
