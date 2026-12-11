using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace YourMoney.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddInvestmentAllocationDestination : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            var postgres = ActiveProvider.Contains("Npgsql", StringComparison.Ordinal);
            migrationBuilder.DropIndex(
                name: "UX_InvestimentoAlocacaoObjetivo_Investimento_Objetivo",
                table: "tbInvestimentoAlocacaoObjetivo");

            migrationBuilder.AddColumn<string>(
                name: "Destino",
                table: "tbInvestimentoAlocacaoObjetivo",
                type: postgres ? "character varying(120)" : "nvarchar(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.Sql(postgres
                ? "UPDATE \"tbInvestimentoAlocacaoObjetivo\" SET \"Destino\" = 'Destino não informado' WHERE \"Destino\" IS NULL;"
                : "UPDATE [tbInvestimentoAlocacaoObjetivo] SET [Destino] = N'Destino não informado' WHERE [Destino] IS NULL;");

            migrationBuilder.AlterColumn<string>(
                name: "Destino",
                table: "tbInvestimentoAlocacaoObjetivo",
                type: postgres ? "character varying(120)" : "nvarchar(120)",
                maxLength: 120,
                nullable: false,
                oldClrType: typeof(string),
                oldType: postgres ? "character varying(120)" : "nvarchar(120)",
                oldMaxLength: 120,
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "UX_InvestimentoAlocacaoObjetivo_Investimento_Objetivo_Destino",
                table: "tbInvestimentoAlocacaoObjetivo",
                columns: new[] { "InvestimentoId", "GrupoObjetivoInvestimentoId", "Destino" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UX_InvestimentoAlocacaoObjetivo_Investimento_Objetivo_Destino",
                table: "tbInvestimentoAlocacaoObjetivo");

            migrationBuilder.DropColumn(
                name: "Destino",
                table: "tbInvestimentoAlocacaoObjetivo");

            migrationBuilder.CreateIndex(
                name: "UX_InvestimentoAlocacaoObjetivo_Investimento_Objetivo",
                table: "tbInvestimentoAlocacaoObjetivo",
                columns: new[] { "InvestimentoId", "GrupoObjetivoInvestimentoId" },
                unique: true);
        }
    }
}
