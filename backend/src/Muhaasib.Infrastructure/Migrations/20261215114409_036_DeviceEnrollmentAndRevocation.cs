using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Muhaasib.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class _036_DeviceEnrollmentAndRevocation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "device_id",
                schema: "public",
                table: "refresh_tokens",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "devices",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    friendly_name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    platform = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false, defaultValue: "Pending"),
                    requested_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    enrolled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    approved_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    revoked_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    revoked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    revocation_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_devices", x => x.id);
                    table.CheckConstraint("ck_devices_device_id", "char_length(btrim(device_id)) > 0");
                    table.CheckConstraint("ck_devices_evidence", "(status = 'Pending' AND approved_by_user_id IS NULL AND approved_at IS NULL AND revoked_by_user_id IS NULL AND revoked_at IS NULL) OR (status = 'Approved' AND approved_by_user_id IS NOT NULL AND approved_at IS NOT NULL AND revoked_by_user_id IS NULL AND revoked_at IS NULL) OR (status IN ('Rejected','Revoked') AND revoked_by_user_id IS NOT NULL AND revoked_at IS NOT NULL)");
                    table.CheckConstraint("ck_devices_friendly_name", "char_length(btrim(friendly_name)) > 0");
                    table.CheckConstraint("ck_devices_status", "status IN ('Pending','Approved','Rejected','Revoked')");
                    table.ForeignKey(
                        name: "FK_devices_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "public",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_devices_users_approved_by_user_id",
                        column: x => x.approved_by_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_devices_users_requested_by_user_id",
                        column: x => x.requested_by_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_devices_users_revoked_by_user_id",
                        column: x => x.revoked_by_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_refresh_tokens_user_device",
                schema: "public",
                table: "refresh_tokens",
                columns: new[] { "user_id", "device_id" });

            migrationBuilder.CreateIndex(
                name: "IX_devices_approved_by_user_id",
                schema: "public",
                table: "devices",
                column: "approved_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_devices_requested_by_user_id",
                schema: "public",
                table: "devices",
                column: "requested_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_devices_revoked_by_user_id",
                schema: "public",
                table: "devices",
                column: "revoked_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_devices_tenant_status_enrolled",
                schema: "public",
                table: "devices",
                columns: new[] { "tenant_id", "status", "enrolled_at" });

            migrationBuilder.CreateIndex(
                name: "ux_devices_tenant_device_id",
                schema: "public",
                table: "devices",
                columns: new[] { "tenant_id", "device_id" },
                unique: true);

            migrationBuilder.Sql("""
                ALTER TABLE public.devices ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.devices FORCE ROW LEVEL SECURITY;

                CREATE POLICY tenant_isolation_policy ON public.devices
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
                END;
                $$;

                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'storeos_app') THEN
                        GRANT SELECT, INSERT, UPDATE, DELETE ON public.devices TO storeos_app;
                        GRANT EXECUTE ON FUNCTION public.delete_tenant_data_for_restore(uuid) TO storeos_app;
                    END IF;
                END $$;

                -- Retire pre-upgrade unbound sessions so every client re-authenticates through device enrollment.
                UPDATE public.refresh_tokens SET is_revoked = true WHERE device_id IS NULL AND is_revoked = false;
                UPDATE public.users SET token_version = token_version + 1;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP POLICY IF EXISTS tenant_isolation_policy ON public.devices;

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
                name: "devices",
                schema: "public");

            migrationBuilder.DropIndex(
                name: "ix_refresh_tokens_user_device",
                schema: "public",
                table: "refresh_tokens");

            migrationBuilder.DropColumn(
                name: "device_id",
                schema: "public",
                table: "refresh_tokens");
        }
    }
}
