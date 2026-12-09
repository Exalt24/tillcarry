using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tillcarry.Api.Data;
using Tillcarry.Api.Domain;
using Tillcarry.Api.Exports;

namespace Tillcarry.Api.Controllers;

[ApiController]
[Route("api/exports")]
[Authorize(Policy = Abilities.ExportsCreate)]
public sealed class ExportsController(TillDbContext db, ExportQueue queue) : ControllerBase
{
    /// <summary>Queues the daily sales CSV and answers 202 at once. A background worker builds it.</summary>
    [HttpPost]
    public async Task<IActionResult> Store([FromBody] ExportRequest request, CancellationToken ct)
    {
        var (from, to) = request.Range();
        var export = new ExportJob
        {
            UserId = long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!),
            FromDate = from,
            ToDate = to,
            Status = ExportStatus.Queued,
        };
        db.Exports.Add(export);
        await db.SaveChangesAsync(ct);

        queue.Enqueue(export.Id);
        return Accepted(Shape(export));
    }

    [HttpGet("{id:long}")]
    public async Task<IActionResult> Show(long id, CancellationToken ct)
    {
        var export = await db.Exports.FindAsync([id], ct);
        if (export is null) return NotFound(new { message = "No export with that id." });

        if (!ExportAccess.CanView(long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!), export.UserId))
            return StatusCode(StatusCodes.Status403Forbidden, new { message = "This action is unauthorized." });

        return Ok(Shape(export));
    }

    private static ExportDto Shape(ExportJob e) =>
        new(e.Id, e.Status, e.FromDate.ToString("yyyy-MM-dd"), e.ToDate.ToString("yyyy-MM-dd"), e.Rows, e.Error);
}
