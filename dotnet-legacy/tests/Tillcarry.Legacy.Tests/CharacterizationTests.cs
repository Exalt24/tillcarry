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
    // Written BEFORE any fix, against the code as it came. These are the behaviours that were right and had to stay right; the four that were wrong were pinned
    // here as well and are flipped in RegressionTests (see the first commit of this folder).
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

    }
}

