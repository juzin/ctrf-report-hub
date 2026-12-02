using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace CtrfHub.Infrastructure.Data.Migrations;

/// <inheritdoc />
public partial class _20261202055245_InitialCreate : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "projects",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                slug = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                strict_validation = table.Column<bool>(type: "boolean", nullable: false),
                retention_days = table.Column<int>(type: "integer", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_projects", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "api_tokens",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                project_id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "text", nullable: false),
                token_hash = table.Column<string>(type: "text", nullable: false),
                scopes = table.Column<string[]>(type: "text[]", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                last_used_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_api_tokens", x => x.id);
                table.ForeignKey(
                    name: "fk_api_tokens_projects_project_id",
                    column: x => x.project_id,
                    principalTable: "projects",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "reports",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                project_id = table.Column<Guid>(type: "uuid", nullable: false),
                ctrf_report_id = table.Column<string>(type: "text", nullable: true),
                run_id = table.Column<string>(type: "text", nullable: true),
                spec_version = table.Column<string>(type: "text", nullable: false),
                tool_name = table.Column<string>(type: "text", nullable: false),
                tool_version = table.Column<string>(type: "text", nullable: true),
                generated_by = table.Column<string>(type: "text", nullable: true),
                timestamp = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                uploaded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                start = table.Column<long>(type: "bigint", nullable: false),
                stop = table.Column<long>(type: "bigint", nullable: false),
                duration = table.Column<long>(type: "bigint", nullable: false),
                tests = table.Column<int>(type: "integer", nullable: false),
                passed = table.Column<int>(type: "integer", nullable: false),
                failed = table.Column<int>(type: "integer", nullable: false),
                skipped = table.Column<int>(type: "integer", nullable: false),
                pending = table.Column<int>(type: "integer", nullable: false),
                other = table.Column<int>(type: "integer", nullable: false),
                flaky = table.Column<int>(type: "integer", nullable: false),
                report_name = table.Column<string>(type: "text", nullable: true),
                app_name = table.Column<string>(type: "text", nullable: true),
                app_version = table.Column<string>(type: "text", nullable: true),
                branch = table.Column<string>(type: "text", nullable: true),
                commit = table.Column<string>(type: "text", nullable: true),
                build_name = table.Column<string>(type: "text", nullable: true),
                build_number = table.Column<long>(type: "bigint", nullable: true),
                build_url = table.Column<string>(type: "text", nullable: true),
                repository_name = table.Column<string>(type: "text", nullable: true),
                repository_url = table.Column<string>(type: "text", nullable: true),
                test_environment = table.Column<string>(type: "text", nullable: true),
                environment = table.Column<string>(type: "jsonb", nullable: true),
                run_errors = table.Column<string>(type: "jsonb", nullable: true),
                run_error_count = table.Column<int>(type: "integer", nullable: false),
                warnings = table.Column<string>(type: "jsonb", nullable: true),
                warning_count = table.Column<int>(type: "integer", nullable: false),
                source = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                file_name = table.Column<string>(type: "text", nullable: true),
                blob_key = table.Column<string>(type: "text", nullable: false),
                size_bytes = table.Column<long>(type: "bigint", nullable: false),
                sha256 = table.Column<string>(type: "text", nullable: false),
                labels = table.Column<string[]>(type: "text[]", nullable: false),
                created_by = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_reports", x => x.id);
                table.ForeignKey(
                    name: "fk_reports_projects_project_id",
                    column: x => x.project_id,
                    principalTable: "projects",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "report_lineage",
            columns: table => new
            {
                merged_report_id = table.Column<Guid>(type: "uuid", nullable: false),
                source_report_id = table.Column<Guid>(type: "uuid", nullable: false),
                position = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_report_lineage", x => new { x.merged_report_id, x.source_report_id });
                table.ForeignKey(
                    name: "fk_report_lineage_reports_merged_report_id",
                    column: x => x.merged_report_id,
                    principalTable: "reports",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_report_lineage_reports_source_report_id",
                    column: x => x.source_report_id,
                    principalTable: "reports",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "test_results",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                report_id = table.Column<Guid>(type: "uuid", nullable: false),
                position = table.Column<int>(type: "integer", nullable: false),
                test_key = table.Column<string>(type: "text", nullable: false),
                test_id = table.Column<string>(type: "text", nullable: true),
                execution_id = table.Column<string>(type: "text", nullable: true),
                name = table.Column<string>(type: "text", nullable: false),
                suite = table.Column<string[]>(type: "text[]", nullable: true),
                file_path = table.Column<string>(type: "text", nullable: true),
                status = table.Column<string>(type: "text", nullable: false),
                raw_status = table.Column<string>(type: "text", nullable: true),
                duration = table.Column<long>(type: "bigint", nullable: false),
                start = table.Column<long>(type: "bigint", nullable: true),
                stop = table.Column<long>(type: "bigint", nullable: true),
                flaky = table.Column<bool>(type: "boolean", nullable: false),
                retries = table.Column<int>(type: "integer", nullable: false),
                message = table.Column<string>(type: "text", nullable: true),
                trace = table.Column<string>(type: "text", nullable: true),
                tags = table.Column<string[]>(type: "text[]", nullable: true),
                type = table.Column<string>(type: "text", nullable: true),
                browser = table.Column<string>(type: "text", nullable: true),
                device = table.Column<string>(type: "text", nullable: true),
                details = table.Column<string>(type: "jsonb", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_test_results", x => x.id);
                table.ForeignKey(
                    name: "fk_test_results_reports_report_id",
                    column: x => x.report_id,
                    principalTable: "reports",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_api_tokens_project_id",
            table: "api_tokens",
            column: "project_id");

        migrationBuilder.CreateIndex(
            name: "ix_api_tokens_token_hash",
            table: "api_tokens",
            column: "token_hash",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_projects_slug",
            table: "projects",
            column: "slug",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_report_lineage_source_report_id",
            table: "report_lineage",
            column: "source_report_id");

        migrationBuilder.CreateIndex(
            name: "ix_reports_labels",
            table: "reports",
            column: "labels")
            .Annotation("Npgsql:IndexMethod", "gin");

        migrationBuilder.CreateIndex(
            name: "ix_reports_project_id_branch",
            table: "reports",
            columns: new[] { "project_id", "branch" });

        migrationBuilder.CreateIndex(
            name: "ix_reports_project_id_occurred_at",
            table: "reports",
            columns: new[] { "project_id", "occurred_at" },
            descending: new[] { false, true });

        migrationBuilder.CreateIndex(
            name: "ix_reports_project_id_run_id",
            table: "reports",
            columns: new[] { "project_id", "run_id" });

        migrationBuilder.CreateIndex(
            name: "ix_reports_project_id_sha256",
            table: "reports",
            columns: new[] { "project_id", "sha256" });

        migrationBuilder.CreateIndex(
            name: "ix_test_results_report_id_position",
            table: "test_results",
            columns: new[] { "report_id", "position" });

        migrationBuilder.CreateIndex(
            name: "ix_test_results_report_id_status",
            table: "test_results",
            columns: new[] { "report_id", "status" });

        migrationBuilder.CreateIndex(
            name: "ix_test_results_test_key_report_id",
            table: "test_results",
            columns: new[] { "test_key", "report_id" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "api_tokens");

        migrationBuilder.DropTable(
            name: "report_lineage");

        migrationBuilder.DropTable(
            name: "test_results");

        migrationBuilder.DropTable(
            name: "reports");

        migrationBuilder.DropTable(
            name: "projects");
    }
}
