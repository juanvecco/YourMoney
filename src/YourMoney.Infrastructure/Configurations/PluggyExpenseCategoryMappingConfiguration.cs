using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using YourMoney.Domain.Entities;

namespace YourMoney.Infrastructure.Configurations;

public sealed class PluggyExpenseCategoryMappingConfiguration : IEntityTypeConfiguration<PluggyExpenseCategoryMapping>
{
    public void Configure(EntityTypeBuilder<PluggyExpenseCategoryMapping> builder)
    {
        builder.ToTable("tbPluggyExpenseCategoryMapping");
        builder.HasKey(mapping => mapping.Id);
        builder.Property(mapping => mapping.ProviderCategoryId).IsRequired().HasMaxLength(64);
        builder.Property(mapping => mapping.ProviderDescription).IsRequired().HasMaxLength(255);
        builder.Property(mapping => mapping.RequiresConfirmation).IsRequired();
        builder.HasIndex(mapping => new { mapping.UsuarioId, mapping.ProviderCategoryId }).IsUnique();
        builder.HasIndex(mapping => mapping.IdCategoria);
        builder.HasOne<Categoria>()
            .WithMany()
            .HasForeignKey(mapping => mapping.IdCategoria)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
