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
            b.Entity<Sale>().HasMany(s => s.Items).WithOne().HasForeignKey(i => i.SaleId);
            b.Entity<Sale>().HasMany(s => s.Payments).WithOne().HasForeignKey(p => p.SaleId);
        }
    }
}
