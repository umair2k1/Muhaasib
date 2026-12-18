using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Muhaasib.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class _044_PooledWacAndLandedCost : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "freight",
                schema: "public",
                table: "purchases",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "non_creditable_tax",
                schema: "public",
                table: "purchases",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "other_adjustments",
                schema: "public",
                table: "purchases",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<Guid>(
                name: "product_variant_id",
                schema: "public",
                table: "purchases",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "purchase_discount",
                schema: "public",
                table: "purchases",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "recognized_unit_cost",
                schema: "public",
                table: "purchases",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "total_landed_cost",
                schema: "public",
                table: "purchases",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<Guid>(
                name: "product_variant_id",
                schema: "public",
                table: "inventory_transfers",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "unit_cost",
                schema: "public",
                table: "inventory_transfers",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateTable(
                name: "inventory_cost_history",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_variant_id = table.Column<Guid>(type: "uuid", nullable: true),
                    purchase_id = table.Column<Guid>(type: "uuid", nullable: true),
                    previous_avg_cost = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    new_avg_cost = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    previous_total_qty = table.Column<int>(type: "integer", nullable: false),
                    added_qty = table.Column<int>(type: "integer", nullable: false),
                    new_total_qty = table.Column<int>(type: "integer", nullable: false),
                    base_purchase_rate = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    freight = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false, defaultValue: 0m),
                    purchase_discount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false, defaultValue: 0m),
                    non_creditable_tax = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false, defaultValue: 0m),
                    other_adjustments = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false, defaultValue: 0m),
                    total_landed_cost = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    recognized_unit_cost = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    operation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_inventory_cost_history", x => x.id);
                    table.ForeignKey(
                        name: "FK_inventory_cost_history_branches_branch_id",
                        column: x => x.branch_id,
                        principalSchema: "public",
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_inventory_cost_history_product_variants_product_variant_id",
                        column: x => x.product_variant_id,
                        principalSchema: "public",
                        principalTable: "product_variants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_inventory_cost_history_products_product_id",
                        column: x => x.product_id,
                        principalSchema: "public",
                        principalTable: "products",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_inventory_cost_history_purchases_purchase_id",
                        column: x => x.purchase_id,
                        principalSchema: "public",
                        principalTable: "purchases",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "inventory_cost_pools",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_variant_id = table.Column<Guid>(type: "uuid", nullable: true),
                    total_qty = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    average_unit_cost = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false, defaultValue: 0m),
                    last_recognized_unit_cost = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false, defaultValue: 0m),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_inventory_cost_pools", x => x.id);
                    table.ForeignKey(
                        name: "FK_inventory_cost_pools_product_variants_product_variant_id",
                        column: x => x.product_variant_id,
                        principalSchema: "public",
                        principalTable: "product_variants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_inventory_cost_pools_products_product_id",
                        column: x => x.product_id,
                        principalSchema: "public",
                        principalTable: "products",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_purchases_product_variant_id",
                schema: "public",
                table: "purchases",
                column: "product_variant_id");

            migrationBuilder.CreateIndex(
                name: "IX_inventory_transfers_product_variant_id",
                schema: "public",
                table: "inventory_transfers",
                column: "product_variant_id");

            migrationBuilder.CreateIndex(
                name: "IX_inventory_cost_history_branch_id",
                schema: "public",
                table: "inventory_cost_history",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "IX_inventory_cost_history_product_id",
                schema: "public",
                table: "inventory_cost_history",
                column: "product_id");

            migrationBuilder.CreateIndex(
                name: "IX_inventory_cost_history_product_variant_id",
                schema: "public",
                table: "inventory_cost_history",
                column: "product_variant_id");

            migrationBuilder.CreateIndex(
                name: "IX_inventory_cost_history_purchase_id",
                schema: "public",
                table: "inventory_cost_history",
                column: "purchase_id");

            migrationBuilder.CreateIndex(
                name: "ix_inventory_cost_history_tenant_product_variant_created",
                schema: "public",
                table: "inventory_cost_history",
                columns: new[] { "tenant_id", "product_id", "product_variant_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_inventory_cost_history_tenant_purchase",
                schema: "public",
                table: "inventory_cost_history",
                columns: new[] { "tenant_id", "purchase_id" });

            migrationBuilder.CreateIndex(
                name: "IX_inventory_cost_pools_product_id",
                schema: "public",
                table: "inventory_cost_pools",
                column: "product_id");

            migrationBuilder.CreateIndex(
                name: "IX_inventory_cost_pools_product_variant_id",
                schema: "public",
                table: "inventory_cost_pools",
                column: "product_variant_id");

            migrationBuilder.CreateIndex(
                name: "ux_inventory_cost_pools_tenant_product_no_variant",
                schema: "public",
                table: "inventory_cost_pools",
                columns: new[] { "tenant_id", "product_id" },
                unique: true,
                filter: "product_variant_id IS NULL");

            migrationBuilder.CreateIndex(
                name: "ux_inventory_cost_pools_tenant_variant",
                schema: "public",
                table: "inventory_cost_pools",
                columns: new[] { "tenant_id", "product_variant_id" },
                unique: true,
                filter: "product_variant_id IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_inventory_transfers_product_variants_product_variant_id",
                schema: "public",
                table: "inventory_transfers",
                column: "product_variant_id",
                principalSchema: "public",
                principalTable: "product_variants",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_purchases_product_variants_product_variant_id",
                schema: "public",
                table: "purchases",
                column: "product_variant_id",
                principalSchema: "public",
                principalTable: "product_variants",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.Sql("""
                ALTER TABLE public.inventory_cost_pools
                    ADD CONSTRAINT ck_inventory_cost_pools_non_negative
                    CHECK (total_qty >= 0 AND average_unit_cost >= 0 AND last_recognized_unit_cost >= 0);

                ALTER TABLE public.inventory_cost_history
                    ADD CONSTRAINT ck_inventory_cost_history_non_negative
                    CHECK (previous_avg_cost >= 0 AND new_avg_cost >= 0 AND previous_total_qty >= 0 AND added_qty > 0 AND new_total_qty > 0 AND total_landed_cost >= 0 AND recognized_unit_cost >= 0);

                ALTER TABLE public.purchases
                    ADD CONSTRAINT ck_purchases_landed_cost_non_negative
                    CHECK (freight >= 0 AND purchase_discount >= 0 AND non_creditable_tax >= 0 AND total_landed_cost >= 0 AND recognized_unit_cost >= 0);

                ALTER TABLE public.inventory_transfers
                    ADD CONSTRAINT ck_inventory_transfers_unit_cost_non_negative
                    CHECK (unit_cost >= 0);

                ALTER TABLE public.inventory_cost_pools ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.inventory_cost_pools FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation_policy ON public.inventory_cost_pools
                USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

                ALTER TABLE public.inventory_cost_history ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.inventory_cost_history FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_branch_isolation_policy ON public.inventory_cost_history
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
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP POLICY IF EXISTS tenant_branch_isolation_policy ON public.inventory_cost_history;
                DROP POLICY IF EXISTS tenant_isolation_policy ON public.inventory_cost_pools;
                ALTER TABLE public.inventory_transfers DROP CONSTRAINT IF EXISTS ck_inventory_transfers_unit_cost_non_negative;
                ALTER TABLE public.purchases DROP CONSTRAINT IF EXISTS ck_purchases_landed_cost_non_negative;
                """);
            migrationBuilder.DropForeignKey(
                name: "FK_inventory_transfers_product_variants_product_variant_id",
                schema: "public",
                table: "inventory_transfers");

            migrationBuilder.DropForeignKey(
                name: "FK_purchases_product_variants_product_variant_id",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropTable(
                name: "inventory_cost_history",
                schema: "public");

            migrationBuilder.DropTable(
                name: "inventory_cost_pools",
                schema: "public");

            migrationBuilder.DropIndex(
                name: "IX_purchases_product_variant_id",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropIndex(
                name: "IX_inventory_transfers_product_variant_id",
                schema: "public",
                table: "inventory_transfers");

            migrationBuilder.DropColumn(
                name: "freight",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropColumn(
                name: "non_creditable_tax",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropColumn(
                name: "other_adjustments",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropColumn(
                name: "product_variant_id",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropColumn(
                name: "purchase_discount",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropColumn(
                name: "recognized_unit_cost",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropColumn(
                name: "total_landed_cost",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropColumn(
                name: "product_variant_id",
                schema: "public",
                table: "inventory_transfers");

            migrationBuilder.DropColumn(
                name: "unit_cost",
                schema: "public",
                table: "inventory_transfers");
        }
    }
}
