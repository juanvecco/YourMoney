using Microsoft.EntityFrameworkCore;
using YourMoney.Domain.Entities;
using YourMoney.Infrastructure.Configurations;

namespace YourMoney.Infrastructure.Persistence
{
    public class AppDbContext : DbContext
    {
        public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

        public DbSet<Despesa> Despesas { get; set; }
        public DbSet<FaturaConta> FaturasConta { get; set; }
        public DbSet<Categoria> Categorias { get; set; }
        public DbSet<Receita> Receitas { get; set; }
        public DbSet<Investimento> Investimentos { get; set; }
        public DbSet<SaldoMensalCarteira> SaldosMensaisCarteira => Set<SaldoMensalCarteira>();
        public DbSet<BaseMensalReserva> BasesMensaisReserva => Set<BaseMensalReserva>();
        public DbSet<InvestimentoAlocacaoObjetivo> InvestimentoAlocacoesObjetivos { get; set; }
        public DbSet<GrupoObjetivoInvestimento> GruposObjetivoInvestimento { get; set; }
        public DbSet<AporteObjetivoInvestimento> AportesObjetivoInvestimento { get; set; }
        public DbSet<Meta> Metas { get; set; }
        public DbSet<MetaMensal> MetasMensais { get; set; }
        public DbSet<ContaFinanceira> ContaFinanceira { get; set; }
        public DbSet<Carteira> Carteiras { get; set; }
        public DbSet<DespesaRecorrente> DespesasRecorrentes { get; set; }
        public DbSet<DespesaRecorrenteOcorrencia> DespesasRecorrentesOcorrencias { get; set; }
        public DbSet<ReceitaRecorrente> ReceitasRecorrentes { get; set; }
        public DbSet<ReceitaRecorrenteOcorrencia> ReceitasRecorrentesOcorrencias { get; set; }
        public DbSet<PluggyConnection> PluggyConnections { get; set; }
        public DbSet<PluggyAccountLink> PluggyAccountLinks { get; set; }
        public DbSet<PluggyCredential> PluggyCredentials { get; set; }
        public DbSet<PluggyTransactionImport> PluggyTransactionImports { get; set; }
        public DbSet<PluggyInvestmentAssetSnapshot> PluggyInvestmentAssetSnapshots { get; set; }
        public DbSet<PluggyInvestmentAssetLink> PluggyInvestmentAssetLinks { get; set; }
        public DbSet<PluggyExpenseCategoryMapping> PluggyExpenseCategoryMappings { get; set; }
        public DbSet<RegraNegocioUsuario> RegrasNegocioUsuario { get; set; }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            modelBuilder.ApplyConfiguration(new DespesaConfiguration());
            modelBuilder.ApplyConfiguration(new FaturaContaConfiguration());
            modelBuilder.ApplyConfiguration(new CategoriaConfiguration());
            modelBuilder.ApplyConfiguration(new ReceitaConfiguration());
            modelBuilder.ApplyConfiguration(new InvestimentoConfiguration());
            modelBuilder.ApplyConfiguration(new InvestimentoAlocacaoObjetivoConfiguration());
            modelBuilder.ApplyConfiguration(new GrupoObjetivoInvestimentoConfiguration());
            modelBuilder.ApplyConfiguration(new AporteObjetivoInvestimentoConfiguration());
            modelBuilder.ApplyConfiguration(new MetaConfiguration());
            modelBuilder.ApplyConfiguration(new MetaMensalConfiguration());
            modelBuilder.ApplyConfiguration(new ContaFinanceiraConfiguration());
            modelBuilder.ApplyConfiguration(new CarteiraConfiguration());
            modelBuilder.ApplyConfiguration(new DespesaRecorrenteConfiguration());
            modelBuilder.ApplyConfiguration(new DespesaRecorrenteOcorrenciaConfiguration());
            modelBuilder.ApplyConfiguration(new ReceitaRecorrenteConfiguration());
            modelBuilder.ApplyConfiguration(new ReceitaRecorrenteOcorrenciaConfiguration());
            modelBuilder.ApplyConfiguration(new PluggyConnectionConfiguration());
            modelBuilder.ApplyConfiguration(new PluggyAccountLinkConfiguration());
            modelBuilder.ApplyConfiguration(new PluggyCredentialConfiguration());
            modelBuilder.ApplyConfiguration(new PluggyTransactionImportConfiguration());
            modelBuilder.ApplyConfiguration(new PluggyInvestmentAssetSnapshotConfiguration());
            modelBuilder.ApplyConfiguration(new PluggyInvestmentAssetLinkConfiguration());
            modelBuilder.ApplyConfiguration(new PluggyExpenseCategoryMappingConfiguration());
            modelBuilder.ApplyConfiguration(new RegraNegocioUsuarioConfiguration());
            modelBuilder.Entity<SaldoMensalCarteira>(b =>
            {
                b.ToTable("tbSaldoMensalCarteira");
                b.HasKey(x => new { x.UsuarioId, x.Mes }).IsClustered(false);
                b.Property(x => x.UsuarioId).HasMaxLength(450);
                b.Property(x => x.Total).HasColumnType("decimal(18,2)");
            });
            modelBuilder.Entity<BaseMensalReserva>(b =>
            {
                b.ToTable("tbBaseMensalReserva");
                b.HasKey(x => new { x.UsuarioId, x.ObjetivoId, x.Destino }).IsClustered(false);
                b.Property(x => x.UsuarioId).HasMaxLength(450);
                b.Property(x => x.Destino).HasMaxLength(120);
                b.Property(x => x.Valor).HasColumnType("decimal(18,2)");
                b.HasOne<GrupoObjetivoInvestimento>().WithMany()
                    .HasForeignKey(x => new { x.ObjetivoId, x.UsuarioId })
                    .HasPrincipalKey(x => new { x.Id, x.UsuarioId }).OnDelete(DeleteBehavior.Cascade);
            });

            foreach (var entityType in modelBuilder.Model.GetEntityTypes())
            {
                foreach (var property in entityType.GetProperties())
                {
                    if ((property.ClrType == typeof(decimal) || property.ClrType == typeof(decimal?))
                        && property.GetColumnType() == null)
                    {
                        property.SetColumnType("decimal(18,2)");
                    }
                }
            }

            foreach (var entityType in modelBuilder.Model.GetEntityTypes()
                .Where(e => typeof(BaseEntity).IsAssignableFrom(e.ClrType)))
            {
                modelBuilder.Entity(entityType.ClrType)
                    .Property<string>(nameof(BaseEntity.UsuarioId))
                    .HasMaxLength(450)
                    .IsRequired();

                modelBuilder.Entity(entityType.ClrType)
                    .HasIndex(nameof(BaseEntity.UsuarioId));
            }

            if (Database.ProviderName == "Npgsql.EntityFrameworkCore.PostgreSQL")
            {
                // Keep SQL Server migrations intact; adapt only the PostgreSQL model.
                foreach (var entityType in modelBuilder.Model.GetEntityTypes())
                {
                    foreach (var constraint in entityType.GetCheckConstraints().ToList())
                    {
                        modelBuilder.Entity(entityType.ClrType).ToTable(
                            entityType.GetTableName(),
                            table => table.HasCheckConstraint(
                                constraint.Name,
                                PostgreSqlExpression(constraint.Sql)));
                    }

                    foreach (var index in entityType.GetIndexes())
                    {
                        if (index.GetFilter() is { } filter)
                            index.SetFilter(PostgreSqlExpression(filter));
                    }

                    foreach (var property in entityType.GetProperties())
                    {
                        if ((property.ClrType == typeof(DateTime) || property.ClrType == typeof(DateTime?))
                            && property.GetColumnType() == null)
                        {
                            property.SetColumnType("timestamp without time zone");
                        }
                    }
                }

                modelBuilder.Entity<GrupoObjetivoInvestimento>()
                    .Property(group => group.Versao)
                    .HasColumnType("bytea")
                    .HasDefaultValueSql("decode(replace(gen_random_uuid()::text, '-', ''), 'hex')");
            }
        }

        private static string PostgreSqlExpression(string sql)
        {
            var translated = System.Text.RegularExpressions.Regex.Replace(
                sql,
                @"\[([^\]]+)\]",
                match => $"\"{match.Groups[1].Value.Replace("\"", "\"\"")}\"");
            return translated.Replace("N'", "'")
                .Replace("\"Principal\" = 1", "\"Principal\" = TRUE");
        }
    }
}
