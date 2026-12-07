using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace YourMoney.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddRevenueCategoryReferences : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "IdCategoria",
                table: "tbReceitaRecorrente",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "IdCategoria",
                table: "tbReceita",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ReceitaRecorrente_IdCategoria",
                table: "tbReceitaRecorrente",
                column: "IdCategoria");

            migrationBuilder.CreateIndex(
                name: "IX_Receita_IdCategoria",
                table: "tbReceita",
                column: "IdCategoria");

            migrationBuilder.AddForeignKey(
                name: "FK_tbReceita_tbCategoria_IdCategoria",
                table: "tbReceita",
                column: "IdCategoria",
                principalTable: "tbCategoria",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_tbReceitaRecorrente_tbCategoria_IdCategoria",
                table: "tbReceitaRecorrente",
                column: "IdCategoria",
                principalTable: "tbCategoria",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_tbReceita_tbCategoria_IdCategoria",
                table: "tbReceita");

            migrationBuilder.DropForeignKey(
                name: "FK_tbReceitaRecorrente_tbCategoria_IdCategoria",
                table: "tbReceitaRecorrente");

            migrationBuilder.DropIndex(
                name: "IX_ReceitaRecorrente_IdCategoria",
                table: "tbReceitaRecorrente");

            migrationBuilder.DropIndex(
                name: "IX_Receita_IdCategoria",
                table: "tbReceita");

            migrationBuilder.DropColumn(
                name: "IdCategoria",
                table: "tbReceitaRecorrente");

            migrationBuilder.DropColumn(
                name: "IdCategoria",
                table: "tbReceita");
        }
    }
}
