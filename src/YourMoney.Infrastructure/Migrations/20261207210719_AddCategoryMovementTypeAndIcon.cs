using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace YourMoney.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddCategoryMovementTypeAndIcon : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Icone",
                table: "tbCategoria",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "outros");

            migrationBuilder.AddColumn<int>(
                name: "TipoMovimentacao",
                table: "tbCategoria",
                type: "int",
                nullable: false,
                defaultValue: 1);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Icone",
                table: "tbCategoria");

            migrationBuilder.DropColumn(
                name: "TipoMovimentacao",
                table: "tbCategoria");
        }
    }
}
