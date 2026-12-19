using System;
using System.Linq;
using Microsoft.AspNetCore.Mvc;
using Tillcarry.Legacy.Data;

namespace Tillcarry.Legacy.Controllers
{
    public class SaleDto
    {
        public int Id { get; set; }
        public DateTime SaleTime { get; set; }
        public decimal Total { get; set; }
        public decimal Paid { get; set; }
        public int Lines { get; set; }
    }

    [Route("api/sales")]
    public class SalesController : Controller
    {
        private readonly LegacyDbContext _db;

        public SalesController(LegacyDbContext db) { _db = db; }

        static bool IsCompleted(int status) { return status == 0; }

        static bool InRange(DateTime t, DateTime? from, DateTime? to)
        {
            return (!from.HasValue || t >= from.Value) && (!to.HasValue || t < to.Value);
        }

        // Completed sales in a date range, with the sale total and what was paid.
        [HttpGet]
        public IActionResult List(DateTime? from, DateTime? to)
        {
            var sales = _db.Sales.Where(s => IsCompleted(s.Status) && InRange(s.SaleTime, from, to)).OrderBy(s => s.Id).ToList();
            var result = sales.Select(s =>
            {
                var items = _db.SaleItems.Where(i => i.SaleId == s.Id).ToList();
                var pays = _db.Payments.Where(p => p.SaleId == s.Id).ToList();
                return new SaleDto { Id = s.Id, SaleTime = s.SaleTime, Total = items.Sum(i => Money.LineTotal(i)), Paid = Money.Paid(pays), Lines = items.Count };
            }).ToList();
            return Ok(result);
        }

        [HttpGet("{id}")]
        public IActionResult Detail(int id)
        {
            var sale = _db.Sales.FirstOrDefault(s => s.Id == id && s.Status == 0);
            if (sale == null) return NotFound();
            var items = _db.SaleItems.Where(i => i.SaleId == id).ToList();
            var pays = _db.Payments.Where(p => p.SaleId == id).ToList();
            return Ok(new SaleDto { Id = sale.Id, SaleTime = sale.SaleTime, Total = items.Sum(i => Money.LineTotal(i)), Paid = Money.Paid(pays), Lines = items.Count });
        }
    }
}
