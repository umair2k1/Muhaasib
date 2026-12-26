using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Muhaasib.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class _067_OfflineInvoiceRangesAndPaymentVerifications : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "invoice_number_ranges",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    series_key = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    branch_code = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    financial_year_label = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    range_start = table.Column<int>(type: "integer", nullable: false),
                    range_end = table.Column<int>(type: "integer", nullable: false),
                    next_seq = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    allocated_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    allocated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_invoice_number_ranges", x => x.id);
                    table.CheckConstraint("ck_invoice_ranges_bounds", "range_start >= 1 AND range_end >= range_start AND next_seq >= range_start AND next_seq <= range_end + 1");
                    table.CheckConstraint("ck_invoice_ranges_status", "status IN ('Active', 'Exhausted', 'Revoked')");
                    table.ForeignKey(
                        name: "FK_invoice_number_ranges_branches_branch_id",
                        column: x => x.branch_id,
                        principalSchema: "public",
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "payment_verifications",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_payment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sale_id = table.Column<Guid>(type: "uuid", nullable: false),
                    payment_mode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    clearing_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    settlement_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    payment_reference = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    masked_payer_details = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    operation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    recorded_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    verification_evidence = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    verified_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    mismatch_reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    verified_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    verified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    settlement_transfer_id = table.Column<Guid>(type: "uuid", nullable: true),
                    exception_approval_request_id = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payment_verifications", x => x.id);
                    table.CheckConstraint("ck_payment_verifications_amount", "amount > 0");
                    table.CheckConstraint("ck_payment_verifications_status", "status IN ('PendingVerification', 'Verified', 'Mismatch', 'Reversed')");
                    table.CheckConstraint("ck_payment_verifications_verified_amount", "verified_amount IS NULL OR (verified_amount >= 0 AND verified_amount <= amount)");
                    table.ForeignKey(
                        name: "FK_payment_verifications_branches_branch_id",
                        column: x => x.branch_id,
                        principalSchema: "public",
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_payment_verifications_customer_payments_customer_payment_id",
                        column: x => x.customer_payment_id,
                        principalSchema: "public",
                        principalTable: "customer_payments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_payment_verifications_financial_accounts_clearing_account_id",
                        column: x => x.clearing_account_id,
                        principalSchema: "public",
                        principalTable: "financial_accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_payment_verifications_financial_accounts_settlement_account~",
                        column: x => x.settlement_account_id,
                        principalSchema: "public",
                        principalTable: "financial_accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_payment_verifications_internal_transfers_settlement_transfe~",
                        column: x => x.settlement_transfer_id,
                        principalSchema: "public",
                        principalTable: "internal_transfers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_payment_verifications_sales_sale_id",
                        column: x => x.sale_id,
                        principalSchema: "public",
                        principalTable: "sales",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_invoice_number_ranges_branch_id",
                schema: "public",
                table: "invoice_number_ranges",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_invoice_ranges_device_status",
                schema: "public",
                table: "invoice_number_ranges",
                columns: new[] { "tenant_id", "branch_id", "device_id", "series_key", "status" });

            migrationBuilder.CreateIndex(
                name: "ux_invoice_ranges_series_start",
                schema: "public",
                table: "invoice_number_ranges",
                columns: new[] { "tenant_id", "branch_id", "series_key", "range_start" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_payment_verifications_branch_id",
                schema: "public",
                table: "payment_verifications",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_payment_verifications_branch_status",
                schema: "public",
                table: "payment_verifications",
                columns: new[] { "tenant_id", "branch_id", "status" });

            migrationBuilder.CreateIndex(
                name: "IX_payment_verifications_clearing_account_id",
                schema: "public",
                table: "payment_verifications",
                column: "clearing_account_id");

            migrationBuilder.CreateIndex(
                name: "IX_payment_verifications_customer_payment_id",
                schema: "public",
                table: "payment_verifications",
                column: "customer_payment_id");

            migrationBuilder.CreateIndex(
                name: "IX_payment_verifications_sale_id",
                schema: "public",
                table: "payment_verifications",
                column: "sale_id");

            migrationBuilder.CreateIndex(
                name: "IX_payment_verifications_settlement_account_id",
                schema: "public",
                table: "payment_verifications",
                column: "settlement_account_id");

            migrationBuilder.CreateIndex(
                name: "IX_payment_verifications_settlement_transfer_id",
                schema: "public",
                table: "payment_verifications",
                column: "settlement_transfer_id");

            migrationBuilder.CreateIndex(
                name: "ix_payment_verifications_status",
                schema: "public",
                table: "payment_verifications",
                columns: new[] { "tenant_id", "status", "recorded_at" });

            migrationBuilder.CreateIndex(
                name: "ux_payment_verifications_payment",
                schema: "public",
                table: "payment_verifications",
                columns: new[] { "tenant_id", "customer_payment_id" },
                unique: true);

            migrationBuilder.Sql(@"
                ALTER TABLE public.invoice_number_ranges ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.invoice_number_ranges FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation_policy ON public.invoice_number_ranges
                    USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

                ALTER TABLE public.payment_verifications ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.payment_verifications FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation_policy ON public.payment_verifications
                    USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'storeos_app') THEN
                        GRANT SELECT, INSERT, UPDATE, DELETE ON public.invoice_number_ranges TO storeos_app;
                        GRANT SELECT, INSERT, UPDATE, DELETE ON public.payment_verifications TO storeos_app;
                    END IF;
                END $$;
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
                DROP POLICY IF EXISTS tenant_isolation_policy ON public.payment_verifications;
                DROP POLICY IF EXISTS tenant_isolation_policy ON public.invoice_number_ranges;
            ");

            migrationBuilder.DropTable(
                name: "invoice_number_ranges",
                schema: "public");

            migrationBuilder.DropTable(
                name: "payment_verifications",
                schema: "public");
        }
    }
}
