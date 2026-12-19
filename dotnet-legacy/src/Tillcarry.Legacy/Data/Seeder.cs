using System;
using System.Linq;

namespace Tillcarry.Legacy.Data
{
    // Deterministic sample data: the same rows every run, so a test can recount them independently.
    public static class Seeder
    {
        public static readonly DateTime Start = new DateTime(2026, 9, 1, 9, 0, 0, DateTimeKind.Unspecified);

        public static void Seed(LegacyDbContext db, int sales = 30)
        {
            if (db.Sales.Any()) return;
            var names = new[] { "Notebook", "Pen", "Tape", "Stapler", "Folder", "Marker" };
            for (var i = 0; i < names.Length; i++)
                db.Items.Add(new Item { Name = names[i], Category = i % 2 == 0 ? "paper" : "tools", UnitPrice = 1.25m + i, Deleted = false });
            db.SaveChanges();

            for (var n = 1; n <= sales; n++)
            {
                var sale = new Sale
                {
                    SaleTime = Start.AddHours(n * 7),
                    Status = n % 10 == 0 ? 2 : (n % 7 == 0 ? 1 : 0),
                    CustomerEmail = "customer" + n + "@example.test"
                };
                var lines = 2 + n % 3;
                for (var l = 0; l < lines; l++)
                {
                    sale.Items.Add(new SaleItem
                    {
                        ItemId = 1 + (n + l) % names.Length,
                        Quantity = l == 0 ? 0.5m + n % 4 : 1 + l,
                        UnitPrice = 0.25m * (1 + (n + l) % 9),
                        Discount = l == 1 ? 10m : (l == 2 ? 0.5m : 0m),
                        DiscountType = l == 2 ? 1 : 0
                    });
                }
                var gross = sale.Items.Sum(i => i.Quantity * i.UnitPrice);
                sale.Payments.Add(new Payment { Amount = Math.Round(gross, 2, MidpointRounding.AwayFromZero), Kind = 0 });
                if (n % 5 == 0) sale.Payments.Add(new Payment { Amount = 0.50m, Kind = 1 });
                db.Sales.Add(sale);
            }
            db.SaveChanges();
        }
    }
}
