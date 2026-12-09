using System.ComponentModel.DataAnnotations.Schema;

namespace Tillcarry.Api.Data;

// Shapes read back from the money SQL.

public sealed class SaleRow
{
    [Column("sale_id")] public int SaleId { get; set; }
    [Column("sale_time")] public DateTimeOffset SaleTime { get; set; }
    [Column("customer_id")] public int? CustomerId { get; set; }
    [Column("employee_id")] public int EmployeeId { get; set; }
    [Column("invoice_number")] public string? InvoiceNumber { get; set; }
    [Column("total")] public decimal Total { get; set; }
    [Column("paid")] public decimal Paid { get; set; }
}

public sealed class DayRow
{
    [Column("day")] public DateOnly Day { get; set; }
    [Column("sales")] public long Sales { get; set; }
    [Column("revenue")] public decimal Revenue { get; set; }
    [Column("paid")] public decimal Paid { get; set; }
}
