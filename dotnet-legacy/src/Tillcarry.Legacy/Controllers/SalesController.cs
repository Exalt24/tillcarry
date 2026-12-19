using System;
using System.Linq;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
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

        static SaleDto ToDto(Sale s)
        {
            return new SaleDto { Id = s.Id, SaleTime = s.SaleTime, Total = s.Items.Sum(i => Money.LineTotal(i)), Paid = Money.Paid(s.Payments), Lines = s.Items.Count };
        }

        // Completed sales in a date range, with the sale total and what was paid.
        // The filter is written inline so EF Core 2.0 can translate it to SQL, and the lines and payments come in with the sales
        // (three queries however many sales match, not two more per sale).
        [HttpGet]
        public IActionResult List(DateTime? from, DateTime? to)
        {
            var query = _db.Sales.AsNoTracking().Where(s => s.Status == 0);
            if (from.HasValue) query = query.Where(s => s.SaleTime >= from.Value);
            if (to.HasValue) query = query.Where(s => s.SaleTime < to.Value);
            var sales = query.Include(s => s.Items).Include(s => s.Payments).OrderBy(s => s.Id).ToList();
            return Ok(sales.Select(ToDto).ToList());
        }

        [HttpGet("{id}")]
        public IActionResult Detail(int id)
        {
            var sale = _db.Sales.AsNoTracking().Include(s => s.Items).Include(s => s.Payments).FirstOrDefault(s => s.Id == id && s.Status == 0);
            if (sale == null) return NotFound();
            return Ok(ToDto(sale));
        }
    }
}
