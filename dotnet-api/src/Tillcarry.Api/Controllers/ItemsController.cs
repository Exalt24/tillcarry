using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Tillcarry.Api.Auth;
using Tillcarry.Api.Data;
using Tillcarry.Api.Domain;

namespace Tillcarry.Api.Controllers;

[ApiController]
[Route("api/items")]
[Authorize(Policy = Abilities.ItemsRead)]
public sealed class ItemsController(TillDbContext db) : ControllerBase
{
    /// <summary>The catalogue with category and name search. A cashier never receives cost_price.</summary>
    [HttpGet]
    public async Task<Page<ItemDto>> Index([FromQuery] ItemsQuery query, CancellationToken ct)
    {
        var items = db.Items.AsNoTracking().Where(i => !i.Deleted);

        if (!string.IsNullOrEmpty(query.Category))
            items = items.Where(i => i.Category == query.Category);
        if (!string.IsNullOrEmpty(query.Q))
            items = items.Where(i => EF.Functions.Like(i.Name.ToLower(), LikeEscape.Contains(query.Q), LikeEscape.EscapeChar));

        // What the shop paid is a manager's number: a cashier token never receives the field.
        var seesCost = User.HasClaim(TokenAuth.AbilityClaim, Abilities.ReportsRead);

        var total = await items.CountAsync(ct);
        var rows = await items.OrderBy(i => i.ItemId)
            .Skip((query.Page - 1) * query.PerPage).Take(query.PerPage).ToListAsync(ct);

        var data = rows.Select(i => new ItemDto(
            i.ItemId, i.Name, i.Category, i.ItemNumber, Money.Text(i.UnitPrice),
            seesCost ? Money.Text(i.CostPrice) : null)).ToList();

        return Page<ItemDto>.Of(data, query.Page, query.PerPage, total);
    }
}
