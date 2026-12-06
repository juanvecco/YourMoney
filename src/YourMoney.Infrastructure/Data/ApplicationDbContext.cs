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
        public DbSet<CobrancaAssinatura> CobrancasAssinatura { get; set; }
        public DbSet<AsaasWebhookEvent> AsaasWebhookEvents { get; set; }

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

            builder.Entity<CobrancaAssinatura>(entity =>
            {
                entity.ToTable("CobrancasAssinatura");
                entity.HasKey(row => row.Id);
                entity.Property(row => row.UserId).HasMaxLength(450).IsRequired();
                entity.Property(row => row.OpenUserId).HasMaxLength(450);
                entity.Property(row => row.ExternalReference).HasMaxLength(80).IsRequired();
                entity.Property(row => row.AsaasCheckoutId).HasMaxLength(80);
                entity.Property(row => row.AsaasCustomerId).HasMaxLength(80);
                entity.Property(row => row.AsaasSubscriptionId).HasMaxLength(80);
                entity.Property(row => row.AsaasPaymentId).HasMaxLength(80);
                entity.Property(row => row.PaymentUrl).HasMaxLength(500);
                entity.Property(row => row.Status).HasMaxLength(32).IsRequired();
                entity.Property(row => row.PaymentStatus).HasMaxLength(32).IsRequired();
                entity.Property(row => row.PaymentMethod).HasMaxLength(24).IsRequired();
                entity.Property(row => row.Value).HasPrecision(18, 2);
                entity.Property(row => row.Currency).HasMaxLength(3).IsRequired();
                entity.Property(row => row.Cycle).HasMaxLength(20).IsRequired();
                entity.HasIndex(row => row.ExternalReference).IsUnique();
                entity.HasIndex(row => new { row.UserId, row.CreatedAtUtc });
                entity.HasIndex(row => row.OpenUserId)
                    .IsUnique()
                    .HasFilter("[OpenUserId] IS NOT NULL");
                entity.HasIndex(row => row.AsaasCheckoutId)
                    .IsUnique()
                    .HasFilter("[AsaasCheckoutId] IS NOT NULL");
                entity.HasIndex(row => row.AsaasSubscriptionId)
                    .IsUnique()
                    .HasFilter("[AsaasSubscriptionId] IS NOT NULL");
            });

            builder.Entity<AsaasWebhookEvent>(entity =>
            {
                entity.ToTable("AsaasWebhookEvents");
                entity.HasKey(row => row.Id);
                entity.Property(row => row.ProviderEventId).HasMaxLength(160).IsRequired();
                entity.Property(row => row.EventType).HasMaxLength(80).IsRequired();
                entity.Property(row => row.CheckoutId).HasMaxLength(80);
                entity.Property(row => row.SubscriptionId).HasMaxLength(80);
                entity.Property(row => row.PaymentId).HasMaxLength(80);
                entity.Property(row => row.CustomerId).HasMaxLength(80);
                entity.Property(row => row.ExternalReference).HasMaxLength(80);
                entity.Property(row => row.ProviderStatus).HasMaxLength(40);
                entity.Property(row => row.ProviderDueDate).HasMaxLength(32);
                entity.Property(row => row.PaymentUrl).HasMaxLength(500);
                entity.HasIndex(row => row.ProviderEventId).IsUnique();
                entity.HasIndex(row => new { row.CustomerId, row.ProcessedAtUtc });
            });
        }
    }
}
