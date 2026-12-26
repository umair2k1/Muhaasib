using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Muhaasib.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class _069_PurchaseExtractionDrafts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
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

            migrationBuilder.AddColumn<Guid>(
                name: "source_attachment_id",
                schema: "public",
                table: "purchase_invoices",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "source_extraction_draft_id",
                schema: "public",
                table: "purchase_invoices",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "purchase_extraction_drafts",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_attachment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    extraction_source = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false, defaultValue: "ON_DEVICE_OCR"),
                    extraction_engine = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    extraction_engine_version = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    on_device_processed = table.Column<bool>(type: "boolean", nullable: false),
                    status = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false, defaultValue: "DRAFT_PENDING_REVIEW"),
                    extracted_payload_json = table.Column<string>(type: "jsonb", nullable: false),
                    reviewed_payload_json = table.Column<string>(type: "jsonb", nullable: true),
                    raw_ocr_text = table.Column<string>(type: "character varying(65536)", maxLength: 65536, nullable: true),
                    supplier_invoice_no = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    supplier_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    purchase_date = table.Column<DateOnly>(type: "date", nullable: true),
                    line_count = table.Column<int>(type: "integer", nullable: false),
                    uncertain_line_count = table.Column<int>(type: "integer", nullable: false),
                    unmatched_line_count = table.Column<int>(type: "integer", nullable: false),
                    has_uncertain_matches = table.Column<bool>(type: "boolean", nullable: false),
                    all_uncertain_lines_resolved = table.Column<bool>(type: "boolean", nullable: false),
                    computed_total_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_by_device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    operation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    reviewed_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reviewed_by_device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    reviewed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    confirmed_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    confirmed_by_device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    confirmed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    posted_purchase_invoice_id = table.Column<Guid>(type: "uuid", nullable: true),
                    rejected_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    rejected_by_device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    rejected_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    rejection_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_purchase_extraction_drafts", x => x.id);
                    table.CheckConstraint("ck_purchase_extraction_drafts_confirm_evidence", "(status = 'CONFIRMED_POSTED' AND confirmed_by_user_id IS NOT NULL AND confirmed_at IS NOT NULL AND posted_purchase_invoice_id IS NOT NULL) OR (status <> 'CONFIRMED_POSTED' AND confirmed_by_user_id IS NULL AND confirmed_at IS NULL AND posted_purchase_invoice_id IS NULL)");
                    table.CheckConstraint("ck_purchase_extraction_drafts_counts", "line_count >= 0 AND uncertain_line_count >= 0 AND uncertain_line_count <= line_count AND unmatched_line_count >= 0 AND unmatched_line_count <= line_count AND (computed_total_amount IS NULL OR computed_total_amount >= 0)");
                    table.CheckConstraint("ck_purchase_extraction_drafts_reject_evidence", "(status = 'REJECTED' AND rejected_by_user_id IS NOT NULL AND rejected_at IS NOT NULL AND char_length(btrim(COALESCE(rejection_reason, ''))) > 0) OR (status <> 'REJECTED' AND rejected_by_user_id IS NULL AND rejected_at IS NULL AND rejection_reason IS NULL)");
                    table.CheckConstraint("ck_purchase_extraction_drafts_review_evidence", "(status = 'DRAFT_PENDING_REVIEW' AND reviewed_payload_json IS NULL AND reviewed_by_user_id IS NULL AND reviewed_at IS NULL AND all_uncertain_lines_resolved = false AND computed_total_amount IS NULL) OR (status IN ('REVIEWED_AWAITING_CONFIRMATION','CONFIRMED_POSTED') AND reviewed_payload_json IS NOT NULL AND reviewed_by_user_id IS NOT NULL AND reviewed_at IS NOT NULL AND all_uncertain_lines_resolved = true AND computed_total_amount IS NOT NULL AND line_count >= 1) OR (status = 'REJECTED')");
                    table.CheckConstraint("ck_purchase_extraction_drafts_source", "extraction_source = 'ON_DEVICE_OCR' AND on_device_processed = true");
                    table.CheckConstraint("ck_purchase_extraction_drafts_status", "status IN ('DRAFT_PENDING_REVIEW','REVIEWED_AWAITING_CONFIRMATION','CONFIRMED_POSTED','REJECTED')");
                    table.ForeignKey(
                        name: "FK_purchase_extraction_drafts_branches_branch_id",
                        column: x => x.branch_id,
                        principalSchema: "public",
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_purchase_extraction_drafts_document_attachments_source_atta~",
                        column: x => x.source_attachment_id,
                        principalSchema: "public",
                        principalTable: "document_attachments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_purchase_extraction_drafts_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "public",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_purchase_extraction_drafts_users_confirmed_by_user_id",
                        column: x => x.confirmed_by_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_purchase_extraction_drafts_users_created_by_user_id",
                        column: x => x.created_by_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_purchase_extraction_drafts_users_rejected_by_user_id",
                        column: x => x.rejected_by_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_purchase_extraction_drafts_users_reviewed_by_user_id",
                        column: x => x.reviewed_by_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_purchase_invoices_source_attachment_id",
                schema: "public",
                table: "purchase_invoices",
                column: "source_attachment_id");

            migrationBuilder.CreateIndex(
                name: "ux_purchase_invoices_source_extraction_draft_id",
                schema: "public",
                table: "purchase_invoices",
                column: "source_extraction_draft_id",
                unique: true,
                filter: "source_extraction_draft_id IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_purchase_invoices_extraction_source_pair",
                schema: "public",
                table: "purchase_invoices",
                sql: "(source_extraction_draft_id IS NULL AND source_attachment_id IS NULL) OR (source_extraction_draft_id IS NOT NULL AND source_attachment_id IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_document_attachments_document_kind",
                schema: "public",
                table: "document_attachments",
                sql: "document_kind IN ('PURCHASE_INVOICE','EXPENSE_RECEIPT','GENERATED_INVOICE_PDF','GENERATED_SUPPLIER_RETURN_PDF','GENERATED_CREDIT_NOTE_PDF','GENERATED_DEBIT_NOTE_PDF','GENERATED_DELIVERY_CHALLAN_PDF','GENERATED_PAYMENT_RECEIPT_PDF','REPORT_ARCHIVE','PURCHASE_EXTRACTION_SOURCE')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_document_attachments_owner_kind_pair",
                schema: "public",
                table: "document_attachments",
                sql: "(owner_type = 'PURCHASE' AND document_kind = 'PURCHASE_INVOICE') OR (owner_type = 'EXPENSE' AND document_kind = 'EXPENSE_RECEIPT') OR (owner_type = 'SALE_INVOICE' AND document_kind = 'GENERATED_INVOICE_PDF') OR (owner_type = 'SUPPLIER_RETURN' AND document_kind = 'GENERATED_SUPPLIER_RETURN_PDF') OR (owner_type = 'CREDIT_NOTE' AND document_kind = 'GENERATED_CREDIT_NOTE_PDF') OR (owner_type = 'DEBIT_NOTE' AND document_kind = 'GENERATED_DEBIT_NOTE_PDF') OR (owner_type = 'DELIVERY_CHALLAN' AND document_kind = 'GENERATED_DELIVERY_CHALLAN_PDF') OR (owner_type = 'PAYMENT_RECEIPT' AND document_kind = 'GENERATED_PAYMENT_RECEIPT_PDF') OR (owner_type = 'REPORT' AND document_kind = 'REPORT_ARCHIVE') OR (owner_type = 'PURCHASE_EXTRACTION_DRAFT' AND document_kind = 'PURCHASE_EXTRACTION_SOURCE')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_document_attachments_owner_type",
                schema: "public",
                table: "document_attachments",
                sql: "owner_type IN ('PURCHASE','EXPENSE','SALE_INVOICE','SUPPLIER_RETURN','CREDIT_NOTE','DEBIT_NOTE','DELIVERY_CHALLAN','PAYMENT_RECEIPT','REPORT','PURCHASE_EXTRACTION_DRAFT')");

            migrationBuilder.CreateIndex(
                name: "IX_purchase_extraction_drafts_branch_id",
                schema: "public",
                table: "purchase_extraction_drafts",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "IX_purchase_extraction_drafts_confirmed_by_user_id",
                schema: "public",
                table: "purchase_extraction_drafts",
                column: "confirmed_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_purchase_extraction_drafts_created_by_user_id",
                schema: "public",
                table: "purchase_extraction_drafts",
                column: "created_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_purchase_extraction_drafts_rejected_by_user_id",
                schema: "public",
                table: "purchase_extraction_drafts",
                column: "rejected_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_purchase_extraction_drafts_reviewed_by_user_id",
                schema: "public",
                table: "purchase_extraction_drafts",
                column: "reviewed_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_purchase_extraction_drafts_tenant_branch_status",
                schema: "public",
                table: "purchase_extraction_drafts",
                columns: new[] { "tenant_id", "branch_id", "status", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ux_purchase_extraction_drafts_posted_invoice_id",
                schema: "public",
                table: "purchase_extraction_drafts",
                column: "posted_purchase_invoice_id",
                unique: true,
                filter: "posted_purchase_invoice_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_purchase_extraction_drafts_source_attachment_id",
                schema: "public",
                table: "purchase_extraction_drafts",
                column: "source_attachment_id",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_purchase_invoices_document_attachments_source_attachment_id",
                schema: "public",
                table: "purchase_invoices",
                column: "source_attachment_id",
                principalSchema: "public",
                principalTable: "document_attachments",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_purchase_invoices_purchase_extraction_drafts_source_extract~",
                schema: "public",
                table: "purchase_invoices",
                column: "source_extraction_draft_id",
                principalSchema: "public",
                principalTable: "purchase_extraction_drafts",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.Sql(@"
                ALTER TABLE public.purchase_extraction_drafts ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.purchase_extraction_drafts FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_branch_isolation_policy ON public.purchase_extraction_drafts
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
                        GRANT SELECT, INSERT, UPDATE ON public.purchase_extraction_drafts TO storeos_app;
                        REVOKE DELETE, TRUNCATE ON public.purchase_extraction_drafts FROM storeos_app;
                    END IF;
                END $$;
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP POLICY IF EXISTS tenant_branch_isolation_policy ON public.purchase_extraction_drafts;");

            migrationBuilder.DropForeignKey(
                name: "FK_purchase_invoices_document_attachments_source_attachment_id",
                schema: "public",
                table: "purchase_invoices");

            migrationBuilder.DropForeignKey(
                name: "FK_purchase_invoices_purchase_extraction_drafts_source_extract~",
                schema: "public",
                table: "purchase_invoices");

            migrationBuilder.DropTable(
                name: "purchase_extraction_drafts",
                schema: "public");

            migrationBuilder.DropIndex(
                name: "IX_purchase_invoices_source_attachment_id",
                schema: "public",
                table: "purchase_invoices");

            migrationBuilder.DropIndex(
                name: "ux_purchase_invoices_source_extraction_draft_id",
                schema: "public",
                table: "purchase_invoices");

            migrationBuilder.DropCheckConstraint(
                name: "ck_purchase_invoices_extraction_source_pair",
                schema: "public",
                table: "purchase_invoices");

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
                name: "source_attachment_id",
                schema: "public",
                table: "purchase_invoices");

            migrationBuilder.DropColumn(
                name: "source_extraction_draft_id",
                schema: "public",
                table: "purchase_invoices");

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
        }
    }
}
