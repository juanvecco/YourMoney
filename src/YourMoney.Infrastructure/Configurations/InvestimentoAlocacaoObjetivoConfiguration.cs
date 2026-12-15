using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using YourMoney.Domain.Entities;

namespace YourMoney.Infrastructure.Configurations;

public sealed class InvestimentoAlocacaoObjetivoConfiguration : IEntityTypeConfiguration<InvestimentoAlocacaoObjetivo>
{
    public void Configure(EntityTypeBuilder<InvestimentoAlocacaoObjetivo> builder)
    {
        builder.ToTable("tbInvestimentoAlocacaoObjetivo", table => table.HasCheckConstraint(
            "CK_InvestimentoAlocacaoObjetivo_ValorAlocado",
            "[ValorAlocado] > 0"));
        builder.HasKey(x => x.Id);
        // O construtor já atribui o GUID, inclusive a parcelas novas de investimentos existentes.
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.ValorAlocado).HasColumnType("decimal(18,2)").IsRequired();
        builder.Property(x => x.Destino).HasMaxLength(120).IsRequired();

        builder.HasOne(x => x.Investimento)
            .WithMany(x => x.AlocacoesObjetivos)
            .HasForeignKey(x => new { x.InvestimentoId, x.UsuarioId })
            .HasPrincipalKey(x => new { x.Id, x.UsuarioId })
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(x => x.GrupoObjetivoInvestimento)
            .WithMany(x => x.AlocacoesInvestimentos)
            .HasForeignKey(x => new { x.GrupoObjetivoInvestimentoId, x.UsuarioId })
            .HasPrincipalKey(x => new { x.Id, x.UsuarioId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => new { x.InvestimentoId, x.GrupoObjetivoInvestimentoId, x.Destino })
            .IsUnique()
            .HasDatabaseName("UX_InvestimentoAlocacaoObjetivo_Investimento_Objetivo_Destino");
    }
}
