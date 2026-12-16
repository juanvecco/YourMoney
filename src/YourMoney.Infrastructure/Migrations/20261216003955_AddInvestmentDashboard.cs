using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace YourMoney.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddInvestmentDashboard : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            var postgres = ActiveProvider == "Npgsql.EntityFrameworkCore.PostgreSQL";
            var userType = postgres ? "character varying(450)" : "nvarchar(450)";
            migrationBuilder.CreateTable(
                name: "tbBaseMensalReserva",
                columns: table => new
                {
                    UsuarioId = table.Column<string>(type: userType, maxLength: 450, nullable: false),
                    ObjetivoId = table.Column<Guid>(type: postgres ? "uuid" : "uniqueidentifier", nullable: false),
                    Destino = table.Column<string>(type: postgres ? "character varying(120)" : "nvarchar(120)", maxLength: 120, nullable: false),
                    Valor = table.Column<decimal>(type: "decimal(18,2)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tbBaseMensalReserva", x => new { x.UsuarioId, x.ObjetivoId, x.Destino })
                        .Annotation("SqlServer:Clustered", false);
                    table.ForeignKey(
                        name: "FK_tbBaseMensalReserva_tbInvestimentoGrupoObjetivo_ObjetivoId_UsuarioId",
                        columns: x => new { x.ObjetivoId, x.UsuarioId },
                        principalTable: "tbInvestimentoGrupoObjetivo",
                        principalColumns: new[] { "Id", "UsuarioId" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "tbSaldoMensalCarteira",
                columns: table => new
                {
                    UsuarioId = table.Column<string>(type: userType, maxLength: 450, nullable: false),
                    Mes = table.Column<DateOnly>(type: "date", nullable: false),
                    Total = table.Column<decimal>(type: "decimal(18,2)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tbSaldoMensalCarteira", x => new { x.UsuarioId, x.Mes })
                        .Annotation("SqlServer:Clustered", false);
                });

            migrationBuilder.CreateIndex(
                name: "IX_tbBaseMensalReserva_ObjetivoId_UsuarioId",
                table: "tbBaseMensalReserva",
                columns: new[] { "ObjetivoId", "UsuarioId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "tbBaseMensalReserva");

            migrationBuilder.DropTable(
                name: "tbSaldoMensalCarteira");
        }
    }
}
