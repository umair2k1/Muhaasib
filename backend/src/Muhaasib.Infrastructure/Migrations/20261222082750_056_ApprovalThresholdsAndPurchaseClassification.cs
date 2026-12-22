using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Muhaasib.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class _056_ApprovalThresholdsAndPurchaseClassification : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "approval_request_id",
                schema: "public",
                table: "supplier_transactions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "document_classification",
                schema: "public",
                table: "purchases",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "UNBILLED");

            migrationBuilder.AddColumn<string>(
                name: "reclassification_reason",
                schema: "public",
                table: "purchases",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "reclassified_at",
                schema: "public",
                table: "purchases",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "reclassified_by_user_id",
                schema: "public",
                table: "purchases",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "supplier_payment_approval_request_id",
                schema: "public",
                table: "purchases",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                schema: "public",
                table: "purchases",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.AddColumn<Guid>(
                name: "approval_request_id",
                schema: "public",
                table: "expenses",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "approval_thresholds",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    operation_type = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    worker_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    threshold_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    updated_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_approval_thresholds", x => x.id);
                    table.CheckConstraint("ck_approval_thresholds_amount", "threshold_amount >= 0");
                    table.CheckConstraint("ck_approval_thresholds_operation_type", "operation_type IN ('ExpenseThreshold', 'SupplierPaymentThreshold')");
                    table.ForeignKey(
                        name: "FK_approval_thresholds_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "public",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_approval_thresholds_users_updated_by_user_id",
                        column: x => x.updated_by_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_approval_thresholds_users_worker_user_id",
                        column: x => x.worker_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ux_supplier_transactions_approval_request_id",
                schema: "public",
                table: "supplier_transactions",
                column: "approval_request_id",
                unique: true,
                filter: "approval_request_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_purchases_reclassified_by_user_id",
                schema: "public",
                table: "purchases",
                column: "reclassified_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_purchases_tenant_doc_class_date",
                schema: "public",
                table: "purchases",
                columns: new[] { "tenant_id", "document_classification", "purchase_date" });

            migrationBuilder.CreateIndex(
                name: "ux_purchases_supplier_payment_approval_request_id",
                schema: "public",
                table: "purchases",
                column: "supplier_payment_approval_request_id",
                unique: true,
                filter: "supplier_payment_approval_request_id IS NOT NULL");

            migrationBuilder.Sql(@"
                UPDATE public.purchases
                SET document_classification = CASE
                    WHEN supplier_invoice_no IS NOT NULL AND btrim(supplier_invoice_no) <> '' THEN 'INVOICED'
                    ELSE 'UNBILLED'
                END;
            ");

            migrationBuilder.AddCheckConstraint(
                name: "ck_purchases_document_classification",
                schema: "public",
                table: "purchases",
                sql: "document_classification IN ('INVOICED', 'UNBILLED')");

            migrationBuilder.CreateIndex(
                name: "ux_expenses_approval_request_id",
                schema: "public",
                table: "expenses",
                column: "approval_request_id",
                unique: true,
                filter: "approval_request_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_approval_thresholds_tenant_op",
                schema: "public",
                table: "approval_thresholds",
                columns: new[] { "tenant_id", "operation_type" });

            migrationBuilder.CreateIndex(
                name: "IX_approval_thresholds_updated_by_user_id",
                schema: "public",
                table: "approval_thresholds",
                column: "updated_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_approval_thresholds_worker_user_id",
                schema: "public",
                table: "approval_thresholds",
                column: "worker_user_id");

            migrationBuilder.AddForeignKey(
                name: "FK_expenses_approval_requests_approval_request_id",
                schema: "public",
                table: "expenses",
                column: "approval_request_id",
                principalSchema: "public",
                principalTable: "approval_requests",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_purchases_approval_requests_supplier_payment_approval_reque~",
                schema: "public",
                table: "purchases",
                column: "supplier_payment_approval_request_id",
                principalSchema: "public",
                principalTable: "approval_requests",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_purchases_users_reclassified_by_user_id",
                schema: "public",
                table: "purchases",
                column: "reclassified_by_user_id",
                principalSchema: "public",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_supplier_transactions_approval_requests_approval_request_id",
                schema: "public",
                table: "supplier_transactions",
                column: "approval_request_id",
                principalSchema: "public",
                principalTable: "approval_requests",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.Sql(@"
                CREATE UNIQUE INDEX IF NOT EXISTS ux_approval_thresholds_scope
                    ON public.approval_thresholds (
                        tenant_id,
                        operation_type,
                        COALESCE(worker_user_id, '00000000-0000-0000-0000-000000000000'::uuid)
                    );

                ALTER TABLE public.approval_thresholds ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.approval_thresholds FORCE ROW LEVEL SECURITY;

                CREATE POLICY tenant_isolation_policy ON public.approval_thresholds
                    USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'storeos_app') THEN
                        GRANT SELECT, INSERT, UPDATE, DELETE ON public.approval_thresholds TO storeos_app;
                    END IF;
                END $$;
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_expenses_approval_requests_approval_request_id",
                schema: "public",
                table: "expenses");

            migrationBuilder.DropForeignKey(
                name: "FK_purchases_approval_requests_supplier_payment_approval_reque~",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropForeignKey(
                name: "FK_purchases_users_reclassified_by_user_id",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropForeignKey(
                name: "FK_supplier_transactions_approval_requests_approval_request_id",
                schema: "public",
                table: "supplier_transactions");

            migrationBuilder.Sql(@"
                DROP POLICY IF EXISTS tenant_isolation_policy ON public.approval_thresholds;
                DROP INDEX IF EXISTS public.ux_approval_thresholds_scope;
            ");

            migrationBuilder.DropTable(
                name: "approval_thresholds",
                schema: "public");

            migrationBuilder.DropIndex(
                name: "ux_supplier_transactions_approval_request_id",
                schema: "public",
                table: "supplier_transactions");

            migrationBuilder.DropIndex(
                name: "IX_purchases_reclassified_by_user_id",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropIndex(
                name: "ix_purchases_tenant_doc_class_date",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropIndex(
                name: "ux_purchases_supplier_payment_approval_request_id",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropCheckConstraint(
                name: "ck_purchases_document_classification",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropIndex(
                name: "ux_expenses_approval_request_id",
                schema: "public",
                table: "expenses");

            migrationBuilder.DropColumn(
                name: "approval_request_id",
                schema: "public",
                table: "supplier_transactions");

            migrationBuilder.DropColumn(
                name: "document_classification",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropColumn(
                name: "reclassification_reason",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropColumn(
                name: "reclassified_at",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropColumn(
                name: "reclassified_by_user_id",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropColumn(
                name: "supplier_payment_approval_request_id",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropColumn(
                name: "xmin",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropColumn(
                name: "approval_request_id",
                schema: "public",
                table: "expenses");
        }
    }
}
