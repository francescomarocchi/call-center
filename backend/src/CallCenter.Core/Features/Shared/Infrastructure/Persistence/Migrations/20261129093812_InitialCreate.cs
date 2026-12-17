using System;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CallCenter.Core.Features.Shared.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "app_settings",
                columns: table => new
                {
                    id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    call_window_enabled = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    call_window_start_hour = table.Column<int>(type: "int", nullable: false),
                    call_window_end_hour = table.Column<int>(type: "int", nullable: false),
                    call_window_time_zone = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    default_max_attempts = table.Column<int>(type: "int", nullable: false, defaultValue: 5),
                    callback_reminder_minutes = table.Column<int>(type: "int", nullable: false, defaultValue: 5),
                    callback_warning_minutes = table.Column<int>(type: "int", nullable: false, defaultValue: 60),
                    callback_urgent_minutes = table.Column<int>(type: "int", nullable: false, defaultValue: 10),
                    callback_banner_refresh_seconds = table.Column<int>(type: "int", nullable: false, defaultValue: 60),
                    callback_reminder_refresh_seconds = table.Column<int>(type: "int", nullable: false, defaultValue: 60),
                    agenda_refresh_seconds = table.Column<int>(type: "int", nullable: false, defaultValue: 30),
                    callback_list_horizon_hours = table.Column<int>(type: "int", nullable: false, defaultValue: 24),
                    callback_list_limit = table.Column<int>(type: "int", nullable: false, defaultValue: 5),
                    list_page_size = table.Column<int>(type: "int", nullable: false, defaultValue: 100),
                    list_max_page_size = table.Column<int>(type: "int", nullable: false, defaultValue: 500),
                    case_search_min_chars = table.Column<int>(type: "int", nullable: false, defaultValue: 2),
                    case_search_limit = table.Column<int>(type: "int", nullable: false, defaultValue: 20),
                    case_notes_limit = table.Column<int>(type: "int", nullable: false, defaultValue: 500),
                    updated_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    updated_by_operator_id = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_app_settings", x => x.id);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "insurances",
                columns: table => new
                {
                    id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    code = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    name = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    contact_phone = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    is_active = table.Column<bool>(type: "tinyint(1)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_insurances", x => x.id);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "operators",
                columns: table => new
                {
                    id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    cognito_sub = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    display_name = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    email = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    insurance_id = table.Column<int>(type: "int", nullable: false),
                    is_active = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    created_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_operators", x => x.id);
                    table.ForeignKey(
                        name: "fk_operators_insurances_insurance_id",
                        column: x => x.insurance_id,
                        principalTable: "insurances",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "cases",
                columns: table => new
                {
                    id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    external_ref = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    insurance_id = table.Column<int>(type: "int", nullable: false),
                    first_name = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    last_name = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    tax_code = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    birth_date = table.Column<DateOnly>(type: "date", nullable: true),
                    phone = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    email = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    address = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    status = table.Column<string>(type: "varchar(24)", maxLength: 24, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    priority = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    state = table.Column<string>(type: "varchar(24)", maxLength: 24, nullable: false, defaultValue: "NewContact")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    claim_status = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false, defaultValue: "NotOpen")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    claim_number = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    claim_level = table.Column<int>(type: "int", nullable: false, defaultValue: 1),
                    claim_type = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    plate = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    attempt_count = table.Column<int>(type: "int", nullable: false),
                    max_attempts = table.Column<int>(type: "int", nullable: false, defaultValue: 5),
                    due_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    workshop_name = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    workshop_distance_km = table.Column<int>(type: "int", nullable: true),
                    locked_by_operator_id = table.Column<int>(type: "int", nullable: true),
                    locked_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    outcome = table.Column<string>(type: "varchar(24)", maxLength: 24, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    outcome_substate = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    appointment_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    assigned_operator_id = table.Column<int>(type: "int", nullable: true),
                    created_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cases", x => x.id);
                    table.ForeignKey(
                        name: "fk_cases_insurances_insurance_id",
                        column: x => x.insurance_id,
                        principalTable: "insurances",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_cases_operators_assigned_operator_id",
                        column: x => x.assigned_operator_id,
                        principalTable: "operators",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_cases_operators_locked_by_operator_id",
                        column: x => x.locked_by_operator_id,
                        principalTable: "operators",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "operator_extensions",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    operator_id = table.Column<int>(type: "int", nullable: false),
                    extension = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    valid_from_utc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    valid_to_utc = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_operator_extensions", x => x.id);
                    table.ForeignKey(
                        name: "fk_operator_extensions_operators_operator_id",
                        column: x => x.operator_id,
                        principalTable: "operators",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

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
                    disposition = table.Column<string>(type: "varchar(24)", maxLength: 24, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    summary = table.Column<string>(type: "varchar(24)", maxLength: 24, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    summary_reason = table.Column<string>(type: "varchar(24)", maxLength: 24, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    summary_note = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    phone = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    extension = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    started_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    answered_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    ended_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    duration_seconds = table.Column<int>(type: "int", nullable: true),
                    queue_dn = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    queue_wait_seconds = table.Column<int>(type: "int", nullable: true),
                    ring_seconds = table.Column<int>(type: "int", nullable: true),
                    talk_seconds = table.Column<int>(type: "int", nullable: true),
                    termination_reason = table.Column<string>(type: "varchar(512)", maxLength: 512, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    reconciled_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    three_cx_history_id = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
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

            migrationBuilder.CreateTable(
                name: "case_notes",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    case_id = table.Column<int>(type: "int", nullable: false),
                    author_operator_id = table.Column<int>(type: "int", nullable: false),
                    body = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    visibility = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false, defaultValue: "Internal")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    created_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_case_notes", x => x.id);
                    table.ForeignKey(
                        name: "fk_case_notes_cases_case_id",
                        column: x => x.case_id,
                        principalTable: "cases",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_case_notes_operators_author_operator_id",
                        column: x => x.author_operator_id,
                        principalTable: "operators",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                })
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

            migrationBuilder.CreateTable(
                name: "case_callbacks",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    case_id = table.Column<int>(type: "int", nullable: false),
                    call_id = table.Column<long>(type: "bigint", nullable: true),
                    created_by_operator_id = table.Column<int>(type: "int", nullable: true),
                    kind = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    callback_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    note = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    created_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    superseded_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    deleted_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    deleted_by_operator_id = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_case_callbacks", x => x.id);
                    table.ForeignKey(
                        name: "fk_case_callbacks_call_records_call_id",
                        column: x => x.call_id,
                        principalTable: "call_records",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_case_callbacks_cases_case_id",
                        column: x => x.case_id,
                        principalTable: "cases",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_case_callbacks_operators_created_by_operator_id",
                        column: x => x.created_by_operator_id,
                        principalTable: "operators",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_case_callbacks_operators_deleted_by_operator_id",
                        column: x => x.deleted_by_operator_id,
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

            migrationBuilder.CreateIndex(
                name: "ix_case_callbacks_call_id",
                table: "case_callbacks",
                column: "call_id");

            migrationBuilder.CreateIndex(
                name: "ix_case_callbacks_case_id_created_at_utc",
                table: "case_callbacks",
                columns: new[] { "case_id", "created_at_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_case_callbacks_case_id_superseded_at_utc_deleted_at_utc",
                table: "case_callbacks",
                columns: new[] { "case_id", "superseded_at_utc", "deleted_at_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_case_callbacks_created_by_operator_id",
                table: "case_callbacks",
                column: "created_by_operator_id");

            migrationBuilder.CreateIndex(
                name: "ix_case_callbacks_deleted_by_operator_id",
                table: "case_callbacks",
                column: "deleted_by_operator_id");

            migrationBuilder.CreateIndex(
                name: "ix_case_notes_author_operator_id",
                table: "case_notes",
                column: "author_operator_id");

            migrationBuilder.CreateIndex(
                name: "ix_case_notes_case_id_created_at_utc",
                table: "case_notes",
                columns: new[] { "case_id", "created_at_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_cases_assigned_operator_id",
                table: "cases",
                column: "assigned_operator_id");

            migrationBuilder.CreateIndex(
                name: "ix_cases_due_at_utc",
                table: "cases",
                column: "due_at_utc");

            migrationBuilder.CreateIndex(
                name: "ix_cases_external_ref",
                table: "cases",
                column: "external_ref",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_cases_insurance_id_claim_status",
                table: "cases",
                columns: new[] { "insurance_id", "claim_status" });

            migrationBuilder.CreateIndex(
                name: "ix_cases_insurance_id_state",
                table: "cases",
                columns: new[] { "insurance_id", "state" });

            migrationBuilder.CreateIndex(
                name: "ix_cases_insurance_id_status",
                table: "cases",
                columns: new[] { "insurance_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_cases_locked_by_operator_id",
                table: "cases",
                column: "locked_by_operator_id");

            migrationBuilder.CreateIndex(
                name: "ix_insurances_code",
                table: "insurances",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_operator_extensions_operator_id_valid_to_utc",
                table: "operator_extensions",
                columns: new[] { "operator_id", "valid_to_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_operators_cognito_sub",
                table: "operators",
                column: "cognito_sub",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_operators_insurance_id",
                table: "operators",
                column: "insurance_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "app_settings");

            migrationBuilder.DropTable(
                name: "call_segments");

            migrationBuilder.DropTable(
                name: "case_callbacks");

            migrationBuilder.DropTable(
                name: "case_notes");

            migrationBuilder.DropTable(
                name: "operator_extensions");

            migrationBuilder.DropTable(
                name: "call_records");

            migrationBuilder.DropTable(
                name: "cases");

            migrationBuilder.DropTable(
                name: "operators");

            migrationBuilder.DropTable(
                name: "insurances");
        }
    }
}
