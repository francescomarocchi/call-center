using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CallCenter.Api.Features.Shared.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCdrSegmentsAndDisposition : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "three_cx_history_id",
                table: "call_records",
                type: "varchar(64)",
                maxLength: 64,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "longtext",
                oldNullable: true)
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "disposition",
                table: "call_records",
                type: "varchar(24)",
                maxLength: 24,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "queue_dn",
                table: "call_records",
                type: "varchar(32)",
                maxLength: 32,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<int>(
                name: "queue_wait_seconds",
                table: "call_records",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "reconciled_at_utc",
                table: "call_records",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ring_seconds",
                table: "call_records",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "talk_seconds",
                table: "call_records",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "termination_reason",
                table: "call_records",
                type: "varchar(512)",
                maxLength: 512,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "call_segments",
                columns: table => new
                {
                    cdr_id = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    call_record_id = table.Column<long>(type: "bigint", nullable: true),
                    main_call_history_id = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    call_history_id = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    segment_id = table.Column<int>(type: "int", nullable: true),
                    call_type = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    direction = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    status = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    answered = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    source_dn = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    destination_dn = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    source_caller_id = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    destination_caller_id = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    started_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    ringing_seconds = table.Column<int>(type: "int", nullable: false),
                    talking_seconds = table.Column<int>(type: "int", nullable: false),
                    reason = table.Column<string>(type: "varchar(1024)", maxLength: 1024, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    action_type = table.Column<int>(type: "int", nullable: true),
                    raw_json = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    created_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_call_segments", x => x.cdr_id);
                    table.ForeignKey(
                        name: "fk_call_segments_call_records_call_record_id",
                        column: x => x.call_record_id,
                        principalTable: "call_records",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "ix_call_records_three_cx_history_id",
                table: "call_records",
                column: "three_cx_history_id");

            migrationBuilder.CreateIndex(
                name: "ix_call_segments_call_record_id_started_at_utc",
                table: "call_segments",
                columns: new[] { "call_record_id", "started_at_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_call_segments_main_call_history_id",
                table: "call_segments",
                column: "main_call_history_id");

            migrationBuilder.CreateIndex(
                name: "ix_call_segments_started_at_utc",
                table: "call_segments",
                column: "started_at_utc");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "call_segments");

            migrationBuilder.DropIndex(
                name: "ix_call_records_three_cx_history_id",
                table: "call_records");

            migrationBuilder.DropColumn(
                name: "disposition",
                table: "call_records");

            migrationBuilder.DropColumn(
                name: "queue_dn",
                table: "call_records");

            migrationBuilder.DropColumn(
                name: "queue_wait_seconds",
                table: "call_records");

            migrationBuilder.DropColumn(
                name: "reconciled_at_utc",
                table: "call_records");

            migrationBuilder.DropColumn(
                name: "ring_seconds",
                table: "call_records");

            migrationBuilder.DropColumn(
                name: "talk_seconds",
                table: "call_records");

            migrationBuilder.DropColumn(
                name: "termination_reason",
                table: "call_records");

            migrationBuilder.AlterColumn<string>(
                name: "three_cx_history_id",
                table: "call_records",
                type: "longtext",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "varchar(64)",
                oldMaxLength: 64,
                oldNullable: true)
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4");
        }
    }
}
