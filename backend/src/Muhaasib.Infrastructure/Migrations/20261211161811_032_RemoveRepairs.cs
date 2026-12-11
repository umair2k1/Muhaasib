using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Muhaasib.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class _032_RemoveRepairs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP POLICY IF EXISTS tenant_isolation_policy ON public.repair_job_parts;
                DROP POLICY IF EXISTS tenant_isolation_policy ON public.repair_job_status_history;
                DROP POLICY IF EXISTS tenant_branch_isolation_policy ON public.repair_jobs;
                """);

            migrationBuilder.DropTable(
                name: "repair_job_parts",
                schema: "public");

            migrationBuilder.DropTable(
                name: "repair_job_status_history",
                schema: "public");

            migrationBuilder.DropTable(
                name: "repair_jobs",
                schema: "public");

            migrationBuilder.DropColumn(
                name: "repair_job_id",
                schema: "public",
                table: "sales");

            migrationBuilder.DropColumn(
                name: "estimated_duration_minutes",
                schema: "public",
                table: "products");

            migrationBuilder.DropColumn(
                name: "warranty_days",
                schema: "public",
                table: "products");

            migrationBuilder.Sql("""
                DELETE FROM public.role_permissions WHERE permission_code = 'repairs:manage';

                DELETE FROM public.products
                WHERE category = 'RepairService'
                  AND NOT EXISTS (SELECT 1 FROM public.sale_items WHERE product_id = products.id)
                  AND NOT EXISTS (SELECT 1 FROM public.purchases WHERE product_id = products.id)
                  AND NOT EXISTS (SELECT 1 FROM public.branch_inventory WHERE product_id = products.id);

                ALTER TABLE public.products DROP CONSTRAINT IF EXISTS ck_products_category;
                ALTER TABLE public.products ADD CONSTRAINT ck_products_category CHECK (category IN ('NewPhone','UsedPhone','Accessory'));

                CREATE OR REPLACE FUNCTION public.delete_tenant_data_for_restore(p_tenant_id uuid)
                RETURNS void
                LANGUAGE plpgsql
                SECURITY DEFINER
                AS $$
                BEGIN
                    DELETE FROM public.customer_payments WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.sale_items WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.customer_ledger_entries WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.sales WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.customers WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.supplier_return_items WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.supplier_returns WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.supplier_ledger_entries WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.supplier_transactions WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.suppliers WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.liability_payments WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.liabilities WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.expenses WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.inventory_movements WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.inventory_imeis WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.purchases WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.branch_inventory WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.products WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.refresh_tokens WHERE user_id IN (SELECT id FROM public.users WHERE tenant_id = p_tenant_id);
                    DELETE FROM public.user_role_assignments WHERE user_id IN (SELECT id FROM public.users WHERE tenant_id = p_tenant_id);
                    DELETE FROM public.user_branches WHERE user_id IN (SELECT id FROM public.users WHERE tenant_id = p_tenant_id);
                    DELETE FROM public.role_permissions WHERE role_id IN (SELECT id FROM public.roles WHERE tenant_id = p_tenant_id);
                    DELETE FROM public.roles WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.users WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.settings WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.branches WHERE tenant_id = p_tenant_id;
                END;
                $$;

                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'storeos_app') THEN
                        GRANT EXECUTE ON FUNCTION public.delete_tenant_data_for_restore(uuid) TO storeos_app;
                    END IF;
                END $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "repair_job_id",
                schema: "public",
                table: "sales",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "estimated_duration_minutes",
                schema: "public",
                table: "products",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "warranty_days",
                schema: "public",
                table: "products",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "repair_jobs",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    accessories_received = table.Column<string>(type: "text", nullable: true),
                    advance_paid = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    approval_state = table.Column<string>(type: "text", nullable: true),
                    approval_timestamp = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    approved_cost = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    balance_due = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    cancellation_reason = table.Column<string>(type: "text", nullable: true),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    customer_address = table.Column<string>(type: "text", nullable: true),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: true),
                    customer_name = table.Column<string>(type: "text", nullable: true),
                    customer_notes = table.Column<string>(type: "text", nullable: true),
                    customer_phone = table.Column<string>(type: "text", nullable: true),
                    delivered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    device_brand = table.Column<string>(type: "text", nullable: true),
                    device_condition = table.Column<string>(type: "text", nullable: true),
                    device_model = table.Column<string>(type: "text", nullable: true),
                    device_type = table.Column<string>(type: "text", nullable: true),
                    diagnosis = table.Column<string>(type: "text", nullable: true),
                    discount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    estimated_cost = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    expected_completion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    final_total = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    imei1 = table.Column<string>(type: "text", nullable: true),
                    imei2 = table.Column<string>(type: "text", nullable: true),
                    internal_notes = table.Column<string>(type: "text", nullable: true),
                    invoice_number = table.Column<string>(type: "text", nullable: true),
                    job_number = table.Column<string>(type: "text", nullable: false),
                    labor_charge = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    parts_cost = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    problem_description = table.Column<string>(type: "text", nullable: true),
                    received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    sale_id = table.Column<Guid>(type: "uuid", nullable: true),
                    serial_number = table.Column<string>(type: "text", nullable: true),
                    status = table.Column<string>(type: "text", nullable: false),
                    tax = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    technician = table.Column<string>(type: "text", nullable: true),
                    technician_notes = table.Column<string>(type: "text", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    warranty_until = table.Column<DateOnly>(type: "date", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_repair_jobs", x => x.id);
                    table.CheckConstraint("CK_repair_jobs_status", "status IN ('Received','Diagnosing','WaitingForApproval','WaitingForParts','InRepair','ReadyForPickup','Delivered','Cancelled')");
                });

            migrationBuilder.CreateTable(
                name: "repair_job_parts",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    charge_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    part_name = table.Column<string>(type: "text", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: true),
                    quantity = table.Column<int>(type: "integer", nullable: false),
                    repair_job_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_cost = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_repair_job_parts", x => x.id);
                    table.CheckConstraint("CK_repair_job_parts_quantity", "quantity > 0");
                    table.CheckConstraint("CK_repair_job_parts_status", "status IN ('Reserved','Consumed','Returned')");
                    table.ForeignKey(
                        name: "FK_repair_job_parts_repair_jobs_repair_job_id",
                        column: x => x.repair_job_id,
                        principalSchema: "public",
                        principalTable: "repair_jobs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "repair_job_status_history",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    changed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    from_status = table.Column<string>(type: "text", nullable: true),
                    notes = table.Column<string>(type: "text", nullable: true),
                    repair_job_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    to_status = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_repair_job_status_history", x => x.id);
                    table.ForeignKey(
                        name: "FK_repair_job_status_history_repair_jobs_repair_job_id",
                        column: x => x.repair_job_id,
                        principalSchema: "public",
                        principalTable: "repair_jobs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_repair_job_parts_repair_job_id",
                schema: "public",
                table: "repair_job_parts",
                column: "repair_job_id");

            migrationBuilder.CreateIndex(
                name: "ix_repair_job_parts_tenant_job",
                schema: "public",
                table: "repair_job_parts",
                columns: new[] { "tenant_id", "repair_job_id" });

            migrationBuilder.CreateIndex(
                name: "ix_repair_job_parts_tenant_product",
                schema: "public",
                table: "repair_job_parts",
                columns: new[] { "tenant_id", "product_id" });

            migrationBuilder.CreateIndex(
                name: "IX_repair_job_status_history_repair_job_id",
                schema: "public",
                table: "repair_job_status_history",
                column: "repair_job_id");

            migrationBuilder.CreateIndex(
                name: "ix_repair_job_status_history_tenant_job",
                schema: "public",
                table: "repair_job_status_history",
                columns: new[] { "tenant_id", "repair_job_id" });

            migrationBuilder.CreateIndex(
                name: "ix_repair_jobs_tenant_branch_customer",
                schema: "public",
                table: "repair_jobs",
                columns: new[] { "tenant_id", "branch_id", "customer_id" });

            migrationBuilder.CreateIndex(
                name: "ix_repair_jobs_tenant_branch_status",
                schema: "public",
                table: "repair_jobs",
                columns: new[] { "tenant_id", "branch_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_repair_jobs_tenant_job_number",
                schema: "public",
                table: "repair_jobs",
                columns: new[] { "tenant_id", "job_number" },
                unique: true);
        }
    }
}
