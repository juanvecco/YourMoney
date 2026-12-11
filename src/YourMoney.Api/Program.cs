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
    const string predecessor = "20261207211702_AddRevenueCategoryReferences";

    await using var migrationScope = app.Services.CreateAsyncScope();
    var financeDb = migrationScope.ServiceProvider.GetRequiredService<AppDbContext>();
    var appliedMigrations = (await financeDb.Database.GetAppliedMigrationsAsync()).ToArray();
    var pendingMigrations = await financeDb.Database.GetPendingMigrationsAsync();

    if (pendingMigrations.Contains(migration, StringComparer.Ordinal))
    {
        if (!string.Equals(appliedMigrations.LastOrDefault(), predecessor, StringComparison.Ordinal))
            throw new InvalidOperationException($"A migration de alocações exige que {predecessor} seja a última migration aplicada.");

        await financeDb.Database.MigrateAsync(migration);
        app.Logger.LogInformation("Applied database migration {MigrationId}", migration);
    }
}

if (app.Environment.IsDevelopment())
{
    app.UseSwaggerConfiguration();
}

app.UseApiConfiguration(app.Environment);

app.Run();
