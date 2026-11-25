using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CallCenter.Api.Features.Shared.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCaseAddressAndNoteVisibility : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "address",
                table: "cases",
                type: "varchar(256)",
                maxLength: 256,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "visibility",
                table: "case_notes",
                type: "varchar(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "Internal")
                .Annotation("MySql:CharSet", "utf8mb4");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "address",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "visibility",
                table: "case_notes");
        }
    }
}
