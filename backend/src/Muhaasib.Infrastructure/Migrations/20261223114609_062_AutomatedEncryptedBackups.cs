using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Muhaasib.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class _062_AutomatedEncryptedBackups : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "backup_records",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    cadence = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    triggered_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    triggered_by_device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    correlation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    schema_version = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    db_migration_version = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    business_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    branch_count = table.Column<int>(type: "integer", nullable: false),
                    storage_bucket = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    storage_key = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    plaintext_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    ciphertext_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    size_bytes = table.Column<long>(type: "bigint", nullable: true),
                    is_encrypted = table.Column<bool>(type: "boolean", nullable: false),
                    encryption_key_version = table.Column<int>(type: "integer", nullable: true),
                    encryption_envelope_version = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    has_recovery_wrapping = table.Column<bool>(type: "boolean", nullable: false),
                    last_verified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_verification_status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    last_verification_summary = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    failure_code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    failure_message = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_backup_records", x => x.id);
                    table.CheckConstraint("ck_backup_records_branch_count", "branch_count >= 0");
                    table.CheckConstraint("ck_backup_records_cadence", "cadence IN ('Daily','Weekly','Manual')");
                    table.CheckConstraint("ck_backup_records_size_bytes", "size_bytes IS NULL OR size_bytes >= 0");
                    table.CheckConstraint("ck_backup_records_status", "status IN ('Succeeded','Failed')");
                    table.CheckConstraint("ck_backup_records_succeeded_artifact", "(status = 'Succeeded' AND is_encrypted = true AND storage_bucket IS NOT NULL AND storage_key IS NOT NULL AND plaintext_sha256 IS NOT NULL AND ciphertext_sha256 IS NOT NULL AND encryption_key_version IS NOT NULL AND encryption_key_version >= 1) OR (status = 'Failed')");
                    table.CheckConstraint("ck_backup_records_verification_status", "last_verification_status IS NULL OR last_verification_status IN ('Passed','Failed')");
                    table.ForeignKey(
                        name: "FK_backup_records_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "public",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "backup_alerts",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    backup_record_id = table.Column<Guid>(type: "uuid", nullable: true),
                    severity = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    alert_type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    message = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    correlation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    acknowledged_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    acknowledged_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    acknowledged_by_device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_backup_alerts", x => x.id);
                    table.CheckConstraint("ck_backup_alerts_ack_tuple", "(acknowledged_at IS NULL AND acknowledged_by_user_id IS NULL) OR (acknowledged_at IS NOT NULL AND acknowledged_by_user_id IS NOT NULL)");
                    table.CheckConstraint("ck_backup_alerts_severity", "severity IN ('Warning','Critical')");
                    table.ForeignKey(
                        name: "FK_backup_alerts_backup_records_backup_record_id",
                        column: x => x.backup_record_id,
                        principalSchema: "public",
                        principalTable: "backup_records",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_backup_alerts_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "public",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "backup_delivery_receipts",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    backup_record_id = table.Column<Guid>(type: "uuid", nullable: false),
                    device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    downloaded_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    downloaded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_backup_delivery_receipts", x => x.id);
                    table.ForeignKey(
                        name: "FK_backup_delivery_receipts_backup_records_backup_record_id",
                        column: x => x.backup_record_id,
                        principalSchema: "public",
                        principalTable: "backup_records",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_backup_delivery_receipts_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "public",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_backup_alerts_backup_record_id",
                schema: "public",
                table: "backup_alerts",
                column: "backup_record_id");

            migrationBuilder.CreateIndex(
                name: "ix_backup_alerts_tenant_occurred_at",
                schema: "public",
                table: "backup_alerts",
                columns: new[] { "tenant_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_backup_alerts_tenant_unacked",
                schema: "public",
                table: "backup_alerts",
                columns: new[] { "tenant_id", "acknowledged_at" },
                filter: "acknowledged_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_backup_delivery_receipts_backup_record_id",
                schema: "public",
                table: "backup_delivery_receipts",
                column: "backup_record_id");

            migrationBuilder.CreateIndex(
                name: "ux_backup_delivery_receipts_tenant_backup_device",
                schema: "public",
                table: "backup_delivery_receipts",
                columns: new[] { "tenant_id", "backup_record_id", "device_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_backup_records_tenant_cadence_status",
                schema: "public",
                table: "backup_records",
                columns: new[] { "tenant_id", "cadence", "status", "completed_at" });

            migrationBuilder.CreateIndex(
                name: "ix_backup_records_tenant_completed_at",
                schema: "public",
                table: "backup_records",
                columns: new[] { "tenant_id", "completed_at" });

            migrationBuilder.Sql(@"
                ALTER TABLE public.backup_records ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.backup_records FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation_policy ON public.backup_records
                    USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

                ALTER TABLE public.backup_alerts ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.backup_alerts FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation_policy ON public.backup_alerts
                    USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

                ALTER TABLE public.backup_delivery_receipts ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.backup_delivery_receipts FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation_policy ON public.backup_delivery_receipts
                    USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'storeos_app') THEN
                        GRANT SELECT, INSERT, UPDATE ON public.backup_records TO storeos_app;
                        REVOKE DELETE, TRUNCATE ON public.backup_records FROM storeos_app;
                        GRANT SELECT, INSERT, UPDATE ON public.backup_alerts TO storeos_app;
                        REVOKE DELETE, TRUNCATE ON public.backup_alerts FROM storeos_app;
                        GRANT SELECT, INSERT ON public.backup_delivery_receipts TO storeos_app;
                        REVOKE UPDATE, DELETE, TRUNCATE ON public.backup_delivery_receipts FROM storeos_app;
                    END IF;
                END $$;
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
                DROP POLICY IF EXISTS tenant_isolation_policy ON public.backup_delivery_receipts;
                DROP POLICY IF EXISTS tenant_isolation_policy ON public.backup_alerts;
                DROP POLICY IF EXISTS tenant_isolation_policy ON public.backup_records;
            ");

            migrationBuilder.DropTable(
                name: "backup_alerts",
                schema: "public");

            migrationBuilder.DropTable(
                name: "backup_delivery_receipts",
                schema: "public");

            migrationBuilder.DropTable(
                name: "backup_records",
                schema: "public");
        }
    }
}
