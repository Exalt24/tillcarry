using Microsoft.EntityFrameworkCore;

namespace Tillcarry.Legacy.Data
{
    public class LegacyDbContext : DbContext
    {
        public LegacyDbContext(DbContextOptions<LegacyDbContext> options) : base(options) { }

        public DbSet<Item> Items { get; set; }
        public DbSet<Sale> Sales { get; set; }
        public DbSet<SaleItem> SaleItems { get; set; }
        public DbSet<Payment> Payments { get; set; }

        protected override void OnModelCreating(ModelBuilder b)
        {
            b.Entity<Item>().ToTable("items");
            b.Entity<Sale>().ToTable("sales");
            b.Entity<SaleItem>().ToTable("sale_items");
            b.Entity<Payment>().ToTable("payments");
            // One row per gateway event id: a redelivered webhook can never write a second payment, even if two deliveries race.
            b.Entity<Payment>().HasIndex(p => p.GatewayRef).IsUnique();
            b.Entity<Sale>().HasMany(s => s.Items).WithOne().HasForeignKey(i => i.SaleId);
            b.Entity<Sale>().HasMany(s => s.Payments).WithOne().HasForeignKey(p => p.SaleId);
        }
    }
}

