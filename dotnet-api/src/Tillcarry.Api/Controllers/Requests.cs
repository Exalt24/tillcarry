using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Microsoft.AspNetCore.Mvc;

namespace Tillcarry.Api.Controllers;

public class PageQuery
{
    [FromQuery(Name = "per_page")]
    [Range(1, 100)]
    public int PerPage { get; set; } = 25;

    [FromQuery(Name = "page")]
    [Range(1, int.MaxValue)]
    public int Page { get; set; } = 1;
}

public sealed class ItemsQuery : PageQuery
{
    [FromQuery(Name = "category")]
    [MaxLength(255)]
    public string? Category { get; set; }

    [FromQuery(Name = "q")]
    [MaxLength(100)]
    public string? Q { get; set; }
}

/// <summary>A required pair of dates written yyyy-MM-dd, the second not before the first.</summary>
public class DateRangeQuery : IValidatableObject
{
    [FromQuery(Name = "from")]
    [Required]
    public string? From { get; set; }

    [FromQuery(Name = "to")]
    [Required]
    public string? To { get; set; }

    protected virtual int? MaxDays => null;

    public static bool TryDate(string? text, out DateOnly date) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    public (DateOnly From, DateOnly To) Range() => (DateOnly.ParseExact(From!, "yyyy-MM-dd", CultureInfo.InvariantCulture),
        DateOnly.ParseExact(To!, "yyyy-MM-dd", CultureInfo.InvariantCulture));

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        var fromOk = TryDate(From, out var from);
        var toOk = TryDate(To, out var to);
        if (From is not null && !fromOk)
            yield return new ValidationResult("The from field must match the format Y-m-d.", ["from"]);
        if (To is not null && !toOk)
            yield return new ValidationResult("The to field must match the format Y-m-d.", ["to"]);
        if (!fromOk || !toOk) yield break;

        if (to < from)
            yield return new ValidationResult("The to field must be a date after or equal to from.", ["to"]);
        else if (MaxDays is { } max && to.DayNumber - from.DayNumber > max)
            yield return new ValidationResult("The range is limited to one year.", ["to"]);
    }
}

public sealed class ExportRequest : DateRangeQuery
{
    public const int OneYearInDays = 366;

    protected override int? MaxDays => OneYearInDays;
}

public sealed class LoginRequest
{
    [Required, EmailAddress]
    public string? Email { get; set; }

    [Required]
    public string? Password { get; set; }

    [Required, MaxLength(64)]
    public string? Device { get; set; }
}
