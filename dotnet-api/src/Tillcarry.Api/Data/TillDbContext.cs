using Microsoft.EntityFrameworkCore;

namespace Tillcarry.Api.Data;

public sealed class TillDbContext(DbContextOptions<TillDbContext> options) : DbContext(options)
{
    public const string TillSchema = "ospos";
    public const string AppSchema = "dotnet_api";

    public DbSet<Item> Items => Set<Item>();
    public DbSet<Sale> Sales => Set<Sale>();
    public DbSet<SaleLine> SaleLines => Set<SaleLine>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<ApiToken> ApiTokens => Set<ApiToken>();
    public DbSet<ExportJob> Exports => Set<ExportJob>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Item>(e =>
        {
            e.ToTable("ospos_items", TillSchema);
            e.HasKey(x => x.ItemId);
            e.Property(x => x.ItemId).HasColumnName("item_id");
            e.Property(x => x.Name).HasColumnName("name");
            e.Property(x => x.Category).HasColumnName("category");
            e.Property(x => x.ItemNumber).HasColumnName("item_number");
            e.Property(x => x.UnitPrice).HasColumnName("unit_price");
            e.Property(x => x.CostPrice).HasColumnName("cost_price");
            e.Property(x => x.Deleted).HasColumnName("deleted");
        });

        b.Entity<Sale>(e =>
        {
            e.ToTable("ospos_sales", TillSchema);
            e.HasKey(x => x.SaleId);
            e.Property(x => x.SaleId).HasColumnName("sale_id");
            e.Property(x => x.SaleTime).HasColumnName("sale_time");
            e.Property(x => x.CustomerId).HasColumnName("customer_id");
            e.Property(x => x.EmployeeId).HasColumnName("employee_id");
            e.Property(x => x.InvoiceNumber).HasColumnName("invoice_number");
            e.Property(x => x.SaleStatus).HasColumnName("sale_status");
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.SaleId);
            e.HasMany(x => x.Payments).WithOne().HasForeignKey(x => x.SaleId);
        });

        b.Entity<SaleLine>(e =>
        {
            e.ToTable("ospos_sales_items", TillSchema);
            e.HasKey(x => new { x.SaleId, x.ItemId, x.Line });
            e.Property(x => x.SaleId).HasColumnName("sale_id");
            e.Property(x => x.ItemId).HasColumnName("item_id");
            e.Property(x => x.Line).HasColumnName("line");
            e.Property(x => x.QuantityPurchased).HasColumnName("quantity_purchased");
            e.Property(x => x.ItemUnitPrice).HasColumnName("item_unit_price");
            e.Property(x => x.Discount).HasColumnName("discount");
            e.Property(x => x.DiscountType).HasColumnName("discount_type");
            e.HasOne(x => x.Item).WithMany().HasForeignKey(x => x.ItemId);
        });

        b.Entity<Payment>(e =>
        {
            e.ToTable("ospos_sales_payments", TillSchema);
            e.HasKey(x => x.PaymentId);
            e.Property(x => x.PaymentId).HasColumnName("payment_id");
            e.Property(x => x.SaleId).HasColumnName("sale_id");
            e.Property(x => x.PaymentType).HasColumnName("payment_type");
            e.Property(x => x.PaymentAmount).HasColumnName("payment_amount");
            e.Property(x => x.CashRefund).HasColumnName("cash_refund");
        });

        b.Entity<AppUser>(e =>
        {
            e.ToTable("users", AppSchema);
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.Name).HasColumnName("name");
            e.Property(x => x.Email).HasColumnName("email");
            e.Property(x => x.PasswordHash).HasColumnName("password_hash");
            e.Property(x => x.Role).HasColumnName("role");
        });

        b.Entity<ApiToken>(e =>
        {
            e.ToTable("api_tokens", AppSchema);
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.UserId).HasColumnName("user_id");
            e.Property(x => x.Name).HasColumnName("name");
            e.Property(x => x.TokenHash).HasColumnName("token_hash");
            e.Property(x => x.Abilities).HasColumnName("abilities");
            e.Property(x => x.ExpiresAt).HasColumnName("expires_at");
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId);
        });

        b.Entity<ExportJob>(e =>
        {
            e.ToTable("exports", AppSchema);
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.UserId).HasColumnName("user_id");
            e.Property(x => x.FromDate).HasColumnName("from_date");
            e.Property(x => x.ToDate).HasColumnName("to_date");
            e.Property(x => x.Status).HasColumnName("status");
            e.Property(x => x.Path).HasColumnName("path");
            e.Property(x => x.Rows).HasColumnName("rows");
            e.Property(x => x.Error).HasColumnName("error");
        });
    }

    // The till data is read only here. A bug that tried to save a change to it fails loudly.
    private static readonly Type[] TillTypes = [typeof(Item), typeof(Sale), typeof(SaleLine), typeof(Payment)];

    private void RefuseTillWrites()
    {
        var touched = ChangeTracker.Entries()
            .Any(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted
                      && TillTypes.Contains(e.Entity.GetType()));
        if (touched) throw new InvalidOperationException("The till data is read only.");
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        RefuseTillWrites();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        RefuseTillWrites();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }
}
