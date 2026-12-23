using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Muhaasib.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class _063_DiagnosticLogEntries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "diagnostic_log_entries",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    severity = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    correlation_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    operation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    app_version = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    backend_version = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    module = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    action = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    endpoint = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    method = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    status_code = table.Column<int>(type: "integer", nullable: true),
                    error_code = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    sync_state = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    retry_count = table.Column<int>(type: "integer", nullable: true),
                    message = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    exception = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    stack_trace = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: true),
                    properties = table.Column<string>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_diagnostic_log_entries", x => x.id);
                    table.CheckConstraint("ck_diagnostic_log_entries_retry_count", "retry_count IS NULL OR retry_count >= 0");
                    table.CheckConstraint("ck_diagnostic_log_entries_severity", "severity IN ('Verbose', 'Debug', 'Information', 'Warning', 'Error', 'Critical', 'Fatal')");
                });

            migrationBuilder.CreateIndex(
                name: "ix_diag_log_tenant_correlation",
                schema: "public",
                table: "diagnostic_log_entries",
                columns: new[] { "tenant_id", "correlation_id" },
                filter: "correlation_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_diag_log_tenant_device",
                schema: "public",
                table: "diagnostic_log_entries",
                columns: new[] { "tenant_id", "device_id" },
                filter: "device_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_diag_log_tenant_module",
                schema: "public",
                table: "diagnostic_log_entries",
                columns: new[] { "tenant_id", "module" },
                filter: "module IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_diag_log_tenant_occurred",
                schema: "public",
                table: "diagnostic_log_entries",
                columns: new[] { "tenant_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_diag_log_tenant_operation",
                schema: "public",
                table: "diagnostic_log_entries",
                columns: new[] { "tenant_id", "operation_id" },
                filter: "operation_id IS NOT NULL");

            migrationBuilder.Sql(@"
                ALTER TABLE public.diagnostic_log_entries ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.diagnostic_log_entries FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation_policy ON public.diagnostic_log_entries
                    USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'storeos_app') THEN
                        GRANT SELECT, INSERT ON public.diagnostic_log_entries TO storeos_app;
                        REVOKE UPDATE, DELETE, TRUNCATE ON public.diagnostic_log_entries FROM storeos_app;
                    END IF;
                END $$;
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
                DROP POLICY IF EXISTS tenant_isolation_policy ON public.diagnostic_log_entries;
            ");

            migrationBuilder.DropTable(
                name: "diagnostic_log_entries",
                schema: "public");
        }
    }
}
