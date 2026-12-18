using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Muhaasib.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class _047_PendingStockDiscrepancies : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "pending_stock_discrepancies",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sale_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sale_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    invoice_number = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_variant_id = table.Column<Guid>(type: "uuid", nullable: true),
                    requested_qty = table.Column<int>(type: "integer", nullable: false),
                    available_qty_before_sale = table.Column<int>(type: "integer", nullable: false),
                    shortage_qty = table.Column<int>(type: "integer", nullable: false),
                    unit_cost = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    is_offline_sync = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    operation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    resolved_by = table.Column<Guid>(type: "uuid", nullable: true),
                    resolved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    resolution_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    resolution_notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    adjustment_qty = table.Column<int>(type: "integer", nullable: true),
                    adjustment_reference_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pending_stock_discrepancies", x => x.id);
                    table.ForeignKey(
                        name: "FK_pending_stock_discrepancies_branches_branch_id",
                        column: x => x.branch_id,
                        principalSchema: "public",
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_pending_stock_discrepancies_product_variants_product_varian~",
                        column: x => x.product_variant_id,
                        principalSchema: "public",
                        principalTable: "product_variants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_pending_stock_discrepancies_products_product_id",
                        column: x => x.product_id,
                        principalSchema: "public",
                        principalTable: "products",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_pending_stock_discrepancies_sale_items_sale_item_id",
                        column: x => x.sale_item_id,
                        principalSchema: "public",
                        principalTable: "sale_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_pending_stock_discrepancies_sales_sale_id",
                        column: x => x.sale_id,
                        principalSchema: "public",
                        principalTable: "sales",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_pending_stock_discrepancies_branch_id",
                schema: "public",
                table: "pending_stock_discrepancies",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "IX_pending_stock_discrepancies_product_id",
                schema: "public",
                table: "pending_stock_discrepancies",
                column: "product_id");

            migrationBuilder.CreateIndex(
                name: "IX_pending_stock_discrepancies_product_variant_id",
                schema: "public",
                table: "pending_stock_discrepancies",
                column: "product_variant_id");

            migrationBuilder.CreateIndex(
                name: "IX_pending_stock_discrepancies_sale_id",
                schema: "public",
                table: "pending_stock_discrepancies",
                column: "sale_id");

            migrationBuilder.CreateIndex(
                name: "ix_pending_stock_discrepancies_tenant_branch_status",
                schema: "public",
                table: "pending_stock_discrepancies",
                columns: new[] { "tenant_id", "branch_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_pending_stock_discrepancies_tenant_sale",
                schema: "public",
                table: "pending_stock_discrepancies",
                columns: new[] { "tenant_id", "sale_id" });

            migrationBuilder.CreateIndex(
                name: "ix_pending_stock_discrepancies_tenant_status_created",
                schema: "public",
                table: "pending_stock_discrepancies",
                columns: new[] { "tenant_id", "status", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ux_pending_stock_discrepancies_sale_item",
                schema: "public",
                table: "pending_stock_discrepancies",
                column: "sale_item_id",
                unique: true);

            migrationBuilder.Sql(@"
                ALTER TABLE public.pending_stock_discrepancies
                  ADD CONSTRAINT ck_pending_stock_discrepancies_qtys CHECK (
                    requested_qty > 0
                    AND available_qty_before_sale >= 0
                    AND shortage_qty > 0
                    AND shortage_qty = requested_qty - available_qty_before_sale
                    AND unit_cost >= 0
                    AND (adjustment_qty IS NULL OR adjustment_qty > 0)
                  );
                ALTER TABLE public.pending_stock_discrepancies
                  ADD CONSTRAINT ck_pending_stock_discrepancies_status CHECK (status IN ('Pending','Resolved'));
                ALTER TABLE public.pending_stock_discrepancies
                  ADD CONSTRAINT ck_pending_stock_discrepancies_resolution_type CHECK (resolution_type IS NULL OR resolution_type IN ('StockAdjustment','DocumentedResolution'));
                ALTER TABLE public.pending_stock_discrepancies ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.pending_stock_discrepancies FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_branch_isolation_policy ON public.pending_stock_discrepancies USING (
                  tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid
                  AND (
                    COALESCE(NULLIF(current_setting('app.all_branches', true), ''), 'false') = 'true'
                    OR branch_id = ANY (string_to_array(NULLIF(current_setting('app.branch_ids', true), ''), ',')::uuid[])
                  )
                );
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "pending_stock_discrepancies",
                schema: "public");
        }
    }
}
