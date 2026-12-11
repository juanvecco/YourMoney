using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace YourMoney.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddInvestmentObjectiveAllocations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            var postgres = ActiveProvider.Contains("Npgsql", StringComparison.Ordinal);
            var guidType = postgres ? "uuid" : "uniqueidentifier";
            var decimalType = postgres ? "numeric(18,2)" : "decimal(18,2)";
            var userIdType = postgres ? "character varying(450)" : "nvarchar(450)";
            migrationBuilder.CreateTable(
                name: "tbInvestimentoAlocacaoObjetivo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: guidType, nullable: false),
                    InvestimentoId = table.Column<Guid>(type: guidType, nullable: false),
                    GrupoObjetivoInvestimentoId = table.Column<Guid>(type: guidType, nullable: false),
                    ValorAlocado = table.Column<decimal>(type: decimalType, nullable: false),
                    UsuarioId = table.Column<string>(type: userIdType, maxLength: 450, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tbInvestimentoAlocacaoObjetivo", x => x.Id);
                    table.CheckConstraint("CK_InvestimentoAlocacaoObjetivo_ValorAlocado",
                        postgres ? "\"ValorAlocado\" > 0" : "[ValorAlocado] > 0");
                    table.ForeignKey(
                        name: "FK_tbInvestimentoAlocacaoObjetivo_tbInvestimentoGrupoObjetivo_GrupoObjetivoInvestimentoId_UsuarioId",
                        columns: x => new { x.GrupoObjetivoInvestimentoId, x.UsuarioId },
                        principalTable: "tbInvestimentoGrupoObjetivo",
                        principalColumns: new[] { "Id", "UsuarioId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_tbInvestimentoAlocacaoObjetivo_tbInvestimento_InvestimentoId_UsuarioId",
                        columns: x => new { x.InvestimentoId, x.UsuarioId },
                        principalTable: "tbInvestimento",
                        principalColumns: new[] { "Id", "UsuarioId" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_tbInvestimentoAlocacaoObjetivo_GrupoObjetivoInvestimentoId_UsuarioId",
                table: "tbInvestimentoAlocacaoObjetivo",
                columns: new[] { "GrupoObjetivoInvestimentoId", "UsuarioId" });

            migrationBuilder.CreateIndex(
                name: "IX_tbInvestimentoAlocacaoObjetivo_InvestimentoId_UsuarioId",
                table: "tbInvestimentoAlocacaoObjetivo",
                columns: new[] { "InvestimentoId", "UsuarioId" });

            migrationBuilder.CreateIndex(
                name: "IX_tbInvestimentoAlocacaoObjetivo_UsuarioId",
                table: "tbInvestimentoAlocacaoObjetivo",
                column: "UsuarioId");

            migrationBuilder.CreateIndex(
                name: "UX_InvestimentoAlocacaoObjetivo_Investimento_Objetivo",
                table: "tbInvestimentoAlocacaoObjetivo",
                columns: new[] { "InvestimentoId", "GrupoObjetivoInvestimentoId" },
                unique: true);

            migrationBuilder.Sql(postgres
                ? """
                    INSERT INTO "tbInvestimentoAlocacaoObjetivo"
                        ("Id", "InvestimentoId", "GrupoObjetivoInvestimentoId", "UsuarioId", "ValorAlocado")
                    SELECT gen_random_uuid(), "Id", "GrupoObjetivoInvestimentoId", "UsuarioId", "ValorAtual"
                    FROM "tbInvestimento"
                    WHERE "GrupoObjetivoInvestimentoId" IS NOT NULL;
                    """
                : """
                    INSERT INTO [tbInvestimentoAlocacaoObjetivo]
                        ([Id], [InvestimentoId], [GrupoObjetivoInvestimentoId], [UsuarioId], [ValorAlocado])
                    SELECT NEWID(), [Id], [GrupoObjetivoInvestimentoId], [UsuarioId], [ValorAtual]
                    FROM [tbInvestimento]
                    WHERE [GrupoObjetivoInvestimentoId] IS NOT NULL;
                    """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "tbInvestimentoAlocacaoObjetivo");
        }
    }
}
