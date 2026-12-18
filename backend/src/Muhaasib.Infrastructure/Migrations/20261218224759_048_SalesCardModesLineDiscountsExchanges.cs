using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Muhaasib.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class _048_SalesCardModesLineDiscountsExchanges : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "exchange_credit_applied",
                schema: "public",
                table: "sales",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "discount_amount",
                schema: "public",
                table: "sale_items",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "discount_percent",
                schema: "public",
                table: "sale_items",
                type: "numeric(5,2)",
                precision: 5,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "list_price_per_unit",
                schema: "public",
                table: "sale_items",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateTable(
                name: "sale_exchanges",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    original_sale_id = table.Column<Guid>(type: "uuid", nullable: false),
                    replacement_sale_id = table.Column<Guid>(type: "uuid", nullable: false),
                    return_branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    return_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    replacement_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    net_difference = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    direction = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    settlement_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    settlement_payment_mode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    operation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sale_exchanges", x => x.id);
                    table.ForeignKey(
                        name: "FK_sale_exchanges_branches_branch_id",
                        column: x => x.branch_id,
                        principalSchema: "public",
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_sale_exchanges_branches_return_branch_id",
                        column: x => x.return_branch_id,
                        principalSchema: "public",
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_sale_exchanges_sales_original_sale_id",
                        column: x => x.original_sale_id,
                        principalSchema: "public",
                        principalTable: "sales",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_sale_exchanges_sales_replacement_sale_id",
                        column: x => x.replacement_sale_id,
                        principalSchema: "public",
                        principalTable: "sales",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "sale_exchange_items",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sale_exchange_id = table.Column<Guid>(type: "uuid", nullable: false),
                    original_sale_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: true),
                    qty = table.Column<int>(type: "integer", nullable: false),
                    return_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    is_damaged = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sale_exchange_items", x => x.id);
                    table.ForeignKey(
                        name: "FK_sale_exchange_items_sale_exchanges_sale_exchange_id",
                        column: x => x.sale_exchange_id,
                        principalSchema: "public",
                        principalTable: "sale_exchanges",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_sale_exchange_items_sale_items_original_sale_item_id",
                        column: x => x.original_sale_item_id,
                        principalSchema: "public",
                        principalTable: "sale_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_sale_exchange_items_exchange",
                schema: "public",
                table: "sale_exchange_items",
                columns: new[] { "tenant_id", "sale_exchange_id" });

            migrationBuilder.CreateIndex(
                name: "ix_sale_exchange_items_original_item",
                schema: "public",
                table: "sale_exchange_items",
                columns: new[] { "tenant_id", "original_sale_item_id" });

            migrationBuilder.CreateIndex(
                name: "IX_sale_exchange_items_original_sale_item_id",
                schema: "public",
                table: "sale_exchange_items",
                column: "original_sale_item_id");

            migrationBuilder.CreateIndex(
                name: "IX_sale_exchange_items_sale_exchange_id",
                schema: "public",
                table: "sale_exchange_items",
                column: "sale_exchange_id");

            migrationBuilder.CreateIndex(
                name: "IX_sale_exchanges_branch_id",
                schema: "public",
                table: "sale_exchanges",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "IX_sale_exchanges_original_sale_id",
                schema: "public",
                table: "sale_exchanges",
                column: "original_sale_id");

            migrationBuilder.CreateIndex(
                name: "IX_sale_exchanges_replacement_sale_id",
                schema: "public",
                table: "sale_exchanges",
                column: "replacement_sale_id");

            migrationBuilder.CreateIndex(
                name: "IX_sale_exchanges_return_branch_id",
                schema: "public",
                table: "sale_exchanges",
                column: "return_branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_sale_exchanges_tenant_branch_created",
                schema: "public",
                table: "sale_exchanges",
                columns: new[] { "tenant_id", "branch_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_sale_exchanges_tenant_original_sale",
                schema: "public",
                table: "sale_exchanges",
                columns: new[] { "tenant_id", "original_sale_id" });

            migrationBuilder.CreateIndex(
                name: "ux_sale_exchanges_tenant_replacement_sale",
                schema: "public",
                table: "sale_exchanges",
                columns: new[] { "tenant_id", "replacement_sale_id" },
                unique: true);

            migrationBuilder.Sql(@"
                UPDATE public.sale_items
                SET list_price_per_unit = price_per_unit
                WHERE list_price_per_unit = 0 AND price_per_unit > 0;

                ALTER TABLE public.sales
                  ADD CONSTRAINT ck_sales_exchange_credit_applied CHECK (
                    exchange_credit_applied >= 0
                    AND amount_paid + exchange_credit_applied <= grand_total
                  );

                ALTER TABLE public.sale_items
                  ADD CONSTRAINT ck_sale_items_line_discounts CHECK (
                    list_price_per_unit >= 0
                    AND discount_amount >= 0
                    AND discount_percent >= 0
                    AND discount_percent <= 100
                  );

                ALTER TABLE public.sale_exchanges
                  ADD CONSTRAINT ck_sale_exchanges_amounts CHECK (
                    return_amount > 0
                    AND replacement_amount >= 0
                    AND net_difference = replacement_amount - return_amount
                    AND settlement_amount >= 0
                  );
                ALTER TABLE public.sale_exchanges
                  ADD CONSTRAINT ck_sale_exchanges_direction CHECK (
                    direction IN ('CustomerPayable', 'CustomerRefundable', 'Even')
                  );

                ALTER TABLE public.sale_exchange_items
                  ADD CONSTRAINT ck_sale_exchange_items_qty_amount CHECK (
                    qty > 0
                    AND return_amount >= 0
                  );

                ALTER TABLE public.sale_exchanges ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.sale_exchanges FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_branch_isolation_policy ON public.sale_exchanges USING (
                  tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid
                  AND (
                    COALESCE(NULLIF(current_setting('app.all_branches', true), ''), 'false') = 'true'
                    OR branch_id = ANY (string_to_array(NULLIF(current_setting('app.branch_ids', true), ''), ',')::uuid[])
                  )
                );

                ALTER TABLE public.sale_exchange_items ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.sale_exchange_items FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation_policy ON public.sale_exchange_items USING (
                  tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid
                );
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "sale_exchange_items",
                schema: "public");

            migrationBuilder.DropTable(
                name: "sale_exchanges",
                schema: "public");

            migrationBuilder.DropColumn(
                name: "exchange_credit_applied",
                schema: "public",
                table: "sales");

            migrationBuilder.DropColumn(
                name: "discount_amount",
                schema: "public",
                table: "sale_items");

            migrationBuilder.DropColumn(
                name: "discount_percent",
                schema: "public",
                table: "sale_items");

            migrationBuilder.DropColumn(
                name: "list_price_per_unit",
                schema: "public",
                table: "sale_items");
        }
    }
}
