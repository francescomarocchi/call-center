using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CallCenter.Api.Features.Shared.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCallflowSessions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "callflow_sessions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    callflow_call_id = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    caller_number = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    caller_name = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    did = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    status = table.Column<string>(type: "varchar(24)", maxLength: 24, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    reason_code = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    case_id = table.Column<int>(type: "int", nullable: true),
                    insurance_id = table.Column<int>(type: "int", nullable: true),
                    operator_id = table.Column<int>(type: "int", nullable: true),
                    extension = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    call_record_id = table.Column<long>(type: "bigint", nullable: true),
                    received_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    decided_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    ended_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    end_reason = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_callflow_sessions", x => x.id);
                    table.ForeignKey(
                        name: "fk_callflow_sessions_call_records_call_record_id",
                        column: x => x.call_record_id,
                        principalTable: "call_records",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_callflow_sessions_cases_case_id",
                        column: x => x.case_id,
                        principalTable: "cases",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_callflow_sessions_insurances_insurance_id",
                        column: x => x.insurance_id,
                        principalTable: "insurances",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_callflow_sessions_operators_operator_id",
                        column: x => x.operator_id,
                        principalTable: "operators",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "ix_callflow_sessions_call_record_id",
                table: "callflow_sessions",
                column: "call_record_id");

            migrationBuilder.CreateIndex(
                name: "ix_callflow_sessions_callflow_call_id",
                table: "callflow_sessions",
                column: "callflow_call_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_callflow_sessions_case_id",
                table: "callflow_sessions",
                column: "case_id");

            migrationBuilder.CreateIndex(
                name: "ix_callflow_sessions_insurance_id",
                table: "callflow_sessions",
                column: "insurance_id");

            migrationBuilder.CreateIndex(
                name: "ix_callflow_sessions_operator_id",
                table: "callflow_sessions",
                column: "operator_id");

            migrationBuilder.CreateIndex(
                name: "ix_callflow_sessions_received_at_utc",
                table: "callflow_sessions",
                column: "received_at_utc");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "callflow_sessions");
        }
    }
}
