using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace YourMoney.Infrastructure.Migrations.ApplicationDb
{
    /// <inheritdoc />
    public partial class EnforceUniqueAsaasProviderIds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_CobrancasAssinatura_AsaasCheckoutId",
                table: "CobrancasAssinatura");

            migrationBuilder.DropIndex(
                name: "IX_CobrancasAssinatura_AsaasSubscriptionId",
                table: "CobrancasAssinatura");

            migrationBuilder.CreateIndex(
                name: "IX_CobrancasAssinatura_AsaasCheckoutId",
                table: "CobrancasAssinatura",
                column: "AsaasCheckoutId",
                unique: true,
                filter: "[AsaasCheckoutId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CobrancasAssinatura_AsaasSubscriptionId",
                table: "CobrancasAssinatura",
                column: "AsaasSubscriptionId",
                unique: true,
                filter: "[AsaasSubscriptionId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_CobrancasAssinatura_AsaasCheckoutId",
                table: "CobrancasAssinatura");

            migrationBuilder.DropIndex(
                name: "IX_CobrancasAssinatura_AsaasSubscriptionId",
                table: "CobrancasAssinatura");

            migrationBuilder.CreateIndex(
                name: "IX_CobrancasAssinatura_AsaasCheckoutId",
                table: "CobrancasAssinatura",
                column: "AsaasCheckoutId");

            migrationBuilder.CreateIndex(
                name: "IX_CobrancasAssinatura_AsaasSubscriptionId",
                table: "CobrancasAssinatura",
                column: "AsaasSubscriptionId");
        }
    }
}
