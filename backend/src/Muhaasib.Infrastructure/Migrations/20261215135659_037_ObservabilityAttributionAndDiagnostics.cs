using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Muhaasib.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class _037_ObservabilityAttributionAndDiagnostics : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "device_id",
                schema: "public",
                table: "supplier_transactions",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "operation_id",
                schema: "public",
                table: "supplier_transactions",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "device_id",
                schema: "public",
                table: "supplier_returns",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "operation_id",
                schema: "public",
                table: "supplier_returns",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "device_id",
                schema: "public",
                table: "sales",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "operation_id",
                schema: "public",
                table: "sales",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "device_id",
                schema: "public",
                table: "purchases",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "operation_id",
                schema: "public",
                table: "purchases",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "device_id",
                schema: "public",
                table: "liability_payments",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "operation_id",
                schema: "public",
                table: "liability_payments",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "device_id",
                schema: "public",
                table: "inventory_transfers",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "operation_id",
                schema: "public",
                table: "inventory_transfers",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "received_device_id",
                schema: "public",
                table: "inventory_transfers",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "received_operation_id",
                schema: "public",
                table: "inventory_transfers",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "device_id",
                schema: "public",
                table: "inventory_movements",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "operation_id",
                schema: "public",
                table: "inventory_movements",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "device_id",
                schema: "public",
                table: "expenses",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "operation_id",
                schema: "public",
                table: "expenses",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "device_id",
                schema: "public",
                table: "customer_payments",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "operation_id",
                schema: "public",
                table: "customer_payments",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "device_id",
                schema: "public",
                table: "audit_log",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "operation_id",
                schema: "public",
                table: "audit_log",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "operation_id",
                schema: "public",
                table: "idempotency_keys",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "effect_ref",
                schema: "public",
                table: "idempotency_keys",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "client_diagnostic_reports",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: true),
                    user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    correlation_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    operation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    severity = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    category = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    module = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    action = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    app_version = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    error_code = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    message = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    stack_trace = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: true),
                    sync_state = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    retry_count = table.Column<int>(type: "integer", nullable: true),
                    metadata = table.Column<string>(type: "jsonb", nullable: true),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    uploaded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_client_diagnostic_reports", x => x.id);
                    table.CheckConstraint("ck_client_diagnostic_reports_retry_count", "retry_count IS NULL OR retry_count >= 0");
                    table.CheckConstraint("ck_client_diagnostic_reports_severity", "severity IN ('Warning', 'Error', 'Critical', 'Fatal')");
                });

            migrationBuilder.CreateIndex(
                name: "ix_audit_log_tenant_device",
                schema: "public",
                table: "audit_log",
                columns: new[] { "tenant_id", "device_id" },
                filter: "device_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_audit_log_tenant_operation",
                schema: "public",
                table: "audit_log",
                columns: new[] { "tenant_id", "operation_id" },
                filter: "operation_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_client_diag_tenant_correlation",
                schema: "public",
                table: "client_diagnostic_reports",
                columns: new[] { "tenant_id", "correlation_id" },
                filter: "correlation_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_client_diag_tenant_device",
                schema: "public",
                table: "client_diagnostic_reports",
                columns: new[] { "tenant_id", "device_id" },
                filter: "device_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_client_diag_tenant_occurred",
                schema: "public",
                table: "client_diagnostic_reports",
                columns: new[] { "tenant_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_client_diag_tenant_operation",
                schema: "public",
                table: "client_diagnostic_reports",
                columns: new[] { "tenant_id", "operation_id" },
                filter: "operation_id IS NOT NULL");

            migrationBuilder.Sql("""
                ALTER TABLE public.client_diagnostic_reports ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.client_diagnostic_reports FORCE ROW LEVEL SECURITY;

                CREATE POLICY tenant_isolation_policy ON public.client_diagnostic_reports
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
                    DELETE FROM public.client_diagnostic_reports WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.idempotency_keys WHERE tenant_id = p_tenant_id AND endpoint <> 'tenant.import';
                END;
                $$;

                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'storeos_app') THEN
                        GRANT SELECT, INSERT ON public.client_diagnostic_reports TO storeos_app;
                        REVOKE UPDATE, DELETE, TRUNCATE ON public.client_diagnostic_reports FROM storeos_app;
                        GRANT EXECUTE ON FUNCTION public.delete_tenant_data_for_restore(uuid) TO storeos_app;
                    END IF;
                END $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP POLICY IF EXISTS tenant_isolation_policy ON public.client_diagnostic_reports;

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
                        GRANT EXECUTE ON FUNCTION public.delete_tenant_data_for_restore(uuid) TO storeos_app;
                    END IF;
                END $$;
                """);

            migrationBuilder.DropTable(
                name: "client_diagnostic_reports",
                schema: "public");

            migrationBuilder.DropIndex(
                name: "ix_audit_log_tenant_device",
                schema: "public",
                table: "audit_log");

            migrationBuilder.DropIndex(
                name: "ix_audit_log_tenant_operation",
                schema: "public",
                table: "audit_log");

            migrationBuilder.DropColumn(
                name: "device_id",
                schema: "public",
                table: "supplier_transactions");

            migrationBuilder.DropColumn(
                name: "operation_id",
                schema: "public",
                table: "supplier_transactions");

            migrationBuilder.DropColumn(
                name: "device_id",
                schema: "public",
                table: "supplier_returns");

            migrationBuilder.DropColumn(
                name: "operation_id",
                schema: "public",
                table: "supplier_returns");

            migrationBuilder.DropColumn(
                name: "device_id",
                schema: "public",
                table: "sales");

            migrationBuilder.DropColumn(
                name: "operation_id",
                schema: "public",
                table: "sales");

            migrationBuilder.DropColumn(
                name: "device_id",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropColumn(
                name: "operation_id",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropColumn(
                name: "device_id",
                schema: "public",
                table: "liability_payments");

            migrationBuilder.DropColumn(
                name: "operation_id",
                schema: "public",
                table: "liability_payments");

            migrationBuilder.DropColumn(
                name: "device_id",
                schema: "public",
                table: "inventory_transfers");

            migrationBuilder.DropColumn(
                name: "operation_id",
                schema: "public",
                table: "inventory_transfers");

            migrationBuilder.DropColumn(
                name: "received_device_id",
                schema: "public",
                table: "inventory_transfers");

            migrationBuilder.DropColumn(
                name: "received_operation_id",
                schema: "public",
                table: "inventory_transfers");

            migrationBuilder.DropColumn(
                name: "device_id",
                schema: "public",
                table: "inventory_movements");

            migrationBuilder.DropColumn(
                name: "operation_id",
                schema: "public",
                table: "inventory_movements");

            migrationBuilder.DropColumn(
                name: "device_id",
                schema: "public",
                table: "expenses");

            migrationBuilder.DropColumn(
                name: "operation_id",
                schema: "public",
                table: "expenses");

            migrationBuilder.DropColumn(
                name: "device_id",
                schema: "public",
                table: "customer_payments");

            migrationBuilder.DropColumn(
                name: "operation_id",
                schema: "public",
                table: "customer_payments");

            migrationBuilder.DropColumn(
                name: "device_id",
                schema: "public",
                table: "audit_log");

            migrationBuilder.DropColumn(
                name: "operation_id",
                schema: "public",
                table: "audit_log");

            migrationBuilder.DropColumn(
                name: "operation_id",
                schema: "public",
                table: "idempotency_keys");

            migrationBuilder.DropColumn(
                name: "effect_ref",
                schema: "public",
                table: "idempotency_keys");
        }
    }
}
