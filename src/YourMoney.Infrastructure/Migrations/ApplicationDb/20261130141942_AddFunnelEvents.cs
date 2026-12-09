using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace YourMoney.Infrastructure.Migrations.ApplicationDb
{
    /// <inheritdoc />
    public partial class AddFunnelEvents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "FunnelEvents",
                columns: table => new
                {
                    Id = table.Column<Guid>(nullable: false),
                    VisitorId = table.Column<Guid>(nullable: false),
                    FlowId = table.Column<Guid>(nullable: true),
                    AccountId = table.Column<string>(maxLength: 450, nullable: true),
                    Type = table.Column<string>(maxLength: 40, nullable: false),
                    Step = table.Column<string>(maxLength: 32, nullable: true),
                    Method = table.Column<string>(maxLength: 12, nullable: true),
                    Variant = table.Column<string>(maxLength: 24, nullable: true),
                    OccurredAtUtc = table.Column<DateTime>(nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FunnelEvents", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_FunnelEvents_AccountId_OccurredAtUtc",
                table: "FunnelEvents",
                columns: new[] { "AccountId", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_FunnelEvents_OccurredAtUtc",
                table: "FunnelEvents",
                column: "OccurredAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_FunnelEvents_VisitorId_OccurredAtUtc",
                table: "FunnelEvents",
                columns: new[] { "VisitorId", "OccurredAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "FunnelEvents");
        }
    }
}
