using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Muhaasib.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class _065_GstDocumentsIgstCreditDebitNotes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_sales_tenant_due_date",
                schema: "public",
                table: "sales");

            migrationBuilder.DropCheckConstraint(
                name: "ck_document_attachments_document_kind",
                schema: "public",
                table: "document_attachments");

            migrationBuilder.DropCheckConstraint(
                name: "ck_document_attachments_owner_kind_pair",
                schema: "public",
                table: "document_attachments");

            migrationBuilder.DropCheckConstraint(
                name: "ck_document_attachments_owner_type",
                schema: "public",
                table: "document_attachments");

            migrationBuilder.AddColumn<string>(
                name: "gstin",
                schema: "public",
                table: "suppliers",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "place_of_supply_state_code",
                schema: "public",
                table: "sales",
                type: "character varying(2)",
                maxLength: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "total_igst",
                schema: "public",
                table: "sales",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "gst_rate_snapshot",
                schema: "public",
                table: "sale_items",
                type: "numeric(5,2)",
                precision: 5,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "igst",
                schema: "public",
                table: "sale_items",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateTable(
                name: "credit_notes",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    credit_note_number = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    credit_note_date = table.Column<DateOnly>(type: "date", nullable: false),
                    original_sale_id = table.Column<Guid>(type: "uuid", nullable: true),
                    original_invoice_number = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    sale_exchange_id = table.Column<Guid>(type: "uuid", nullable: true),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: true),
                    customer_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    customer_gstin = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    place_of_supply_state_code = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: true),
                    is_inter_state = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    is_no_bill_return = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    no_bill_approval_request_id = table.Column<Guid>(type: "uuid", nullable: true),
                    evidence_notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    total_taxable = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    total_cgst = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    total_sgst = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    total_igst = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false, defaultValue: 0m),
                    grand_total = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    operation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_credit_notes", x => x.id);
                    table.CheckConstraint("ck_credit_notes_amounts", "total_taxable >= 0 AND total_cgst >= 0 AND total_sgst >= 0 AND total_igst >= 0 AND grand_total > 0");
                    table.CheckConstraint("ck_credit_notes_no_bill_rules", "(is_no_bill_return = false AND original_sale_id IS NOT NULL) OR (is_no_bill_return = true AND original_sale_id IS NULL AND no_bill_approval_request_id IS NOT NULL AND char_length(btrim(COALESCE(evidence_notes, ''))) > 0)");
                    table.ForeignKey(
                        name: "FK_credit_notes_approval_requests_no_bill_approval_request_id",
                        column: x => x.no_bill_approval_request_id,
                        principalSchema: "public",
                        principalTable: "approval_requests",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_credit_notes_branches_branch_id",
                        column: x => x.branch_id,
                        principalSchema: "public",
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_credit_notes_customers_customer_id",
                        column: x => x.customer_id,
                        principalSchema: "public",
                        principalTable: "customers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_credit_notes_sale_exchanges_sale_exchange_id",
                        column: x => x.sale_exchange_id,
                        principalSchema: "public",
                        principalTable: "sale_exchanges",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_credit_notes_sales_original_sale_id",
                        column: x => x.original_sale_id,
                        principalSchema: "public",
                        principalTable: "sales",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "debit_notes",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    debit_note_number = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    debit_note_date = table.Column<DateOnly>(type: "date", nullable: false),
                    supplier_return_id = table.Column<Guid>(type: "uuid", nullable: false),
                    purchase_id = table.Column<Guid>(type: "uuid", nullable: true),
                    supplier_invoice_number = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    supplier_id = table.Column<Guid>(type: "uuid", nullable: false),
                    supplier_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    supplier_gstin = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    supplier_phone = table.Column<string>(type: "text", nullable: true),
                    supplier_address = table.Column<string>(type: "text", nullable: true),
                    place_of_supply_state_code = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: true),
                    is_inter_state = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    settlement_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    total_qty = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    total_taxable = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    total_cgst = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    total_sgst = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    total_igst = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false, defaultValue: 0m),
                    grand_total = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    operation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_debit_notes", x => x.id);
                    table.CheckConstraint("ck_debit_notes_amounts", "total_qty > 0 AND total_taxable >= 0 AND total_cgst >= 0 AND total_sgst >= 0 AND total_igst >= 0 AND grand_total > 0");
                    table.CheckConstraint("ck_debit_notes_settlement_type", "settlement_type IN ('PayableDeduction', 'CashRefund', 'PendingCredit')");
                    table.ForeignKey(
                        name: "FK_debit_notes_branches_branch_id",
                        column: x => x.branch_id,
                        principalSchema: "public",
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_debit_notes_purchases_purchase_id",
                        column: x => x.purchase_id,
                        principalSchema: "public",
                        principalTable: "purchases",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_debit_notes_supplier_returns_supplier_return_id",
                        column: x => x.supplier_return_id,
                        principalSchema: "public",
                        principalTable: "supplier_returns",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_debit_notes_suppliers_supplier_id",
                        column: x => x.supplier_id,
                        principalSchema: "public",
                        principalTable: "suppliers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "delivery_challans",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    challan_number = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    challan_date = table.Column<DateOnly>(type: "date", nullable: false),
                    challan_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: true),
                    recipient_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    recipient_gstin = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    recipient_address = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    place_of_supply_state_code = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: true),
                    vehicle_number = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    transporter_name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    total_qty = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    declared_value = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "Issued"),
                    converted_sale_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    operation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_delivery_challans", x => x.id);
                    table.CheckConstraint("ck_delivery_challans_status", "status IN ('Issued', 'Converted', 'Cancelled')");
                    table.CheckConstraint("ck_delivery_challans_totals", "total_qty >= 0 AND declared_value >= 0");
                    table.CheckConstraint("ck_delivery_challans_type", "challan_type IN ('OnApproval', 'JobWork', 'Transfer', 'SupplyBeforeInvoice', 'Other')");
                    table.ForeignKey(
                        name: "FK_delivery_challans_branches_branch_id",
                        column: x => x.branch_id,
                        principalSchema: "public",
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_delivery_challans_customers_customer_id",
                        column: x => x.customer_id,
                        principalSchema: "public",
                        principalTable: "customers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_delivery_challans_sales_converted_sale_id",
                        column: x => x.converted_sale_id,
                        principalSchema: "public",
                        principalTable: "sales",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "payment_receipts",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    receipt_number = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    receipt_date = table.Column<DateOnly>(type: "date", nullable: false),
                    customer_payment_id = table.Column<Guid>(type: "uuid", nullable: true),
                    customer_account_payment_id = table.Column<Guid>(type: "uuid", nullable: true),
                    sale_id = table.Column<Guid>(type: "uuid", nullable: true),
                    invoice_number = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: true),
                    customer_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    payment_mode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    operation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payment_receipts", x => x.id);
                    table.CheckConstraint("ck_payment_receipts_amount", "amount > 0");
                    table.CheckConstraint("ck_payment_receipts_source", "(customer_payment_id IS NOT NULL AND customer_account_payment_id IS NULL) OR (customer_payment_id IS NULL AND customer_account_payment_id IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_payment_receipts_branches_branch_id",
                        column: x => x.branch_id,
                        principalSchema: "public",
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_payment_receipts_customer_account_payments_customer_account~",
                        column: x => x.customer_account_payment_id,
                        principalSchema: "public",
                        principalTable: "customer_account_payments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_payment_receipts_customer_payments_customer_payment_id",
                        column: x => x.customer_payment_id,
                        principalSchema: "public",
                        principalTable: "customer_payments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_payment_receipts_customers_customer_id",
                        column: x => x.customer_id,
                        principalSchema: "public",
                        principalTable: "customers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_payment_receipts_sales_sale_id",
                        column: x => x.sale_id,
                        principalSchema: "public",
                        principalTable: "sales",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "credit_note_items",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    credit_note_id = table.Column<Guid>(type: "uuid", nullable: false),
                    original_sale_item_id = table.Column<Guid>(type: "uuid", nullable: true),
                    product_id = table.Column<Guid>(type: "uuid", nullable: true),
                    product_variant_id = table.Column<Guid>(type: "uuid", nullable: true),
                    item_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    category = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    hsn_snapshot = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    gst_rate = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false, defaultValue: 0m),
                    qty = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    unit_price = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    taxable = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    cgst = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    sgst = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    igst = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false, defaultValue: 0m),
                    line_total = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    is_damaged = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    imei = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_credit_note_items", x => x.id);
                    table.CheckConstraint("ck_credit_note_items_qty_amounts", "qty > 0 AND unit_price >= 0 AND gst_rate >= 0 AND taxable >= 0 AND cgst >= 0 AND sgst >= 0 AND igst >= 0 AND line_total >= 0");
                    table.ForeignKey(
                        name: "FK_credit_note_items_credit_notes_credit_note_id",
                        column: x => x.credit_note_id,
                        principalSchema: "public",
                        principalTable: "credit_notes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_credit_note_items_products_product_id",
                        column: x => x.product_id,
                        principalSchema: "public",
                        principalTable: "products",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "debit_note_items",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    debit_note_id = table.Column<Guid>(type: "uuid", nullable: false),
                    supplier_return_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: true),
                    item_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    hsn_snapshot = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    gst_rate = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false, defaultValue: 0m),
                    qty = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    return_rate = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    taxable = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    cgst = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    sgst = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    igst = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false, defaultValue: 0m),
                    line_total = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    imei_numbers = table.Column<string[]>(type: "text[]", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_debit_note_items", x => x.id);
                    table.CheckConstraint("ck_debit_note_items_qty_amounts", "qty > 0 AND return_rate >= 0 AND gst_rate >= 0 AND taxable >= 0 AND cgst >= 0 AND sgst >= 0 AND igst >= 0 AND line_total >= 0");
                    table.ForeignKey(
                        name: "FK_debit_note_items_debit_notes_debit_note_id",
                        column: x => x.debit_note_id,
                        principalSchema: "public",
                        principalTable: "debit_notes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_debit_note_items_products_product_id",
                        column: x => x.product_id,
                        principalSchema: "public",
                        principalTable: "products",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "delivery_challan_items",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    delivery_challan_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: true),
                    product_variant_id = table.Column<Guid>(type: "uuid", nullable: true),
                    item_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    hsn_snapshot = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    qty = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    unit_value = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    line_total = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    imei = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_delivery_challan_items", x => x.id);
                    table.CheckConstraint("ck_delivery_challan_items_qty_value", "qty > 0 AND unit_value >= 0 AND line_total >= 0");
                    table.ForeignKey(
                        name: "FK_delivery_challan_items_delivery_challans_delivery_challan_id",
                        column: x => x.delivery_challan_id,
                        principalSchema: "public",
                        principalTable: "delivery_challans",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_delivery_challan_items_products_product_id",
                        column: x => x.product_id,
                        principalSchema: "public",
                        principalTable: "products",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_sales_tenant_due_date",
                schema: "public",
                table: "sales",
                columns: new[] { "tenant_id", "due_date" },
                filter: "due_date IS NOT NULL AND status = 'Active' AND invoice_type IN ('TaxInvoice','BillOfSupply')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_document_attachments_document_kind",
                schema: "public",
                table: "document_attachments",
                sql: "document_kind IN ('PURCHASE_INVOICE','EXPENSE_RECEIPT','GENERATED_INVOICE_PDF','GENERATED_SUPPLIER_RETURN_PDF','GENERATED_CREDIT_NOTE_PDF','GENERATED_DEBIT_NOTE_PDF','GENERATED_DELIVERY_CHALLAN_PDF','GENERATED_PAYMENT_RECEIPT_PDF','REPORT_ARCHIVE')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_document_attachments_owner_kind_pair",
                schema: "public",
                table: "document_attachments",
                sql: "(owner_type = 'PURCHASE' AND document_kind = 'PURCHASE_INVOICE') OR (owner_type = 'EXPENSE' AND document_kind = 'EXPENSE_RECEIPT') OR (owner_type = 'SALE_INVOICE' AND document_kind = 'GENERATED_INVOICE_PDF') OR (owner_type = 'SUPPLIER_RETURN' AND document_kind = 'GENERATED_SUPPLIER_RETURN_PDF') OR (owner_type = 'CREDIT_NOTE' AND document_kind = 'GENERATED_CREDIT_NOTE_PDF') OR (owner_type = 'DEBIT_NOTE' AND document_kind = 'GENERATED_DEBIT_NOTE_PDF') OR (owner_type = 'DELIVERY_CHALLAN' AND document_kind = 'GENERATED_DELIVERY_CHALLAN_PDF') OR (owner_type = 'PAYMENT_RECEIPT' AND document_kind = 'GENERATED_PAYMENT_RECEIPT_PDF') OR (owner_type = 'REPORT' AND document_kind = 'REPORT_ARCHIVE')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_document_attachments_owner_type",
                schema: "public",
                table: "document_attachments",
                sql: "owner_type IN ('PURCHASE','EXPENSE','SALE_INVOICE','SUPPLIER_RETURN','CREDIT_NOTE','DEBIT_NOTE','DELIVERY_CHALLAN','PAYMENT_RECEIPT','REPORT')");

            migrationBuilder.CreateIndex(
                name: "ix_credit_note_items_cn",
                schema: "public",
                table: "credit_note_items",
                columns: new[] { "tenant_id", "credit_note_id" });

            migrationBuilder.CreateIndex(
                name: "IX_credit_note_items_credit_note_id",
                schema: "public",
                table: "credit_note_items",
                column: "credit_note_id");

            migrationBuilder.CreateIndex(
                name: "IX_credit_note_items_product_id",
                schema: "public",
                table: "credit_note_items",
                column: "product_id");

            migrationBuilder.CreateIndex(
                name: "IX_credit_notes_branch_id",
                schema: "public",
                table: "credit_notes",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "IX_credit_notes_customer_id",
                schema: "public",
                table: "credit_notes",
                column: "customer_id");

            migrationBuilder.CreateIndex(
                name: "IX_credit_notes_no_bill_approval_request_id",
                schema: "public",
                table: "credit_notes",
                column: "no_bill_approval_request_id");

            migrationBuilder.CreateIndex(
                name: "IX_credit_notes_original_sale_id",
                schema: "public",
                table: "credit_notes",
                column: "original_sale_id");

            migrationBuilder.CreateIndex(
                name: "IX_credit_notes_sale_exchange_id",
                schema: "public",
                table: "credit_notes",
                column: "sale_exchange_id");

            migrationBuilder.CreateIndex(
                name: "ix_credit_notes_tenant_approval",
                schema: "public",
                table: "credit_notes",
                columns: new[] { "tenant_id", "no_bill_approval_request_id" },
                unique: true,
                filter: "no_bill_approval_request_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_credit_notes_tenant_branch_date",
                schema: "public",
                table: "credit_notes",
                columns: new[] { "tenant_id", "branch_id", "credit_note_date" });

            migrationBuilder.CreateIndex(
                name: "ix_credit_notes_tenant_original_sale",
                schema: "public",
                table: "credit_notes",
                columns: new[] { "tenant_id", "original_sale_id" },
                filter: "original_sale_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "uq_credit_notes_tenant_number",
                schema: "public",
                table: "credit_notes",
                columns: new[] { "tenant_id", "credit_note_number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_debit_note_items_debit_note_id",
                schema: "public",
                table: "debit_note_items",
                column: "debit_note_id");

            migrationBuilder.CreateIndex(
                name: "ix_debit_note_items_dn",
                schema: "public",
                table: "debit_note_items",
                columns: new[] { "tenant_id", "debit_note_id" });

            migrationBuilder.CreateIndex(
                name: "IX_debit_note_items_product_id",
                schema: "public",
                table: "debit_note_items",
                column: "product_id");

            migrationBuilder.CreateIndex(
                name: "IX_debit_notes_branch_id",
                schema: "public",
                table: "debit_notes",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "IX_debit_notes_purchase_id",
                schema: "public",
                table: "debit_notes",
                column: "purchase_id");

            migrationBuilder.CreateIndex(
                name: "IX_debit_notes_supplier_id",
                schema: "public",
                table: "debit_notes",
                column: "supplier_id");

            migrationBuilder.CreateIndex(
                name: "IX_debit_notes_supplier_return_id",
                schema: "public",
                table: "debit_notes",
                column: "supplier_return_id");

            migrationBuilder.CreateIndex(
                name: "ix_debit_notes_tenant_branch_date",
                schema: "public",
                table: "debit_notes",
                columns: new[] { "tenant_id", "branch_id", "debit_note_date" });

            migrationBuilder.CreateIndex(
                name: "uq_debit_notes_tenant_number",
                schema: "public",
                table: "debit_notes",
                columns: new[] { "tenant_id", "debit_note_number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "uq_debit_notes_tenant_supplier_return",
                schema: "public",
                table: "debit_notes",
                columns: new[] { "tenant_id", "supplier_return_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_delivery_challan_items_dc",
                schema: "public",
                table: "delivery_challan_items",
                columns: new[] { "tenant_id", "delivery_challan_id" });

            migrationBuilder.CreateIndex(
                name: "IX_delivery_challan_items_delivery_challan_id",
                schema: "public",
                table: "delivery_challan_items",
                column: "delivery_challan_id");

            migrationBuilder.CreateIndex(
                name: "IX_delivery_challan_items_product_id",
                schema: "public",
                table: "delivery_challan_items",
                column: "product_id");

            migrationBuilder.CreateIndex(
                name: "IX_delivery_challans_branch_id",
                schema: "public",
                table: "delivery_challans",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "IX_delivery_challans_converted_sale_id",
                schema: "public",
                table: "delivery_challans",
                column: "converted_sale_id");

            migrationBuilder.CreateIndex(
                name: "IX_delivery_challans_customer_id",
                schema: "public",
                table: "delivery_challans",
                column: "customer_id");

            migrationBuilder.CreateIndex(
                name: "ix_delivery_challans_tenant_branch_date",
                schema: "public",
                table: "delivery_challans",
                columns: new[] { "tenant_id", "branch_id", "challan_date" });

            migrationBuilder.CreateIndex(
                name: "uq_delivery_challans_tenant_number",
                schema: "public",
                table: "delivery_challans",
                columns: new[] { "tenant_id", "challan_number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_payment_receipts_branch_id",
                schema: "public",
                table: "payment_receipts",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "IX_payment_receipts_customer_account_payment_id",
                schema: "public",
                table: "payment_receipts",
                column: "customer_account_payment_id");

            migrationBuilder.CreateIndex(
                name: "IX_payment_receipts_customer_id",
                schema: "public",
                table: "payment_receipts",
                column: "customer_id");

            migrationBuilder.CreateIndex(
                name: "IX_payment_receipts_customer_payment_id",
                schema: "public",
                table: "payment_receipts",
                column: "customer_payment_id");

            migrationBuilder.CreateIndex(
                name: "IX_payment_receipts_sale_id",
                schema: "public",
                table: "payment_receipts",
                column: "sale_id");

            migrationBuilder.CreateIndex(
                name: "ix_payment_receipts_tenant_branch_date",
                schema: "public",
                table: "payment_receipts",
                columns: new[] { "tenant_id", "branch_id", "receipt_date" });

            migrationBuilder.CreateIndex(
                name: "uq_payment_receipts_account_payment",
                schema: "public",
                table: "payment_receipts",
                columns: new[] { "tenant_id", "customer_account_payment_id" },
                unique: true,
                filter: "customer_account_payment_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "uq_payment_receipts_customer_payment",
                schema: "public",
                table: "payment_receipts",
                columns: new[] { "tenant_id", "customer_payment_id" },
                unique: true,
                filter: "customer_payment_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "uq_payment_receipts_tenant_number",
                schema: "public",
                table: "payment_receipts",
                columns: new[] { "tenant_id", "receipt_number" },
                unique: true);

            migrationBuilder.Sql(@"
                ALTER TABLE public.sales DROP CONSTRAINT IF EXISTS ck_sales_invoice_type;
                ALTER TABLE public.sales ADD CONSTRAINT ck_sales_invoice_type
                    CHECK (invoice_type IN ('TaxInvoice','BillOfSupply','CashMemo','Estimate','Quotation'));

                ALTER TABLE public.credit_notes ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.credit_notes FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_branch_isolation_policy ON public.credit_notes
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

                ALTER TABLE public.credit_note_items ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.credit_note_items FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation_policy ON public.credit_note_items
                    USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

                ALTER TABLE public.debit_notes ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.debit_notes FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_branch_isolation_policy ON public.debit_notes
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

                ALTER TABLE public.debit_note_items ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.debit_note_items FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation_policy ON public.debit_note_items
                    USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

                ALTER TABLE public.delivery_challans ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.delivery_challans FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_branch_isolation_policy ON public.delivery_challans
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

                ALTER TABLE public.delivery_challan_items ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.delivery_challan_items FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation_policy ON public.delivery_challan_items
                    USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

                ALTER TABLE public.payment_receipts ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.payment_receipts FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_branch_isolation_policy ON public.payment_receipts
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
                DECLARE t text;
                BEGIN
                    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'storeos_app') THEN
                        FOREACH t IN ARRAY ARRAY['credit_notes','credit_note_items','debit_notes','debit_note_items','payment_receipts'] LOOP
                            EXECUTE format('GRANT SELECT, INSERT ON public.%I TO storeos_app', t);
                            EXECUTE format('REVOKE UPDATE, DELETE, TRUNCATE ON public.%I FROM storeos_app', t);
                        END LOOP;
                        GRANT SELECT, INSERT, UPDATE ON public.delivery_challans TO storeos_app;
                        REVOKE DELETE, TRUNCATE ON public.delivery_challans FROM storeos_app;
                        GRANT SELECT, INSERT ON public.delivery_challan_items TO storeos_app;
                        REVOKE UPDATE, DELETE, TRUNCATE ON public.delivery_challan_items FROM storeos_app;
                    END IF;
                END $$;
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
                DROP POLICY IF EXISTS tenant_branch_isolation_policy ON public.payment_receipts;
                DROP POLICY IF EXISTS tenant_isolation_policy ON public.delivery_challan_items;
                DROP POLICY IF EXISTS tenant_branch_isolation_policy ON public.delivery_challans;
                DROP POLICY IF EXISTS tenant_isolation_policy ON public.debit_note_items;
                DROP POLICY IF EXISTS tenant_branch_isolation_policy ON public.debit_notes;
                DROP POLICY IF EXISTS tenant_isolation_policy ON public.credit_note_items;
                DROP POLICY IF EXISTS tenant_branch_isolation_policy ON public.credit_notes;
                ALTER TABLE public.sales DROP CONSTRAINT IF EXISTS ck_sales_invoice_type;
                ALTER TABLE public.sales ADD CONSTRAINT ck_sales_invoice_type
                    CHECK (invoice_type IN ('TaxInvoice','Estimate'));
            ");

            migrationBuilder.DropTable(
                name: "credit_note_items",
                schema: "public");

            migrationBuilder.DropTable(
                name: "debit_note_items",
                schema: "public");

            migrationBuilder.DropTable(
                name: "delivery_challan_items",
                schema: "public");

            migrationBuilder.DropTable(
                name: "payment_receipts",
                schema: "public");

            migrationBuilder.DropTable(
                name: "credit_notes",
                schema: "public");

            migrationBuilder.DropTable(
                name: "debit_notes",
                schema: "public");

            migrationBuilder.DropTable(
                name: "delivery_challans",
                schema: "public");

            migrationBuilder.DropIndex(
                name: "ix_sales_tenant_due_date",
                schema: "public",
                table: "sales");

            migrationBuilder.DropCheckConstraint(
                name: "ck_document_attachments_document_kind",
                schema: "public",
                table: "document_attachments");

            migrationBuilder.DropCheckConstraint(
                name: "ck_document_attachments_owner_kind_pair",
                schema: "public",
                table: "document_attachments");

            migrationBuilder.DropCheckConstraint(
                name: "ck_document_attachments_owner_type",
                schema: "public",
                table: "document_attachments");

            migrationBuilder.DropColumn(
                name: "gstin",
                schema: "public",
                table: "suppliers");

            migrationBuilder.DropColumn(
                name: "place_of_supply_state_code",
                schema: "public",
                table: "sales");

            migrationBuilder.DropColumn(
                name: "total_igst",
                schema: "public",
                table: "sales");

            migrationBuilder.DropColumn(
                name: "gst_rate_snapshot",
                schema: "public",
                table: "sale_items");

            migrationBuilder.DropColumn(
                name: "igst",
                schema: "public",
                table: "sale_items");

            migrationBuilder.CreateIndex(
                name: "ix_sales_tenant_due_date",
                schema: "public",
                table: "sales",
                columns: new[] { "tenant_id", "due_date" },
                filter: "due_date IS NOT NULL AND status = 'Active' AND invoice_type = 'TaxInvoice'");

            migrationBuilder.AddCheckConstraint(
                name: "ck_document_attachments_document_kind",
                schema: "public",
                table: "document_attachments",
                sql: "document_kind IN ('PURCHASE_INVOICE','EXPENSE_RECEIPT','GENERATED_INVOICE_PDF','GENERATED_SUPPLIER_RETURN_PDF','REPORT_ARCHIVE')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_document_attachments_owner_kind_pair",
                schema: "public",
                table: "document_attachments",
                sql: "(owner_type = 'PURCHASE' AND document_kind = 'PURCHASE_INVOICE') OR (owner_type = 'EXPENSE' AND document_kind = 'EXPENSE_RECEIPT') OR (owner_type = 'SALE_INVOICE' AND document_kind = 'GENERATED_INVOICE_PDF') OR (owner_type = 'SUPPLIER_RETURN' AND document_kind = 'GENERATED_SUPPLIER_RETURN_PDF') OR (owner_type = 'REPORT' AND document_kind = 'REPORT_ARCHIVE')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_document_attachments_owner_type",
                schema: "public",
                table: "document_attachments",
                sql: "owner_type IN ('PURCHASE','EXPENSE','SALE_INVOICE','SUPPLIER_RETURN','REPORT')");
        }
    }
}
