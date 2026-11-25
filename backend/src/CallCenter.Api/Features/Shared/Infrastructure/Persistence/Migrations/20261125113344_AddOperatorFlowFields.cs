using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CallCenter.Api.Features.Shared.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOperatorFlowFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "appointment_at_utc",
                table: "cases",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "attempt_count",
                table: "cases",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "callback_at_utc",
                table: "cases",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "callback_kind",
                table: "cases",
                type: "varchar(16)",
                maxLength: 16,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<int>(
                name: "claim_level",
                table: "cases",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<string>(
                name: "claim_number",
                table: "cases",
                type: "varchar(64)",
                maxLength: 64,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "claim_status",
                table: "cases",
                type: "varchar(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "NotOpen")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "claim_type",
                table: "cases",
                type: "varchar(64)",
                maxLength: 64,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "due_at_utc",
                table: "cases",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "locked_at_utc",
                table: "cases",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "locked_by_operator_id",
                table: "cases",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "max_attempts",
                table: "cases",
                type: "int",
                nullable: false,
                defaultValue: 5);

            migrationBuilder.AddColumn<string>(
                name: "outcome",
                table: "cases",
                type: "varchar(24)",
                maxLength: 24,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "outcome_substate",
                table: "cases",
                type: "varchar(64)",
                maxLength: 64,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "plate",
                table: "cases",
                type: "varchar(16)",
                maxLength: 16,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "state",
                table: "cases",
                type: "varchar(24)",
                maxLength: 24,
                nullable: false,
                defaultValue: "NewContact")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<int>(
                name: "workshop_distance_km",
                table: "cases",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "workshop_name",
                table: "cases",
                type: "varchar(128)",
                maxLength: 128,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "summary",
                table: "call_records",
                type: "varchar(24)",
                maxLength: 24,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "summary_note",
                table: "call_records",
                type: "varchar(2000)",
                maxLength: 2000,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "ix_cases_callback_at_utc",
                table: "cases",
                column: "callback_at_utc");

            migrationBuilder.CreateIndex(
                name: "ix_cases_due_at_utc",
                table: "cases",
                column: "due_at_utc");

            migrationBuilder.CreateIndex(
                name: "ix_cases_insurance_id_claim_status",
                table: "cases",
                columns: new[] { "insurance_id", "claim_status" });

            migrationBuilder.CreateIndex(
                name: "ix_cases_insurance_id_state",
                table: "cases",
                columns: new[] { "insurance_id", "state" });

            migrationBuilder.CreateIndex(
                name: "ix_cases_locked_by_operator_id",
                table: "cases",
                column: "locked_by_operator_id");

            migrationBuilder.AddForeignKey(
                name: "fk_cases_operators_locked_by_operator_id",
                table: "cases",
                column: "locked_by_operator_id",
                principalTable: "operators",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_cases_operators_locked_by_operator_id",
                table: "cases");

            migrationBuilder.DropIndex(
                name: "ix_cases_callback_at_utc",
                table: "cases");

            migrationBuilder.DropIndex(
                name: "ix_cases_due_at_utc",
                table: "cases");

            migrationBuilder.DropIndex(
                name: "ix_cases_insurance_id_claim_status",
                table: "cases");

            migrationBuilder.DropIndex(
                name: "ix_cases_insurance_id_state",
                table: "cases");

            migrationBuilder.DropIndex(
                name: "ix_cases_locked_by_operator_id",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "appointment_at_utc",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "attempt_count",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "callback_at_utc",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "callback_kind",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "claim_level",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "claim_number",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "claim_status",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "claim_type",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "due_at_utc",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "locked_at_utc",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "locked_by_operator_id",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "max_attempts",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "outcome",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "outcome_substate",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "plate",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "state",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "workshop_distance_km",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "workshop_name",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "summary",
                table: "call_records");

            migrationBuilder.DropColumn(
                name: "summary_note",
                table: "call_records");
        }
    }
}
