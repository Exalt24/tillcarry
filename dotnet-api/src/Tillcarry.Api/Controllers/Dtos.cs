using System.Text.Json.Serialization;

namespace Tillcarry.Api.Controllers;

// Every amount is a string holding the exact decimal, never a JSON float. Names are snake_case on the wire.

public sealed record ItemDto(
    int ItemId, string Name, string Category, string? ItemNumber, string UnitPrice,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CostPrice);

public sealed record SaleDto(
    int SaleId, string SaleTime, int? CustomerId, int EmployeeId, string? InvoiceNumber, string Total, string Paid);

public sealed record SaleLineDto(
    int Line, int ItemId, string? Name, string Quantity, string UnitPrice, string Discount, string DiscountType, string LineTotal);

public sealed record PaymentDto(string Type, string Amount, string CashRefund);

public sealed record SaleDetailDto(
    int SaleId, string SaleTime, int? CustomerId, int EmployeeId, string? InvoiceNumber, string Total, string Paid,
    IReadOnlyList<SaleLineDto> Lines, IReadOnlyList<PaymentDto> Payments);

public sealed record DayDto(string Day, long Sales, string Revenue, string Paid);

public sealed record DailySalesDto(string From, string To, IReadOnlyList<DayDto> Days);

public sealed record TokenDto(string Token, string[] Abilities, DateTimeOffset ExpiresAt);

public sealed record ExportDto(long Id, string Status, string From, string To, int? Rows, string? Error);
