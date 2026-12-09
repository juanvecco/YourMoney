using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace YourMoney.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPluggyExpenseCategoryMappings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "tbPluggyExpenseCategoryMapping",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProviderCategoryId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ProviderDescription = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    IdCategoria = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RequiresConfirmation = table.Column<bool>(type: "bit", nullable: false),
                    UsuarioId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tbPluggyExpenseCategoryMapping", x => x.Id);
                    table.ForeignKey(
                        name: "FK_tbPluggyExpenseCategoryMapping_tbCategoria_IdCategoria",
                        column: x => x.IdCategoria,
                        principalTable: "tbCategoria",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_tbPluggyExpenseCategoryMapping_IdCategoria",
                table: "tbPluggyExpenseCategoryMapping",
                column: "IdCategoria");

            migrationBuilder.CreateIndex(
                name: "IX_tbPluggyExpenseCategoryMapping_UsuarioId",
                table: "tbPluggyExpenseCategoryMapping",
                column: "UsuarioId");

            migrationBuilder.CreateIndex(
                name: "IX_tbPluggyExpenseCategoryMapping_UsuarioId_ProviderCategoryId",
                table: "tbPluggyExpenseCategoryMapping",
                columns: new[] { "UsuarioId", "ProviderCategoryId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "tbPluggyExpenseCategoryMapping");
        }
    }
}
