using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tillcarry.Api.Data;
using Tillcarry.Api.Domain;

namespace Tillcarry.Api.Controllers;

[ApiController]
[Route("api/reports")]
[Authorize(Policy = Abilities.ReportsRead)]
public sealed class ReportsController(TillDbContext db) : ControllerBase
{
    /// <summary>Sales count, revenue and paid amount per day, from one SQL query.</summary>
    [HttpGet("daily-sales")]
    public async Task<DailySalesDto> DailySales([FromQuery] DateRangeQuery query, CancellationToken ct)
    {
        var (from, to) = query.Range();
        var days = await DailySalesQuery.RunAsync(db, from, to, ct);

        return new DailySalesDto(query.From!, query.To!,
            days.Select(d => new DayDto(d.Day.ToString("yyyy-MM-dd"), d.Sales, Money.Cents(d.Revenue), Money.Cents(d.Paid))).ToList());
    }
}
