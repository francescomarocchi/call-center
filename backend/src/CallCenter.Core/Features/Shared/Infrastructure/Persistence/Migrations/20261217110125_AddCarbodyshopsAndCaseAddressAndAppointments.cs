using System;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CallCenter.Core.Features.Shared.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCarbodyshopsAndCaseAddressAndAppointments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<double>(
                name: "workshop_distance_km",
                table: "cases",
                type: "double",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);

            migrationBuilder.AddColumn<string>(
                name: "address_city",
                table: "cases",
                type: "varchar(128)",
                maxLength: 128,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "address_country",
                table: "cases",
                type: "varchar(64)",
                maxLength: 64,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "address_house_number",
                table: "cases",
                type: "varchar(32)",
                maxLength: 32,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "address_postal_code",
                table: "cases",
                type: "varchar(16)",
                maxLength: 16,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "address_province",
                table: "cases",
                type: "varchar(64)",
                maxLength: 64,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "address_street",
                table: "cases",
                type: "varchar(256)",
                maxLength: 256,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "appointment_end_utc",
                table: "cases",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "appointment_slot_key",
                table: "cases",
                type: "varchar(64)",
                maxLength: 64,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "appointment_start_utc",
                table: "cases",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "carbodyshop_id",
                table: "cases",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "geocoded_at_utc",
                table: "cases",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "geocoding_accuracy",
                table: "cases",
                type: "varchar(64)",
                maxLength: 64,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "geocoding_error",
                table: "cases",
                type: "varchar(300)",
                maxLength: 300,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "geocoding_provider",
                table: "cases",
                type: "varchar(32)",
                maxLength: 32,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "geocoding_status",
                table: "cases",
                type: "varchar(24)",
                maxLength: 24,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<double>(
                name: "latitude",
                table: "cases",
                type: "double",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "longitude",
                table: "cases",
                type: "double",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "workshop_address",
                table: "cases",
                type: "varchar(256)",
                maxLength: 256,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<int>(
                name: "workshop_duration_minutes",
                table: "cases",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "workshop_selection_stale",
                table: "cases",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "workshop_max_distance_km",
                table: "app_settings",
                type: "int",
                nullable: false,
                defaultValue: 20);

            // Best-effort migration of legacy free-text addresses into the new
            // structured columns. The original free-text column is preserved.
            migrationBuilder.Sql(
                """
                UPDATE cases
                SET address_street = TRIM(SUBSTRING_INDEX(TRIM(address), ',', 1)),
                    address_city = CASE
                        WHEN TRIM(address) LIKE '%,%' THEN TRIM(SUBSTRING_INDEX(TRIM(address), ',', -1))
                        ELSE NULL
                    END,
                    address_country = COALESCE(address_country, 'Italia')
                WHERE (address_street IS NULL OR TRIM(address_street) = '')
                  AND address IS NOT NULL
                  AND TRIM(address) <> '';
                """);

            migrationBuilder.CreateTable(
                name: "carbodyshops",
                columns: table => new
                {
                    id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    name = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    contact_name = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    contact_phone = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    contact_email = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    street = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    house_number = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    city = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    province = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    postal_code = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    country = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    latitude = table.Column<double>(type: "double", nullable: true),
                    longitude = table.Column<double>(type: "double", nullable: true),
                    geocoding_provider = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    geocoding_accuracy = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    geocoding_status = table.Column<string>(type: "varchar(24)", maxLength: 24, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    geocoding_error = table.Column<string>(type: "varchar(300)", maxLength: 300, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    geocoded_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    is_active = table.Column<bool>(type: "tinyint(1)", nullable: false, defaultValue: true),
                    notes = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    slots = table.Column<string>(type: "json", nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    created_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_carbodyshops", x => x.id);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "carbodyshop_appointments",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    carbodyshop_id = table.Column<int>(type: "int", nullable: false),
                    case_id = table.Column<int>(type: "int", nullable: false),
                    slot_key = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    slot_start_utc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    slot_end_utc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    created_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_carbodyshop_appointments", x => x.id);
                    table.ForeignKey(
                        name: "fk_carbodyshop_appointments_carbodyshops_carbodyshop_id",
                        column: x => x.carbodyshop_id,
                        principalTable: "carbodyshops",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_carbodyshop_appointments_cases_case_id",
                        column: x => x.case_id,
                        principalTable: "cases",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "carbodyshop_insurances",
                columns: table => new
                {
                    carbodyshop_id = table.Column<int>(type: "int", nullable: false),
                    insurance_id = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_carbodyshop_insurances", x => new { x.carbodyshop_id, x.insurance_id });
                    table.ForeignKey(
                        name: "fk_carbodyshop_insurances_carbodyshops_carbodyshop_id",
                        column: x => x.carbodyshop_id,
                        principalTable: "carbodyshops",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_carbodyshop_insurances_insurances_insurance_id",
                        column: x => x.insurance_id,
                        principalTable: "insurances",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "ix_cases_carbodyshop_id",
                table: "cases",
                column: "carbodyshop_id");

            migrationBuilder.CreateIndex(
                name: "ix_carbodyshop_appointments_carbodyshop_id_slot_end_utc_slot_st",
                table: "carbodyshop_appointments",
                columns: new[] { "carbodyshop_id", "slot_end_utc", "slot_start_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_carbodyshop_appointments_carbodyshop_id_slot_start_utc_slot_",
                table: "carbodyshop_appointments",
                columns: new[] { "carbodyshop_id", "slot_start_utc", "slot_end_utc" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_carbodyshop_appointments_case_id",
                table: "carbodyshop_appointments",
                column: "case_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_carbodyshop_insurances_insurance_id",
                table: "carbodyshop_insurances",
                column: "insurance_id");

            migrationBuilder.CreateIndex(
                name: "ix_carbodyshops_name",
                table: "carbodyshops",
                column: "name");

            migrationBuilder.AddForeignKey(
                name: "fk_cases_carbodyshops_carbodyshop_id",
                table: "cases",
                column: "carbodyshop_id",
                principalTable: "carbodyshops",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_cases_carbodyshops_carbodyshop_id",
                table: "cases");

            migrationBuilder.DropTable(
                name: "carbodyshop_appointments");

            migrationBuilder.DropTable(
                name: "carbodyshop_insurances");

            migrationBuilder.DropTable(
                name: "carbodyshops");

            migrationBuilder.DropIndex(
                name: "ix_cases_carbodyshop_id",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "address_city",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "address_country",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "address_house_number",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "address_postal_code",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "address_province",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "address_street",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "appointment_end_utc",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "appointment_slot_key",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "appointment_start_utc",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "carbodyshop_id",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "geocoded_at_utc",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "geocoding_accuracy",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "geocoding_error",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "geocoding_provider",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "geocoding_status",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "latitude",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "longitude",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "workshop_address",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "workshop_duration_minutes",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "workshop_selection_stale",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "workshop_max_distance_km",
                table: "app_settings");

            migrationBuilder.AlterColumn<int>(
                name: "workshop_distance_km",
                table: "cases",
                type: "int",
                nullable: true,
                oldClrType: typeof(double),
                oldType: "double",
                oldNullable: true);
        }
    }
}
