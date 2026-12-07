# PostgreSQL migration trial

This trial copies a SQL Server backup into a separate SQL Server database, then
uses pgloader to create and populate a PostgreSQL database. The active SQL
Server database is never a migration target.

1. Take and verify a `COPY_ONLY` SQL Server backup. Restore it under a new name.
2. Create an empty PostgreSQL database. Put the SQL Server and PostgreSQL
   credentials in a pgloader command file **outside the repository**.
3. Run pgloader with `WITH quote identifiers` and
   `ALTER SCHEMA 'dbo' RENAME TO 'public'`. Keep original table and column case:
   EF Core queries use quoted names.
4. Run [`after-pgloader.sql`](after-pgloader.sql) on the PostgreSQL database.
   It preserves .NET `DateTime` and `DateTimeOffset` mappings and converts the
   SQL Server `rowversion` to a PostgreSQL concurrency token and creates the
   persistent ASP.NET Data Protection key table.
5. Compare all source table counts, exact financial sums and all tables with
   `UsuarioId` against existing Identity users:

   ```powershell
   ./tools/postgres/verify-migration.ps1 -ManifestPath '<verified-backup-manifest.json>' -DockerContainer yourmoney-postgres-test
   ```

   The script exits with code 1 on any divergence. It requires a manifest whose
   `BackupSqlVerify` is `Passed` and whose `HostCopyHashMatches` is true. For a
   remote PostgreSQL target, install `psql`, set `PGHOST`, `PGPORT`, `PGDATABASE`,
   `PGUSER`, `PGPASSWORD`, and `PGSSLMODE=require` outside the repository, then
   run the same script without `-DockerContainer`.
6. Test reads through `AppDbContext` and `ApplicationDbContext`, then create one
   expense and one revenue inside transactions that are rolled back. Verify the
   destination counts are unchanged afterward. Never perform this step against
   the original financial database.

For local application testing, set `DATABASE_PROVIDER=PostgreSQL` and
`DATABASE_CONNECTION_STRING` to the PostgreSQL connection string. Both the app
context and the Identity context use this setting. Without it, the application
continues to use its SQL Server configuration.

The existing EF migrations are SQL Server specific and must not be applied to
PostgreSQL. The imported schema is the pilot baseline; future schema changes
need a separately reviewed PostgreSQL migration set before application. Never
run `database update` or `EnsureCreated` against this imported database.

For the business rules feature, review `add-business-rules.sql` and apply it to
the PostgreSQL pilot before deploying the API that reads `tbRegraNegocioUsuario`.
The script only creates the new choices table and indexes; it does not edit
financial transactions or existing accounts.

For bill reconciliation, review `add-bill-reconciliation.sql` and apply it before
deploying the API that reads `tbFaturaConta` and `tbDespesa.Conferida`. It adds
only the bill table and the review flag with a false default for existing expenses.

For persisted expense reference months, review `add-expense-reference-month.sql`
and apply it to PostgreSQL after a verified backup and before deploying the API
that reads `tbDespesa.MesReferencia`. It backfills existing rows from `Data` and
adds the user/month index. Do not run the SQL Server EF migration against Neon.

For links between Pluggy accounts and manual accounts, apply
`add-pluggy-account-links.sql` to PostgreSQL before deploying the API that reads
`tbPluggyAccountLink`. The script adds the mapping table and account ownership
constraint; it does not change existing transactions.

For Asaas recurring billing, apply `add-asaas-billing.sql` after a verified
backup and before enabling a complete billing configuration. While billing is
disabled or incomplete, the API returns an unavailable state without querying
the billing tables. Keep checkout disabled until the commercial price, sandbox
flow, callback URLs, and server-side Asaas credentials have been reviewed. Do
not apply the SQL Server EF migration to PostgreSQL.

Pluggy credentials encrypted with the Windows DPAPI key ring cannot be decrypted
by a new Linux key ring. Re-enter them through the existing authenticated UI
after publication. The original notebook and its key ring must remain available
until that re-entry is complete.

See [DEPLOYMENT.md](DEPLOYMENT.md) for the external hosting procedure.

For custom expense and revenue categories, review `add-category-movement-type-and-icon.sql`
and apply it after a verified backup, before deploying the category API. It adds
an explicit movement type and a preset icon key; existing categories receive
the compatible defaults Despesa and Outros. Do not apply the SQL Server EF
migration or run `database update` against PostgreSQL.

After the category type/icon change, apply `add-revenue-category-references.sql`
after another verified backup and before deploying the API that saves optional
categories on revenues and recurring revenues. It adds nullable foreign keys
with `ON DELETE SET NULL`; all existing financial records remain uncategorized.
