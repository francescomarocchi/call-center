using System;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CallCenter.Api.Features.Shared.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCallRecords : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "call_records",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    case_id = table.Column<int>(type: "int", nullable: true),
                    insurance_id = table.Column<int>(type: "int", nullable: true),
                    operator_id = table.Column<int>(type: "int", nullable: true),
                    direction = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    status = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    phone = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    extension = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    started_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    answered_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    ended_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    duration_seconds = table.Column<int>(type: "int", nullable: true),
                    three_cx_call_id = table.Column<long>(type: "bigint", nullable: true),
                    three_cx_participant_id = table.Column<int>(type: "int", nullable: true),
                    error = table.Column<string>(type: "varchar(512)", maxLength: 512, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    created_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_call_records", x => x.id);
                    table.ForeignKey(
                        name: "fk_call_records_cases_case_id",
                        column: x => x.case_id,
                        principalTable: "cases",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_call_records_insurances_insurance_id",
                        column: x => x.insurance_id,
                        principalTable: "insurances",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_call_records_operators_operator_id",
                        column: x => x.operator_id,
                        principalTable: "operators",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "ix_call_records_case_id_started_at_utc",
                table: "call_records",
                columns: new[] { "case_id", "started_at_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_call_records_insurance_id_started_at_utc",
                table: "call_records",
                columns: new[] { "insurance_id", "started_at_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_call_records_operator_id",
                table: "call_records",
                column: "operator_id");

            migrationBuilder.CreateIndex(
                name: "ix_call_records_three_cx_call_id",
                table: "call_records",
                column: "three_cx_call_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "call_records");
        }
    }
}
