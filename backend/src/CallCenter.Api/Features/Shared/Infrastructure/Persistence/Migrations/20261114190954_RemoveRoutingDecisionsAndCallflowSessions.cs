using System;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CallCenter.Api.Features.Shared.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RemoveRoutingDecisionsAndCallflowSessions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "callflow_sessions");

            migrationBuilder.DropTable(
                name: "routing_decisions");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "callflow_sessions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    call_record_id = table.Column<long>(type: "bigint", nullable: true),
                    case_id = table.Column<int>(type: "int", nullable: true),
                    insurance_id = table.Column<int>(type: "int", nullable: true),
                    operator_id = table.Column<int>(type: "int", nullable: true),
                    caller_name = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    caller_number = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    callflow_call_id = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    decided_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    did = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    end_reason = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    ended_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    extension = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    reason_code = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    received_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    status = table.Column<string>(type: "varchar(24)", maxLength: 24, nullable: false)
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

            migrationBuilder.CreateTable(
                name: "routing_decisions",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    case_id = table.Column<int>(type: "int", nullable: true),
                    insurance_id = table.Column<int>(type: "int", nullable: true),
                    operator_id = table.Column<int>(type: "int", nullable: true),
                    call_id = table.Column<long>(type: "bigint", nullable: true),
                    caller_phone = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    created_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    did = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    error = table.Column<string>(type: "varchar(512)", maxLength: 512, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    extension = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    outcome = table.Column<string>(type: "varchar(24)", maxLength: 24, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    participant_id = table.Column<int>(type: "int", nullable: false),
                    reason = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_routing_decisions", x => x.id);
                    table.ForeignKey(
                        name: "fk_routing_decisions_cases_case_id",
                        column: x => x.case_id,
                        principalTable: "cases",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_routing_decisions_insurances_insurance_id",
                        column: x => x.insurance_id,
                        principalTable: "insurances",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_routing_decisions_operators_operator_id",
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

            migrationBuilder.CreateIndex(
                name: "ix_routing_decisions_caller_phone",
                table: "routing_decisions",
                column: "caller_phone");

            migrationBuilder.CreateIndex(
                name: "ix_routing_decisions_case_id",
                table: "routing_decisions",
                column: "case_id");

            migrationBuilder.CreateIndex(
                name: "ix_routing_decisions_created_at_utc",
                table: "routing_decisions",
                column: "created_at_utc");

            migrationBuilder.CreateIndex(
                name: "ix_routing_decisions_insurance_id",
                table: "routing_decisions",
                column: "insurance_id");

            migrationBuilder.CreateIndex(
                name: "ix_routing_decisions_operator_id",
                table: "routing_decisions",
                column: "operator_id");
        }
    }
}
