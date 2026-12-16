using YourMoney.Api.Configuration;

using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using System.Security.Cryptography.X509Certificates;
using YourMoney.Infrastructure.Data;
using YourMoney.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);
DeploymentConfig.Validate(builder.Configuration, builder.Environment);

if (int.TryParse(builder.Configuration["PORT"], out var port))
    builder.WebHost.UseUrls($"http://0.0.0.0:{port}");

var dataProtection = builder.Services
    .AddDataProtection()
    .SetApplicationName("YourMoney");

if (!builder.Environment.IsDevelopment())
{
    var certificateBase64 = builder.Configuration["DATA_PROTECTION_CERTIFICATE_BASE64"];
    var certificate = string.IsNullOrWhiteSpace(certificateBase64)
        ? X509CertificateLoader.LoadPkcs12FromFile(
            builder.Configuration["DATA_PROTECTION_CERTIFICATE_PATH"]!,
            builder.Configuration["DATA_PROTECTION_CERTIFICATE_PASSWORD"])
        : X509CertificateLoader.LoadPkcs12(
            Convert.FromBase64String(certificateBase64),
            builder.Configuration["DATA_PROTECTION_CERTIFICATE_PASSWORD"]);
    dataProtection.PersistKeysToDbContext<ApplicationDbContext>()
        .ProtectKeysWithCertificate(certificate);
}
else
{
    var configuredKeyPath = builder.Configuration["DATA_PROTECTION_KEYS_PATH"]
        ?? builder.Configuration["DataProtection:KeysPath"];
    var keyPath = string.IsNullOrWhiteSpace(configuredKeyPath)
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YourMoney", "DataProtection-Keys")
        : Path.GetFullPath(configuredKeyPath);
    Directory.CreateDirectory(keyPath);
    if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        File.SetUnixFileMode(keyPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keyPath));
    if (OperatingSystem.IsWindows())
        dataProtection.ProtectKeysWithDpapi();
}

builder.Services
    .AddIdentityConfiguration(builder.Configuration)
    .AddDatabaseConfiguration(builder.Configuration)
    .AddDependencyInjectionConfiguration()
    .AddApiConfiguration(builder.Configuration)
    .AddEndpointsApiExplorer()
    .AddSwaggerConfiguration();

var app = builder.Build();

if (string.Equals(app.Configuration["APPLY_INVESTMENT_OBJECTIVE_ALLOCATIONS_MIGRATION"], "true", StringComparison.OrdinalIgnoreCase))
{
    const string migration = "20261211140632_AddInvestmentObjectiveAllocations";
    await using var migrationScope = app.Services.CreateAsyncScope();
    var financeDb = migrationScope.ServiceProvider.GetRequiredService<AppDbContext>();
    var pendingMigrations = (await financeDb.Database.GetPendingMigrationsAsync()).ToArray();

    if (pendingMigrations.Contains(migration, StringComparer.Ordinal))
    {
        var migrationsBeforeTarget = pendingMigrations
            .TakeWhile(id => !string.Equals(id, migration, StringComparison.Ordinal))
            .ToArray();

        if (string.Equals(financeDb.Database.ProviderName, "Npgsql.EntityFrameworkCore.PostgreSQL", StringComparison.Ordinal))
        {
            await using var transaction = await financeDb.Database.BeginTransactionAsync();
            await financeDb.Database.ExecuteSqlRawAsync("""
                CREATE TABLE IF NOT EXISTS "tbInvestimentoAlocacaoObjetivo" (
                    "Id" uuid NOT NULL,
                    "InvestimentoId" uuid NOT NULL,
                    "GrupoObjetivoInvestimentoId" uuid NOT NULL,
                    "ValorAlocado" numeric(18,2) NOT NULL,
                    "UsuarioId" character varying(450) NOT NULL,
                    CONSTRAINT "PK_tbInvestimentoAlocacaoObjetivo" PRIMARY KEY ("Id"),
                    CONSTRAINT "CK_InvestimentoAlocacaoObjetivo_ValorAlocado" CHECK ("ValorAlocado" > 0),
                    CONSTRAINT "FK_tbInvestimentoAlocacaoObjetivo_tbInvestimento_InvestimentoId_UsuarioId"
                        FOREIGN KEY ("InvestimentoId", "UsuarioId")
                        REFERENCES "tbInvestimento" ("Id", "UsuarioId") ON DELETE CASCADE,
                    CONSTRAINT "FK_tbInvestimentoAlocacaoObjetivo_tbInvestimentoGrupoObjetivo_GrupoObjetivoInvestimentoId_UsuarioId"
                        FOREIGN KEY ("GrupoObjetivoInvestimentoId", "UsuarioId")
                        REFERENCES "tbInvestimentoGrupoObjetivo" ("Id", "UsuarioId") ON DELETE RESTRICT
                );
                """);
            await financeDb.Database.ExecuteSqlRawAsync("""
                CREATE INDEX IF NOT EXISTS "IX_tbInvestimentoAlocacaoObjetivo_GrupoObjetivoInvestimentoId_UsuarioId"
                    ON "tbInvestimentoAlocacaoObjetivo" ("GrupoObjetivoInvestimentoId", "UsuarioId");
                """);
            await financeDb.Database.ExecuteSqlRawAsync("""
                CREATE INDEX IF NOT EXISTS "IX_tbInvestimentoAlocacaoObjetivo_InvestimentoId_UsuarioId"
                    ON "tbInvestimentoAlocacaoObjetivo" ("InvestimentoId", "UsuarioId");
                """);
            await financeDb.Database.ExecuteSqlRawAsync("""
                CREATE INDEX IF NOT EXISTS "IX_tbInvestimentoAlocacaoObjetivo_UsuarioId"
                    ON "tbInvestimentoAlocacaoObjetivo" ("UsuarioId");
                """);
            await financeDb.Database.ExecuteSqlRawAsync("""
                CREATE UNIQUE INDEX IF NOT EXISTS "UX_InvestimentoAlocacaoObjetivo_Investimento_Objetivo"
                    ON "tbInvestimentoAlocacaoObjetivo" ("InvestimentoId", "GrupoObjetivoInvestimentoId");
                """);
            await financeDb.Database.ExecuteSqlRawAsync("""
                INSERT INTO "tbInvestimentoAlocacaoObjetivo"
                    ("Id", "InvestimentoId", "GrupoObjetivoInvestimentoId", "UsuarioId", "ValorAlocado")
                SELECT gen_random_uuid(), i."Id", i."GrupoObjetivoInvestimentoId", i."UsuarioId", i."ValorAtual"
                FROM "tbInvestimento" i
                WHERE i."GrupoObjetivoInvestimentoId" IS NOT NULL
                  AND NOT EXISTS (
                    SELECT 1 FROM "tbInvestimentoAlocacaoObjetivo" a
                    WHERE a."InvestimentoId" = i."Id"
                      AND a."GrupoObjetivoInvestimentoId" = i."GrupoObjetivoInvestimentoId"
                  );
                """);
            await financeDb.Database.ExecuteSqlRawAsync("""
                INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
                VALUES ('20261211140632_AddInvestmentObjectiveAllocations', '10.0.14')
                ON CONFLICT ("MigrationId") DO NOTHING;
                """);
            await transaction.CommitAsync();
            if (migrationsBeforeTarget.Length > 0)
                app.Logger.LogWarning("Applied {MigrationId} directly for PostgreSQL; earlier pending migrations remain: {PendingMigrations}", migration, string.Join(", ", migrationsBeforeTarget));
        }
        else
        {
            if (migrationsBeforeTarget.Length > 0)
                throw new InvalidOperationException($"A migration de alocações não foi executada porque há migrations anteriores pendentes: {string.Join(", ", migrationsBeforeTarget)}.");

            await financeDb.Database.MigrateAsync(migration);
        }

        app.Logger.LogInformation("Applied database migration {MigrationId}", migration);
    }
}

if (string.Equals(app.Configuration["APPLY_INVESTMENT_ALLOCATION_DESTINATION_MIGRATION"], "true", StringComparison.OrdinalIgnoreCase))
{
    const string migration = "20261211193206_AddInvestmentAllocationDestination";
    const string allocationsMigration = "20261211140632_AddInvestmentObjectiveAllocations";
    await using var migrationScope = app.Services.CreateAsyncScope();
    var financeDb = migrationScope.ServiceProvider.GetRequiredService<AppDbContext>();
    var pendingMigrations = (await financeDb.Database.GetPendingMigrationsAsync()).ToArray();

    if (pendingMigrations.Contains(migration, StringComparer.Ordinal))
    {
        if (pendingMigrations.Contains(allocationsMigration, StringComparer.Ordinal))
            throw new InvalidOperationException($"A migração {allocationsMigration} precisa ser aplicada antes de {migration}.");

        if (string.Equals(financeDb.Database.ProviderName, "Npgsql.EntityFrameworkCore.PostgreSQL", StringComparison.Ordinal))
        {
            await using var transaction = await financeDb.Database.BeginTransactionAsync();
            await financeDb.Database.ExecuteSqlRawAsync("""
                ALTER TABLE "tbInvestimentoAlocacaoObjetivo"
                    ADD COLUMN IF NOT EXISTS "Destino" character varying(120);
                """);
            await financeDb.Database.ExecuteSqlRawAsync("""
                UPDATE "tbInvestimentoAlocacaoObjetivo"
                SET "Destino" = 'Destino não informado'
                WHERE "Destino" IS NULL OR btrim("Destino") = '';
                """);
            await financeDb.Database.ExecuteSqlRawAsync("""
                ALTER TABLE "tbInvestimentoAlocacaoObjetivo"
                    ALTER COLUMN "Destino" SET NOT NULL;
                """);
            await financeDb.Database.ExecuteSqlRawAsync("""
                DROP INDEX IF EXISTS "UX_InvestimentoAlocacaoObjetivo_Investimento_Objetivo";
                """);
            await financeDb.Database.ExecuteSqlRawAsync("""
                CREATE UNIQUE INDEX IF NOT EXISTS "UX_InvestimentoAlocacaoObjetivo_Investimento_Objetivo_Destino"
                    ON "tbInvestimentoAlocacaoObjetivo" ("InvestimentoId", "GrupoObjetivoInvestimentoId", "Destino");
                """);
            await financeDb.Database.ExecuteSqlRawAsync("""
                INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
                VALUES ('20261211193206_AddInvestmentAllocationDestination', '10.0.14')
                ON CONFLICT ("MigrationId") DO NOTHING;
                """);
            await transaction.CommitAsync();
            app.Logger.LogInformation("Applied database migration {MigrationId} directly for PostgreSQL", migration);
        }
        else
        {
            await financeDb.Database.MigrateAsync(migration);
            app.Logger.LogInformation("Applied database migration {MigrationId}", migration);
        }
    }
}

var piloto = app.Configuration["RENDER_EXTERNAL_HOSTNAME"] == "yourmoney-piloto.onrender.com";
if (app.Configuration.GetValue<bool?>("APPLY_INVESTMENT_DASHBOARD_MIGRATION") ?? piloto)
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    const string previous = "20261211193206_AddInvestmentAllocationDestination";
    const string target = "20261216003955_AddInvestmentDashboard";
    var applied = (await db.Database.GetAppliedMigrationsAsync()).ToHashSet();
    if (!applied.Contains(target))
    {
        if (!applied.Contains(previous)) throw new InvalidOperationException($"Migração necessária: {previous}");
        // O piloto tem migrações legadas pendentes. Aplique apenas as duas tabelas do painel.
        if (db.Database.IsNpgsql())
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TABLE "tbBaseMensalReserva" (
                    "UsuarioId" character varying(450) NOT NULL,
                    "ObjetivoId" uuid NOT NULL,
                    "Destino" character varying(120) NOT NULL,
                    "Valor" decimal(18,2) NOT NULL,
                    CONSTRAINT "PK_tbBaseMensalReserva" PRIMARY KEY ("UsuarioId", "ObjetivoId", "Destino"),
                    CONSTRAINT "FK_tbBaseMensalReserva_tbInvestimentoGrupoObjetivo_ObjetivoId_UsuarioId"
                        FOREIGN KEY ("ObjetivoId", "UsuarioId")
                        REFERENCES "tbInvestimentoGrupoObjetivo" ("Id", "UsuarioId") ON DELETE CASCADE
                );
                CREATE INDEX "IX_tbBaseMensalReserva_ObjetivoId_UsuarioId"
                    ON "tbBaseMensalReserva" ("ObjetivoId", "UsuarioId");
                CREATE TABLE "tbSaldoMensalCarteira" (
                    "UsuarioId" character varying(450) NOT NULL,
                    "Mes" date NOT NULL,
                    "Total" decimal(18,2) NOT NULL,
                    CONSTRAINT "PK_tbSaldoMensalCarteira" PRIMARY KEY ("UsuarioId", "Mes")
                );
                INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
                VALUES ('20261216003955_AddInvestmentDashboard', '10.0.14');
                """);
            await transaction.CommitAsync();
        }
        else await db.Database.MigrateAsync(target);
        app.Logger.LogInformation("Applied database migration {MigrationId}", target);
    }
}

if (app.Environment.IsDevelopment())
{
    app.UseSwaggerConfiguration();
}

app.UseApiConfiguration(app.Environment);

app.Run();
