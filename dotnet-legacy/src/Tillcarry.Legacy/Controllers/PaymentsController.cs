using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Newtonsoft.Json;
using Tillcarry.Legacy.Data;

namespace Tillcarry.Legacy.Controllers
{
    public class GatewayEvent
    {
        [JsonProperty("id")] public string Id { get; set; }
        [JsonProperty("sale_id")] public int SaleId { get; set; }
        [JsonProperty("amount")] public decimal Amount { get; set; }
    }

    [Route("api/payments")]
    public class PaymentsController : Controller
    {
        private readonly LegacyDbContext _db;
        private readonly IConfiguration _config;

        public PaymentsController(LegacyDbContext db, IConfiguration config) { _db = db; _config = config; }

        // A payment gateway tells the till a payment landed. The body is signed with a shared secret.
        [HttpPost("webhook")]
        public IActionResult Webhook()
        {
            string body;
            using (var reader = new StreamReader(Request.Body, Encoding.UTF8)) body = reader.ReadToEnd();
            var sent = Request.Headers["X-Signature"].ToString();
            var key = Encoding.UTF8.GetBytes(_config["Gateway:Secret"]);
            string expected;
            using (var hmac = new HMACSHA256(key))
                expected = string.Concat(hmac.ComputeHash(Encoding.UTF8.GetBytes(body)).Select(b => b.ToString("x2")));
            if (sent != expected) return Unauthorized();

            var evt = JsonConvert.DeserializeObject<GatewayEvent>(body);
            if (evt == null || evt.Id == null || !_db.Sales.Any(s => s.Id == evt.SaleId)) return BadRequest();
            _db.Payments.Add(new Payment { SaleId = evt.SaleId, Amount = evt.Amount, Kind = 0, GatewayRef = evt.Id });
            _db.SaveChanges();
            return Ok();
        }
    }
}
