namespace Tillcarry.Api.Data;

// The migrated till data (schema "ospos"). Mapped, never migrated: nothing here creates or alters it.

public sealed class Item
{
    public int ItemId { get; set; }
    public string Name { get; set; } = "";
    public string Category { get; set; } = "";
    public string? ItemNumber { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal CostPrice { get; set; }
    public bool Deleted { get; set; }
}

public sealed class Sale
{
    public const short Completed = 0;

    public int SaleId { get; set; }
    public DateTimeOffset SaleTime { get; set; }
    public int? CustomerId { get; set; }
    public int EmployeeId { get; set; }
    public string? InvoiceNumber { get; set; }
    public short SaleStatus { get; set; }
    public List<SaleLine> Lines { get; set; } = [];
    public List<Payment> Payments { get; set; } = [];
}

/// <summary>The key is (sale_id, item_id, line).</summary>
public sealed class SaleLine
{
    public int SaleId { get; set; }
    public int ItemId { get; set; }
    public int Line { get; set; }
    public decimal QuantityPurchased { get; set; }
    public decimal ItemUnitPrice { get; set; }
    public decimal Discount { get; set; }
    public short DiscountType { get; set; }
    public Item? Item { get; set; }
}

public sealed class Payment
{
    public int PaymentId { get; set; }
    public int SaleId { get; set; }
    public string PaymentType { get; set; } = "";
    public decimal PaymentAmount { get; set; }
    public decimal CashRefund { get; set; }
}

// The API's own tables (schema "dotnet_api"), created next to the till data and never inside it.

public sealed class AppUser
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string Role { get; set; } = Domain.Roles.Cashier;
}

public sealed class ApiToken
{
    public long Id { get; set; }
    public long UserId { get; set; }
    public string Name { get; set; } = "";
    public string TokenHash { get; set; } = "";
    public string Abilities { get; set; } = "";
    public DateTimeOffset ExpiresAt { get; set; }
    public AppUser? User { get; set; }
}

public static class ExportStatus
{
    public const string Queued = "queued";
    public const string Running = "running";
    public const string Done = "done";
    public const string Failed = "failed";
}

public sealed class ExportJob
{
    public long Id { get; set; }
    public long UserId { get; set; }
    public DateOnly FromDate { get; set; }
    public DateOnly ToDate { get; set; }
    public string Status { get; set; } = ExportStatus.Queued;
    public string? Path { get; set; }
    public int? Rows { get; set; }
    public string? Error { get; set; }
}
