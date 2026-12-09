using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Tillcarry.Api.Data;
using Tillcarry.Api.Domain;

namespace Tillcarry.Api.Controllers;

[ApiController]
[Route("api/sales")]
[Authorize(Policy = Abilities.SalesRead)]
public sealed class SalesController(TillDbContext db) : ControllerBase
{
    public const string TimeFormat = "yyyy-MM-dd'T'HH:mm:sszzz";

    /// <summary>Completed sales, newest first. Totals are summed by PostgreSQL in the same query.</summary>
    [HttpGet]
    public async Task<Page<SaleDto>> Index([FromQuery] PageQuery query, CancellationToken ct)
    {
        var total = await db.Sales.CountAsync(s => s.SaleStatus == Sale.Completed, ct);
        var rows = await db.Database
            .SqlQueryRaw<SaleRow>(SalesSql.SaleList, Sale.Completed, query.PerPage, (query.Page - 1) * query.PerPage)
            .ToListAsync(ct);

        var data = rows.Select(r => new SaleDto(
            r.SaleId, r.SaleTime.ToString(TimeFormat), r.CustomerId, r.EmployeeId, r.InvoiceNumber,
            Money.Text(r.Total), Money.Text(r.Paid))).ToList();

        return Page<SaleDto>.Of(data, query.Page, query.PerPage, total);
    }

    /// <summary>
    /// One sale with its lines, item names and payments: a fixed number of queries whatever the line
    /// count. Line totals here use <see cref="Money.LineTotal"/>, and a test requires them to equal
    /// the totals PostgreSQL computes for the list.
    /// </summary>
    [HttpGet("{id:int}")]
    public async Task<IActionResult> Show(int id, CancellationToken ct)
    {
        var sale = await db.Sales.AsNoTracking().AsSplitQuery()
            .Include(s => s.Lines.OrderBy(l => l.Line)).ThenInclude(l => l.Item)
            .Include(s => s.Payments.OrderBy(p => p.PaymentId))
            .FirstOrDefaultAsync(s => s.SaleId == id, ct);
        if (sale is null) return NotFound(new { message = "No sale with that id." });

        var lines = sale.Lines.Select(l => new
        {
            Row = l,
            Total = Money.LineTotal(l.QuantityPurchased, l.ItemUnitPrice, l.Discount, l.DiscountType),
        }).ToList();

        var paid = sale.Payments.Sum(p => p.PaymentAmount - p.CashRefund);

        return Ok(new SaleDetailDto(
            sale.SaleId, sale.SaleTime.ToString(TimeFormat), sale.CustomerId, sale.EmployeeId, sale.InvoiceNumber,
            Money.Text(lines.Sum(l => l.Total)), Money.Text(paid),
            lines.Select(l => new SaleLineDto(
                l.Row.Line, l.Row.ItemId, l.Row.Item?.Name, Money.Text(l.Row.QuantityPurchased),
                Money.Text(l.Row.ItemUnitPrice), Money.Text(l.Row.Discount),
                l.Row.DiscountType == Money.PercentDiscount ? "percent" : "fixed", Money.Text(l.Total))).ToList(),
            sale.Payments.Select(p => new PaymentDto(p.PaymentType, Money.Text(p.PaymentAmount), Money.Text(p.CashRefund))).ToList()));
    }
}
