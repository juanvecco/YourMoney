using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace YourMoney.Infrastructure.Migrations.ApplicationDb
{
    /// <inheritdoc />
    public partial class AddAsaasOpenCheckoutSlot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "OpenUserId",
                table: "CobrancasAssinatura",
                type: "nvarchar(450)",
                maxLength: 450,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_CobrancasAssinatura_OpenUserId",
                table: "CobrancasAssinatura",
                column: "OpenUserId",
                unique: true,
                filter: "[OpenUserId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_CobrancasAssinatura_OpenUserId",
                table: "CobrancasAssinatura");

            migrationBuilder.DropColumn(
                name: "OpenUserId",
                table: "CobrancasAssinatura");
        }
    }
}
