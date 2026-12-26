using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Muhaasib.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class _066_PurchaseInvoices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "allocated_non_creditable_tax",
                schema: "public",
                table: "purchases",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "cgst",
                schema: "public",
                table: "purchases",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "creditable_tax",
                schema: "public",
                table: "purchases",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "gst_rate",
                schema: "public",
                table: "purchases",
                type: "numeric(5,2)",
                precision: 5,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "hsn_code",
                schema: "public",
                table: "purchases",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "igst",
                schema: "public",
                table: "purchases",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<bool>(
                name: "is_tax_creditable",
                schema: "public",
                table: "purchases",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<decimal>(
                name: "line_discount",
                schema: "public",
                table: "purchases",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "line_non_creditable_tax",
                schema: "public",
                table: "purchases",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "line_number",
                schema: "public",
                table: "purchases",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<decimal>(
                name: "line_subtotal",
                schema: "public",
                table: "purchases",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<Guid>(
                name: "purchase_invoice_id",
                schema: "public",
                table: "purchases",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<decimal>(
                name: "sgst",
                schema: "public",
                table: "purchases",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateTable(
                name: "purchase_invoices",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    supplier_id = table.Column<Guid>(type: "uuid", nullable: true),
                    supplier_name = table.Column<string>(type: "text", nullable: true),
                    supplier_phone = table.Column<string>(type: "text", nullable: true),
                    supplier_address = table.Column<string>(type: "text", nullable: true),
                    supplier_gstin = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    seller_name = table.Column<string>(type: "text", nullable: true),
                    seller_phone = table.Column<string>(type: "text", nullable: true),
                    seller_address = table.Column<string>(type: "text", nullable: true),
                    supplier_invoice_no = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    normalized_supplier_invoice_no = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    financial_year = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    purchase_date = table.Column<DateOnly>(type: "date", nullable: false),
                    document_classification = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false, defaultValue: "UNBILLED"),
                    place_of_supply_state_code = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: true),
                    is_inter_state = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    import_batch_id = table.Column<Guid>(type: "uuid", nullable: true),
                    subtotal = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false, defaultValue: 0m),
                    line_discount_total = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false, defaultValue: 0m),
                    freight = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false, defaultValue: 0m),
                    purchase_discount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false, defaultValue: 0m),
                    non_creditable_tax = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false, defaultValue: 0m),
                    other_adjustments = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false, defaultValue: 0m),
                    creditable_tax_total = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false, defaultValue: 0m),
                    line_non_creditable_tax_total = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false, defaultValue: 0m),
                    non_creditable_tax_total = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false, defaultValue: 0m),
                    total_tax = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false, defaultValue: 0m),
                    total_cgst = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false, defaultValue: 0m),
                    total_sgst = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false, defaultValue: 0m),
                    total_igst = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false, defaultValue: 0m),
                    total_landed_cost = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false, defaultValue: 0m),
                    total_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false, defaultValue: 0m),
                    printed_bill_total = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    round_off_variance = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    amount_paid = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false, defaultValue: 0m),
                    outstanding_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false, defaultValue: 0m),
                    payment_mode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false, defaultValue: "Credit"),
                    payment_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    supplier_payment_approval_request_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reclassified_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reclassified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    reclassification_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    duplicate_override_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    duplicate_override_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    duplicate_override_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    operation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_purchase_invoices", x => x.id);
                    table.CheckConstraint("ck_purchase_invoices_amounts", "subtotal >= 0 AND line_discount_total >= 0 AND freight >= 0 AND purchase_discount >= 0 AND non_creditable_tax >= 0 AND creditable_tax_total >= 0 AND line_non_creditable_tax_total >= 0 AND non_creditable_tax_total >= 0 AND total_tax >= 0 AND total_cgst >= 0 AND total_sgst >= 0 AND total_igst >= 0 AND total_landed_cost >= 0 AND total_amount >= 0 AND (printed_bill_total IS NULL OR printed_bill_total >= 0) AND amount_paid >= 0 AND outstanding_amount >= 0 AND amount_paid <= total_amount AND outstanding_amount = total_amount - amount_paid");
                    table.CheckConstraint("ck_purchase_invoices_document_classification", "document_classification IN ('INVOICED', 'UNBILLED')");
                    table.CheckConstraint("ck_purchase_invoices_duplicate_override", "(duplicate_override_by_user_id IS NULL AND duplicate_override_at IS NULL AND duplicate_override_reason IS NULL) OR (duplicate_override_by_user_id IS NOT NULL AND duplicate_override_at IS NOT NULL AND char_length(btrim(COALESCE(duplicate_override_reason, ''))) > 0)");
                    table.CheckConstraint("ck_purchase_invoices_invoiced_requires_no", "document_classification <> 'INVOICED' OR char_length(btrim(COALESCE(supplier_invoice_no, ''))) > 0");
                    table.CheckConstraint("ck_purchase_invoices_payment_mode", "payment_mode IN ('Cash', 'UPI', 'BankTransfer', 'Cheque', 'Credit')");
                    table.CheckConstraint("ck_purchase_invoices_payment_mode_consistency", "(amount_paid = 0 AND payment_mode = 'Credit') OR (amount_paid > 0 AND payment_mode <> 'Credit')");
                    table.ForeignKey(
                        name: "FK_purchase_invoices_approval_requests_supplier_payment_approv~",
                        column: x => x.supplier_payment_approval_request_id,
                        principalSchema: "public",
                        principalTable: "approval_requests",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_purchase_invoices_branches_branch_id",
                        column: x => x.branch_id,
                        principalSchema: "public",
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_purchase_invoices_suppliers_supplier_id",
                        column: x => x.supplier_id,
                        principalSchema: "public",
                        principalTable: "suppliers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_purchase_invoices_users_duplicate_override_by_user_id",
                        column: x => x.duplicate_override_by_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_purchase_invoices_users_reclassified_by_user_id",
                        column: x => x.reclassified_by_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            // Backfill every existing single-row purchase into a 1-line purchase_invoices header
            // preserving the exact ID so document_attachments, SupplierTransaction refs, and approvals stay linked.
            // If a pre-#122 tenant recorded multiple lines with the same (supplier, invoice_no, FY), rows after
            // the first are marked with legacy backfill metadata so the partial unique index applies cleanly.
            migrationBuilder.Sql(@"
                WITH normalized AS (
                    SELECT
                        p.*,
                        NULLIF(btrim(p.supplier_invoice_no), '') AS trimmed_invoice_no,
                        CASE
                            WHEN NULLIF(btrim(p.supplier_invoice_no), '') IS NULL THEN NULL
                            ELSE upper(regexp_replace(btrim(p.supplier_invoice_no), '\s+', ' ', 'g'))
                        END AS norm_invoice_no,
                        CASE
                            WHEN p.document_classification = 'INVOICED'
                                 AND NULLIF(btrim(COALESCE(p.supplier_invoice_no, '')), '') IS NOT NULL
                                THEN 'INVOICED'
                            ELSE 'UNBILLED'
                        END AS safe_classification,
                        lpad(((CASE WHEN EXTRACT(MONTH FROM p.purchase_date) >= 4
                                    THEN EXTRACT(YEAR FROM p.purchase_date)::int
                                    ELSE EXTRACT(YEAR FROM p.purchase_date)::int - 1 END) % 100)::text, 2, '0')
                        || '-' ||
                        lpad((((CASE WHEN EXTRACT(MONTH FROM p.purchase_date) >= 4
                                     THEN EXTRACT(YEAR FROM p.purchase_date)::int
                                     ELSE EXTRACT(YEAR FROM p.purchase_date)::int - 1 END) + 1) % 100)::text, 2, '0') AS fy,
                        ROUND(p.qty * p.purchase_rate, 2) AS computed_subtotal
                    FROM public.purchases p
                ),
                ranked AS (
                    SELECT
                        n.*,
                        CASE
                            WHEN n.supplier_id IS NOT NULL
                                 AND n.safe_classification = 'INVOICED'
                                 AND n.norm_invoice_no IS NOT NULL
                                 AND n.import_batch_id IS NULL
                                THEN ROW_NUMBER() OVER (
                                    PARTITION BY n.tenant_id, n.supplier_id, n.norm_invoice_no, n.fy
                                    ORDER BY n.created_at ASC, n.id ASC
                                )
                            ELSE 1
                        END AS dup_rn
                    FROM normalized n
                )
                INSERT INTO public.purchase_invoices (
                    id, tenant_id, branch_id,
                    supplier_id, supplier_name, supplier_phone, supplier_address, supplier_gstin,
                    seller_name, seller_phone, seller_address,
                    supplier_invoice_no, normalized_supplier_invoice_no, financial_year,
                    purchase_date, document_classification, place_of_supply_state_code, is_inter_state, import_batch_id,
                    subtotal, line_discount_total, freight, purchase_discount, non_creditable_tax, other_adjustments,
                    creditable_tax_total, line_non_creditable_tax_total, non_creditable_tax_total, total_tax,
                    total_cgst, total_sgst, total_igst, total_landed_cost, total_amount,
                    printed_bill_total, round_off_variance,
                    amount_paid, outstanding_amount, payment_mode, payment_account_id,
                    supplier_payment_approval_request_id,
                    reclassified_by_user_id, reclassified_at, reclassification_reason,
                    duplicate_override_by_user_id, duplicate_override_at, duplicate_override_reason,
                    created_by, created_at, device_id, operation_id
                )
                SELECT
                    r.id, r.tenant_id, r.branch_id,
                    r.supplier_id, r.supplier_name, r.supplier_phone, r.supplier_address, NULL,
                    r.seller_name, r.seller_phone, r.seller_address,
                    r.trimmed_invoice_no, r.norm_invoice_no, r.fy,
                    r.purchase_date, r.safe_classification, NULL, false, r.import_batch_id,
                    r.computed_subtotal, 0, r.freight, r.purchase_discount, r.non_creditable_tax, r.other_adjustments,
                    0, 0, r.non_creditable_tax, r.non_creditable_tax,
                    0, 0, 0, r.total_landed_cost, r.total_amount,
                    NULL, NULL,
                    r.amount_paid, r.outstanding_amount, r.payment_mode, r.payment_account_id,
                    r.supplier_payment_approval_request_id,
                    r.reclassified_by_user_id, r.reclassified_at, r.reclassification_reason,
                    CASE WHEN r.dup_rn > 1 THEN r.created_by ELSE NULL END,
                    CASE WHEN r.dup_rn > 1 THEN r.created_at ELSE NULL END,
                    CASE WHEN r.dup_rn > 1 THEN 'Backfilled legacy product-wise entry (pre-#122 migration)' ELSE NULL END,
                    r.created_by, r.created_at, r.device_id, r.operation_id
                FROM ranked r
                ON CONFLICT (id) DO NOTHING;

                UPDATE public.purchases
                SET purchase_invoice_id = id,
                    line_number = 1,
                    line_discount = 0,
                    line_subtotal = ROUND(qty * purchase_rate, 2),
                    allocated_non_creditable_tax = non_creditable_tax
                WHERE purchase_invoice_id = '00000000-0000-0000-0000-000000000000'::uuid;
            ");

            migrationBuilder.CreateIndex(
                name: "IX_purchases_purchase_invoice_id",
                schema: "public",
                table: "purchases",
                column: "purchase_invoice_id");

            migrationBuilder.CreateIndex(
                name: "ix_purchases_tenant_invoice_line",
                schema: "public",
                table: "purchases",
                columns: new[] { "tenant_id", "purchase_invoice_id", "line_number" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_purchases_line_amounts",
                schema: "public",
                table: "purchases",
                sql: "line_discount >= 0 AND line_subtotal >= 0 AND gst_rate >= 0 AND gst_rate <= 100 AND cgst >= 0 AND sgst >= 0 AND igst >= 0 AND creditable_tax >= 0 AND line_non_creditable_tax >= 0 AND allocated_non_creditable_tax >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_purchases_line_number",
                schema: "public",
                table: "purchases",
                sql: "line_number >= 1");

            migrationBuilder.CreateIndex(
                name: "IX_purchase_invoices_branch_id",
                schema: "public",
                table: "purchase_invoices",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "IX_purchase_invoices_duplicate_override_by_user_id",
                schema: "public",
                table: "purchase_invoices",
                column: "duplicate_override_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_purchase_invoices_reclassified_by_user_id",
                schema: "public",
                table: "purchase_invoices",
                column: "reclassified_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_purchase_invoices_supplier_id",
                schema: "public",
                table: "purchase_invoices",
                column: "supplier_id");

            migrationBuilder.CreateIndex(
                name: "ix_purchase_invoices_tenant_branch_date",
                schema: "public",
                table: "purchase_invoices",
                columns: new[] { "tenant_id", "branch_id", "purchase_date" });

            migrationBuilder.CreateIndex(
                name: "ix_purchase_invoices_tenant_doc_class_date",
                schema: "public",
                table: "purchase_invoices",
                columns: new[] { "tenant_id", "document_classification", "purchase_date" });

            migrationBuilder.CreateIndex(
                name: "ix_purchase_invoices_tenant_supplier_date",
                schema: "public",
                table: "purchase_invoices",
                columns: new[] { "tenant_id", "supplier_id", "purchase_date" });

            migrationBuilder.CreateIndex(
                name: "ux_purchase_invoices_supplier_invoice_fy",
                schema: "public",
                table: "purchase_invoices",
                columns: new[] { "tenant_id", "supplier_id", "normalized_supplier_invoice_no", "financial_year" },
                unique: true,
                filter: "supplier_id IS NOT NULL AND document_classification = 'INVOICED' AND normalized_supplier_invoice_no IS NOT NULL AND duplicate_override_by_user_id IS NULL AND import_batch_id IS NULL");

            migrationBuilder.CreateIndex(
                name: "ux_purchase_invoices_supplier_payment_approval_request_id",
                schema: "public",
                table: "purchase_invoices",
                column: "supplier_payment_approval_request_id",
                unique: true,
                filter: "supplier_payment_approval_request_id IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_purchases_purchase_invoices_purchase_invoice_id",
                schema: "public",
                table: "purchases",
                column: "purchase_invoice_id",
                principalSchema: "public",
                principalTable: "purchase_invoices",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.Sql(@"
                ALTER TABLE public.purchase_invoices ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.purchase_invoices FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_branch_isolation_policy ON public.purchase_invoices
                    USING (
                        tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid
                        AND (
                            COALESCE(NULLIF(current_setting('app.all_branches', true), ''), 'false') = 'true'
                            OR branch_id = ANY (string_to_array(NULLIF(current_setting('app.branch_ids', true), ''), ',')::uuid[])
                        )
                    )
                    WITH CHECK (
                        tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid
                        AND (
                            COALESCE(NULLIF(current_setting('app.all_branches', true), ''), 'false') = 'true'
                            OR branch_id = ANY (string_to_array(NULLIF(current_setting('app.branch_ids', true), ''), ',')::uuid[])
                        )
                    );

                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'storeos_app') THEN
                        GRANT SELECT, INSERT, UPDATE ON public.purchase_invoices TO storeos_app;
                        REVOKE DELETE, TRUNCATE ON public.purchase_invoices FROM storeos_app;
                    END IF;
                END $$;
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP POLICY IF EXISTS tenant_branch_isolation_policy ON public.purchase_invoices;");

            migrationBuilder.DropForeignKey(
                name: "FK_purchases_purchase_invoices_purchase_invoice_id",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropTable(
                name: "purchase_invoices",
                schema: "public");

            migrationBuilder.DropIndex(
                name: "IX_purchases_purchase_invoice_id",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropIndex(
                name: "ix_purchases_tenant_invoice_line",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropCheckConstraint(
                name: "ck_purchases_line_amounts",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropCheckConstraint(
                name: "ck_purchases_line_number",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropColumn(
                name: "allocated_non_creditable_tax",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropColumn(
                name: "cgst",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropColumn(
                name: "creditable_tax",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropColumn(
                name: "gst_rate",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropColumn(
                name: "hsn_code",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropColumn(
                name: "igst",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropColumn(
                name: "is_tax_creditable",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropColumn(
                name: "line_discount",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropColumn(
                name: "line_non_creditable_tax",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropColumn(
                name: "line_number",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropColumn(
                name: "line_subtotal",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropColumn(
                name: "purchase_invoice_id",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropColumn(
                name: "sgst",
                schema: "public",
                table: "purchases");
        }
    }
}
