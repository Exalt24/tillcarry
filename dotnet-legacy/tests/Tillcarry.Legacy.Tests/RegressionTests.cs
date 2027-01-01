using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Newtonsoft.Json.Linq;
using Tillcarry.Legacy.Data;
using Xunit;

namespace Tillcarry.Legacy.Tests
{
    // The four defects pinned in the first commit, now asserted the right way round.
    public class RegressionTests
    {
        static string Sign(string body)
        {
            using (var h = new HMACSHA256(Encoding.UTF8.GetBytes(App.Secret)))
                return string.Concat(h.ComputeHash(Encoding.UTF8.GetBytes(body)).Select(b => b.ToString("x2")));
        }

        static async Task<HttpResponseMessage> Post(HttpClient c, string body, string sig)
        {
            var req = new HttpRequestMessage(HttpMethod.Post, "/api/payments/webhook") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            req.Headers.Add("X-Signature", sig);
            return await c.SendAsync(req);
        }

        // 1. The list filter runs in SQL, not in memory.
        [Fact]
        public async Task The_list_filter_is_translated_to_sql()
        {
            using (var app = new App())
            {
                var from = Seeder.Start.AddHours(70).ToString("s");
                await app.CreateClient().GetStringAsync("/api/sales?from=" + from);
                Assert.DoesNotContain(app.Log.Warnings, w => w.Contains("evaluated locally"));
                var salesQuery = app.Log.Commands.First(c => c.Contains("FROM \"sales\""));
                Assert.Contains("\"s\".\"Status\" = 0", salesQuery);
                Assert.Contains("\"s\".\"SaleTime\" >=", salesQuery);
            }
        }

        // The range is from inclusive and to exclusive, tried on the exact time of a completed sale.
        [Fact]
        public async Task The_range_includes_from_and_excludes_to()
        {
            using (var app = new App())
            {
                DateTime t;
                using (var db = app.NewContext()) t = db.Sales.OrderBy(s => s.Id).First(s => s.Status == 0 && s.Id > 3).SaleTime;
                var c = app.CreateClient();
                var asFrom = JArray.Parse(await c.GetStringAsync("/api/sales?from=" + t.ToString("s") + "&to=" + t.AddMinutes(1).ToString("s")));
                var asTo = JArray.Parse(await c.GetStringAsync("/api/sales?from=" + t.AddHours(-1).ToString("s") + "&to=" + t.ToString("s")));
                Assert.Equal(1, asFrom.Count);
                Assert.Equal(0, asTo.Count);
            }
        }

        // 2. The number of queries no longer depends on the number of sales.
        [Fact]
        public async Task The_query_count_does_not_grow_with_the_rows()
        {
            int few, many;
            using (var app = new App(6)) { await app.CreateClient().GetStringAsync("/api/sales"); few = app.Log.Commands.Count; }
            using (var app = new App(60)) { await app.CreateClient().GetStringAsync("/api/sales"); many = app.Log.Commands.Count; }
            Assert.Equal(3, few);
            Assert.Equal(few, many);
        }

        // Every figure the list returns, recounted from the raw rows with plain decimal arithmetic.
        [Fact]
        public async Task Every_total_and_paid_matches_an_independent_recount()
        {
            using (var app = new App(40))
            {
                var rows = JArray.Parse(await app.CreateClient().GetStringAsync("/api/sales"));
                Assert.NotEmpty(rows);
                using (var db = app.NewContext())
                {
                    foreach (var row in rows)
                    {
                        var id = (int)row["id"];
                        decimal total = 0m;
                        foreach (var i in db.SaleItems.AsNoTracking().Where(x => x.SaleId == id).ToList())
                        {
                            var gross = i.Quantity * i.UnitPrice;
                            var off = i.DiscountType == 0 ? gross * i.Discount / 100m : i.Discount * i.Quantity;
                            total += Math.Round(gross - Math.Round(off, 2, MidpointRounding.AwayFromZero), 2, MidpointRounding.AwayFromZero);
                        }
                        var paid = db.Payments.AsNoTracking().Where(p => p.SaleId == id).ToList().Sum(p => p.Kind == 1 ? -p.Amount : p.Amount);
                        Assert.Equal(total, (decimal)row["total"]);
                        Assert.Equal(paid, (decimal)row["paid"]);
                    }
                }
            }
        }

        // 3. Halfway goes away from zero, for percent and fixed discounts too.
        [Theory]
        [InlineData("1", "0.125", "0", 0, "0.13")]
        [InlineData("1", "0.135", "0", 0, "0.14")]
        [InlineData("1", "2.675", "0", 0, "2.68")]
        [InlineData("3", "0.835", "0", 0, "2.51")]
        [InlineData("2", "1.25", "50", 0, "1.25")]
        [InlineData("1", "1.005", "0", 1, "1.01")]
        [InlineData("1", "1.50", "0.255", 1, "1.24")]
        public void A_halfway_line_total_goes_away_from_zero(string qty, string price, string discount, int type, string expected)
        {
            var line = new SaleItem { Quantity = decimal.Parse(qty), UnitPrice = decimal.Parse(price), Discount = decimal.Parse(discount), DiscountType = type };
            Assert.Equal(decimal.Parse(expected), Money.LineTotal(line));
        }

        // The till's discount rule (OSPOS 3.3.9, Sale_lib::get_item_discount): a fixed discount comes off each unit, and the discount is rounded to the cent first.
        [Theory]
        [InlineData("3", "83.18", "10", 1, "219.54")]
        [InlineData("0.5", "10.01", "0.25", 1, "4.88")]
        [InlineData("1", "83.15", "10", 0, "74.83")]
        [InlineData("-2", "5.00", "1.00", 1, "-8.00")]
        public void A_discount_comes_off_as_the_till_takes_it_off(string qty, string price, string discount, int type, string expected)
        {
            var line = new SaleItem { Quantity = decimal.Parse(qty), UnitPrice = decimal.Parse(price), Discount = decimal.Parse(discount), DiscountType = type };
            Assert.Equal(decimal.Parse(expected), Money.LineTotal(line));
        }

        // The seeded sale 1 has a fixed discount of 0.50 on a line of three, so 1.50 comes off it, in the list and on the detail page.
        [Fact]
        public async Task A_seeded_sale_takes_its_fixed_discount_off_each_unit()
        {
            using (var app = new App())
            {
                var client = app.CreateClient();
                var listed = JArray.Parse(await client.GetStringAsync("/api/sales")).Single(r => (int)r["id"] == 1);
                var detail = JObject.Parse(await client.GetStringAsync("/api/sales/1"));
                // 1.5 x 0.50 = 0.75, then 2 x 0.75 less 10 percent = 1.35, then 3 x (1.00 - 0.50) = 1.50
                Assert.Equal(3.60m, (decimal)listed["total"]);
                Assert.Equal(3.60m, (decimal)detail["total"]);
            }
        }

        // 4. A redelivered webhook pays once.
        [Fact]
        public async Task A_redelivered_webhook_pays_once_and_still_answers_200()
        {
            using (var app = new App())
            {
                var body = "{\"id\":\"evt_9\",\"sale_id\":1,\"amount\":5.00}";
                var c = app.CreateClient();
                Assert.Equal(HttpStatusCode.OK, (await Post(c, body, Sign(body))).StatusCode);
                Assert.Equal(HttpStatusCode.OK, (await Post(c, body, Sign(body))).StatusCode);
                using (var db = app.NewContext()) Assert.Equal(1, db.Payments.Count(p => p.GatewayRef == "evt_9"));
            }
        }

        [Fact]
        public void The_unique_index_refuses_a_second_row_for_one_gateway_event()
        {
            using (var app = new App())
            using (var db = app.NewContext())
            {
                db.Payments.Add(new Payment { SaleId = 1, Amount = 1m, GatewayRef = "evt_race" });
                db.SaveChanges();
                db.Payments.Add(new Payment { SaleId = 1, Amount = 1m, GatewayRef = "evt_race" });
                Assert.Throws<DbUpdateException>(() => db.SaveChanges());
            }
        }

        [Fact]
        public void Cash_payments_with_no_gateway_event_can_repeat()
        {
            using (var app = new App())
            using (var db = app.NewContext())
            {
                db.Payments.Add(new Payment { SaleId = 1, Amount = 1m });
                db.Payments.Add(new Payment { SaleId = 1, Amount = 1m });
                db.SaveChanges();
            }
        }

        [Theory]
        [InlineData("")]
        [InlineData("00")]
        [InlineData("not-hex-at-all-and-much-longer-than-sixty-four-characters-so-the-length-differs-too")]
        public async Task A_wrong_or_missing_signature_is_refused_whatever_its_length(string sig)
        {
            using (var app = new App())
            {
                var body = "{\"id\":\"evt_sig\",\"sale_id\":1,\"amount\":5.00}";
                Assert.Equal(HttpStatusCode.Unauthorized, (await Post(app.CreateClient(), body, sig)).StatusCode);
            }
        }

        [Fact]
        public async Task A_sale_that_is_not_completed_has_no_detail()
        {
            using (var app = new App())
            {
                int open, other;
                using (var db = app.NewContext()) { open = db.Sales.First(s => s.Status == 0).Id; other = db.Sales.First(s => s.Status != 0).Id; }
                Assert.Equal(HttpStatusCode.NotFound, (await app.CreateClient().GetAsync("/api/sales/" + other)).StatusCode);
                Assert.Equal(HttpStatusCode.OK, (await app.CreateClient().GetAsync("/api/sales/" + open)).StatusCode);
            }
        }
    }
}

