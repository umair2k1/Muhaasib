using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Muhaasib.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class _038_HybridEncryptionKeyManagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "tenant_encryption_keys",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    key_version = table.Column<int>(type: "integer", nullable: false),
                    algorithm = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false, defaultValue: "AES-256-GCM"),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false, defaultValue: "Active"),
                    master_key_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    key_fingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    server_wrapped_key = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: false),
                    recovery_wrapped_key = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                    recovery_kdf_salt = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    recovery_kdf_params = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_by_device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    rotated_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    rotated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    revoked_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    revoked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    revocation_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tenant_encryption_keys", x => x.id);
                    table.CheckConstraint("ck_tenant_encryption_keys_evidence", "(status = 'Active' AND rotated_by_user_id IS NULL AND rotated_at IS NULL AND revoked_by_user_id IS NULL AND revoked_at IS NULL) OR (status = 'Rotated' AND rotated_by_user_id IS NOT NULL AND rotated_at IS NOT NULL AND revoked_by_user_id IS NULL AND revoked_at IS NULL) OR (status = 'Revoked' AND revoked_by_user_id IS NOT NULL AND revoked_at IS NOT NULL)");
                    table.CheckConstraint("ck_tenant_encryption_keys_recovery_tuple", "(recovery_wrapped_key IS NULL AND recovery_kdf_salt IS NULL AND recovery_kdf_params IS NULL) OR (recovery_wrapped_key IS NOT NULL AND recovery_kdf_salt IS NOT NULL AND recovery_kdf_params IS NOT NULL)");
                    table.CheckConstraint("ck_tenant_encryption_keys_status", "status IN ('Active','Rotated','Revoked')");
                    table.CheckConstraint("ck_tenant_encryption_keys_version", "key_version >= 1");
                    table.ForeignKey(
                        name: "FK_tenant_encryption_keys_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "public",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_tenant_encryption_keys_users_created_by_user_id",
                        column: x => x.created_by_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_tenant_encryption_keys_users_revoked_by_user_id",
                        column: x => x.revoked_by_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_tenant_encryption_keys_users_rotated_by_user_id",
                        column: x => x.rotated_by_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_tenant_encryption_keys_created_by_user_id",
                schema: "public",
                table: "tenant_encryption_keys",
                column: "created_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_tenant_encryption_keys_revoked_by_user_id",
                schema: "public",
                table: "tenant_encryption_keys",
                column: "revoked_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_tenant_encryption_keys_rotated_by_user_id",
                schema: "public",
                table: "tenant_encryption_keys",
                column: "rotated_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ux_tenant_encryption_keys_one_active",
                schema: "public",
                table: "tenant_encryption_keys",
                column: "tenant_id",
                unique: true,
                filter: "status = 'Active'");

            migrationBuilder.CreateIndex(
                name: "ux_tenant_encryption_keys_tenant_version",
                schema: "public",
                table: "tenant_encryption_keys",
                columns: new[] { "tenant_id", "key_version" },
                unique: true);

            migrationBuilder.Sql("""
                ALTER TABLE public.tenant_encryption_keys ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.tenant_encryption_keys FORCE ROW LEVEL SECURITY;

                CREATE POLICY tenant_isolation_policy ON public.tenant_encryption_keys
                    USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

                CREATE OR REPLACE FUNCTION public.delete_tenant_data_for_restore(p_tenant_id uuid)
                RETURNS void
                LANGUAGE plpgsql
                SECURITY DEFINER
                AS $$
                BEGIN
                    IF session_user = 'storeos_app'
                       AND NULLIF(current_setting('app.tenant_id', true), '')::uuid IS DISTINCT FROM p_tenant_id THEN
                        RAISE EXCEPTION 'Tenant mismatch for delete_tenant_data_for_restore' USING ERRCODE = '42501';
                    END IF;
                    DELETE FROM public.customer_payments WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.sale_items WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.customer_ledger_entries WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.inventory_movements WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.inventory_transfers WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.inventory_imeis WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.sales WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.customers WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.supplier_return_items WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.supplier_returns WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.supplier_ledger_entries WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.supplier_transactions WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.purchases WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.import_batches WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.suppliers WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.liability_payments WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.liabilities WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.expenses WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.branch_inventory WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.products WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.approval_requests WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.tenant_encryption_keys WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.devices WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.invoice_sequences WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.refresh_tokens WHERE user_id IN (SELECT id FROM public.users WHERE tenant_id = p_tenant_id);
                    DELETE FROM public.user_role_assignments WHERE user_id IN (SELECT id FROM public.users WHERE tenant_id = p_tenant_id);
                    DELETE FROM public.user_branches WHERE user_id IN (SELECT id FROM public.users WHERE tenant_id = p_tenant_id);
                    DELETE FROM public.role_permissions WHERE role_id IN (SELECT id FROM public.roles WHERE tenant_id = p_tenant_id);
                    DELETE FROM public.roles WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.users WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.settings WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.branches WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.location_types WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.client_diagnostic_reports WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.idempotency_keys WHERE tenant_id = p_tenant_id AND endpoint <> 'tenant.import';
                END;
                $$;

                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'storeos_app') THEN
                        GRANT SELECT, INSERT, UPDATE, DELETE ON public.tenant_encryption_keys TO storeos_app;
                        GRANT EXECUTE ON FUNCTION public.delete_tenant_data_for_restore(uuid) TO storeos_app;
                    END IF;
                END $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP POLICY IF EXISTS tenant_isolation_policy ON public.tenant_encryption_keys;

                CREATE OR REPLACE FUNCTION public.delete_tenant_data_for_restore(p_tenant_id uuid)
                RETURNS void
                LANGUAGE plpgsql
                SECURITY DEFINER
                AS $$
                BEGIN
                    IF session_user = 'storeos_app'
                       AND NULLIF(current_setting('app.tenant_id', true), '')::uuid IS DISTINCT FROM p_tenant_id THEN
                        RAISE EXCEPTION 'Tenant mismatch for delete_tenant_data_for_restore' USING ERRCODE = '42501';
                    END IF;
                    DELETE FROM public.customer_payments WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.sale_items WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.customer_ledger_entries WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.inventory_movements WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.inventory_transfers WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.inventory_imeis WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.sales WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.customers WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.supplier_return_items WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.supplier_returns WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.supplier_ledger_entries WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.supplier_transactions WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.purchases WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.import_batches WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.suppliers WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.liability_payments WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.liabilities WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.expenses WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.branch_inventory WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.products WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.approval_requests WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.devices WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.invoice_sequences WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.refresh_tokens WHERE user_id IN (SELECT id FROM public.users WHERE tenant_id = p_tenant_id);
                    DELETE FROM public.user_role_assignments WHERE user_id IN (SELECT id FROM public.users WHERE tenant_id = p_tenant_id);
                    DELETE FROM public.user_branches WHERE user_id IN (SELECT id FROM public.users WHERE tenant_id = p_tenant_id);
                    DELETE FROM public.role_permissions WHERE role_id IN (SELECT id FROM public.roles WHERE tenant_id = p_tenant_id);
                    DELETE FROM public.roles WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.users WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.settings WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.branches WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.location_types WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.client_diagnostic_reports WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.idempotency_keys WHERE tenant_id = p_tenant_id AND endpoint <> 'tenant.import';
                END;
                $$;

                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'storeos_app') THEN
                        GRANT EXECUTE ON FUNCTION public.delete_tenant_data_for_restore(uuid) TO storeos_app;
                    END IF;
                END $$;
                """);

            migrationBuilder.DropTable(
                name: "tenant_encryption_keys",
                schema: "public");
        }
    }
}
