using System;
using System.Collections.Generic;

namespace Tillcarry.Legacy.Data
{
    public class Item
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public string Category { get; set; }
        public decimal UnitPrice { get; set; }
        public bool Deleted { get; set; }
    }

    // Status: 0 completed, 1 suspended, 2 cancelled (the same codes the till data uses).
    public class Sale
    {
        public int Id { get; set; }
        public DateTime SaleTime { get; set; }
        public int Status { get; set; }
        public string CustomerEmail { get; set; }
        public List<SaleItem> Items { get; set; } = new List<SaleItem>();
        public List<Payment> Payments { get; set; } = new List<Payment>();
    }

    // DiscountType 0 is a percent off the line, 1 is a fixed amount off each unit.
    public class SaleItem
    {
        public int Id { get; set; }
        public int SaleId { get; set; }
        public int ItemId { get; set; }
        public decimal Quantity { get; set; }
        public decimal UnitPrice { get; set; }
        public decimal Discount { get; set; }
        public int DiscountType { get; set; }
    }

    // Kind: 0 payment, 1 refund. GatewayRef is the payment gateway's own event id, null for a cash payment.
    public class Payment
    {
        public int Id { get; set; }
        public int SaleId { get; set; }
        public decimal Amount { get; set; }
        public int Kind { get; set; }
        public string GatewayRef { get; set; }
    }
}
