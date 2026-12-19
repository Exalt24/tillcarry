using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Tillcarry.Legacy.Data;
using Xunit;

namespace Tillcarry.Legacy.Tests
{
    // Written BEFORE any fix, against the code as it came: each test pins what the service does today, defects included,
    // so a later change can be shown to alter one behaviour and nothing else.
    public class CharacterizationTests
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

        [Fact]
        public async Task List_returns_the_completed_sales_in_a_range()
        {
            using (var app = new App())
            {
                var rows = JArray.Parse(await app.CreateClient().GetStringAsync("/api/sales"));
                int expected;
                using (var db = app.NewContext()) expected = db.Sales.Count(s => s.Status == 0);
                Assert.Equal(expected, rows.Count);

                var from = Seeder.Start.AddHours(7 * 10).ToString("s");
                var to = Seeder.Start.AddHours(7 * 20).ToString("s");
                var ranged = JArray.Parse(await app.CreateClient().GetStringAsync("/api/sales?from=" + from + "&to=" + to));
                int inRange;
                using (var db = app.NewContext()) inRange = db.Sales.Count(s => s.Status == 0 && s.SaleTime >= Seeder.Start.AddHours(70) && s.SaleTime < Seeder.Start.AddHours(140));
                Assert.Equal(inRange, ranged.Count);
            }
        }

        [Fact]
        public async Task Pins_the_list_filter_running_in_memory()
        {
            using (var app = new App())
            {
                await app.CreateClient().GetStringAsync("/api/sales");
                Assert.Contains(app.Log.Warnings, w => w.Contains("evaluated locally"));
            }
        }

        [Fact]
        public async Task Pins_two_extra_queries_per_sale()
        {
            using (var app = new App())
            {
                await app.CreateClient().GetStringAsync("/api/sales");
                int completed;
                using (var db = app.NewContext()) completed = db.Sales.Count(s => s.Status == 0);
                Assert.Equal(1 + 2 * completed, app.Log.Commands.Count);
            }
        }

        [Fact]
        public void Pins_a_halfway_line_total_rounded_to_even()
        {
            Assert.Equal(0.12m, Money.LineTotal(new SaleItem { Quantity = 1m, UnitPrice = 0.125m }));
            Assert.Equal(0.14m, Money.LineTotal(new SaleItem { Quantity = 1m, UnitPrice = 0.135m }));
        }

        [Fact]
        public async Task Webhook_with_a_bad_signature_is_refused()
        {
            using (var app = new App())
            {
                var body = "{\"id\":\"evt_1\",\"sale_id\":1,\"amount\":5.00}";
                var res = await Post(app.CreateClient(), body, "00");
                Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
                using (var db = app.NewContext()) Assert.False(db.Payments.Any(p => p.GatewayRef == "evt_1"));
            }
        }

        [Fact]
        public async Task Webhook_with_a_good_signature_adds_one_payment()
        {
            using (var app = new App())
            {
                var body = "{\"id\":\"evt_2\",\"sale_id\":1,\"amount\":5.00}";
                var res = await Post(app.CreateClient(), body, Sign(body));
                Assert.Equal(HttpStatusCode.OK, res.StatusCode);
                using (var db = app.NewContext()) Assert.Equal(1, db.Payments.Count(p => p.GatewayRef == "evt_2"));
            }
        }

        [Fact]
        public async Task Pins_a_redelivered_webhook_paying_twice()
        {
            using (var app = new App())
            {
                var body = "{\"id\":\"evt_3\",\"sale_id\":1,\"amount\":5.00}";
                var c = app.CreateClient();
                await Post(c, body, Sign(body));
                await Post(c, body, Sign(body));
                using (var db = app.NewContext()) Assert.Equal(2, db.Payments.Count(p => p.GatewayRef == "evt_3"));
            }
        }
    }
}
