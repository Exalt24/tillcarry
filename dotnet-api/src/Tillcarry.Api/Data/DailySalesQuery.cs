using Microsoft.EntityFrameworkCore;

namespace Tillcarry.Api.Data;

public static class DailySalesQuery
{
    /// <summary>Used by the report endpoint and by the export job, so both give the same cents.</summary>
    public static Task<List<DayRow>> RunAsync(TillDbContext db, DateOnly from, DateOnly to, CancellationToken ct) =>
        db.Database.SqlQueryRaw<DayRow>(SalesSql.DailySales, Sale.Completed, from, to).ToListAsync(ct);
}
