using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace YourMoney.Infrastructure.Migrations.ApplicationDb
{
    /// <inheritdoc />
    public partial class AddAsaasBilling : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AsaasWebhookEvents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProviderEventId = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    EventType = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    CheckoutId = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    SubscriptionId = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    PaymentId = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    CustomerId = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    ExternalReference = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    ProviderStatus = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    ProviderDueDate = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true),
                    PaymentUrl = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    ReceivedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ProcessedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AsaasWebhookEvents", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CobrancasAssinatura",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    ExternalReference = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    AsaasCheckoutId = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    AsaasCustomerId = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    AsaasSubscriptionId = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    PaymentStatus = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    PaymentMethod = table.Column<string>(type: "nvarchar(24)", maxLength: 24, nullable: false),
                    Value = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Currency = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    Cycle = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    NextDueAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    AsaasPaymentId = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    PaymentUrl = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    PaymentDueAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CancelRequestedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CobrancasAssinatura", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AsaasWebhookEvents_CustomerId_ProcessedAtUtc",
                table: "AsaasWebhookEvents",
                columns: new[] { "CustomerId", "ProcessedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AsaasWebhookEvents_ProviderEventId",
                table: "AsaasWebhookEvents",
                column: "ProviderEventId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CobrancasAssinatura_AsaasCheckoutId",
                table: "CobrancasAssinatura",
                column: "AsaasCheckoutId");

            migrationBuilder.CreateIndex(
                name: "IX_CobrancasAssinatura_AsaasSubscriptionId",
                table: "CobrancasAssinatura",
                column: "AsaasSubscriptionId");

            migrationBuilder.CreateIndex(
                name: "IX_CobrancasAssinatura_ExternalReference",
                table: "CobrancasAssinatura",
                column: "ExternalReference",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CobrancasAssinatura_UserId_CreatedAtUtc",
                table: "CobrancasAssinatura",
                columns: new[] { "UserId", "CreatedAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AsaasWebhookEvents");

            migrationBuilder.DropTable(
                name: "CobrancasAssinatura");
        }
    }
}
