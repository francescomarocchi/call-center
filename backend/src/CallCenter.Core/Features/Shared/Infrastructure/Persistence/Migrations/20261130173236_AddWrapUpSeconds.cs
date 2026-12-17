using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CallCenter.Core.Features.Shared.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddWrapUpSeconds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "wrap_up_seconds",
                table: "app_settings",
                type: "int",
                nullable: false,
                defaultValue: 120);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "wrap_up_seconds",
                table: "app_settings");
        }
    }
}
