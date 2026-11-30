using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;

namespace YourMoney.Infrastructure.Data
{
    public class ApplicationDbContext : IdentityDbContext<IdentityUser>, IDataProtectionKeyContext
    {
        public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : base(options) { }

        public DbSet<DataProtectionKey> DataProtectionKeys { get; set; }
        public DbSet<FunnelEvent> FunnelEvents { get; set; }

        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);
            builder.Entity<FunnelEvent>(entity =>
            {
                entity.ToTable("FunnelEvents");
                entity.HasKey(row => row.Id);
                entity.Property(row => row.AccountId).HasMaxLength(450);
                entity.Property(row => row.Type).HasMaxLength(40).IsRequired();
                entity.Property(row => row.Step).HasMaxLength(32);
                entity.Property(row => row.Method).HasMaxLength(12);
                entity.Property(row => row.Variant).HasMaxLength(24);
                entity.HasIndex(row => new { row.VisitorId, row.OccurredAtUtc });
                entity.HasIndex(row => new { row.AccountId, row.OccurredAtUtc });
                entity.HasIndex(row => row.OccurredAtUtc);
            });
        }
    }
}
