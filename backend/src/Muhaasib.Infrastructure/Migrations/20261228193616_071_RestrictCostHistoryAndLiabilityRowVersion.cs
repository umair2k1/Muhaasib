using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Muhaasib.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class _071_RestrictCostHistoryAndLiabilityRowVersion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_inventory_cost_history_branches_branch_id",
                schema: "public",
                table: "inventory_cost_history");

            migrationBuilder.DropForeignKey(
                name: "FK_inventory_cost_history_product_variants_product_variant_id",
                schema: "public",
                table: "inventory_cost_history");

            migrationBuilder.DropForeignKey(
                name: "FK_inventory_cost_history_products_product_id",
                schema: "public",
                table: "inventory_cost_history");

            migrationBuilder.DropForeignKey(
                name: "FK_inventory_cost_history_purchases_purchase_id",
                schema: "public",
                table: "inventory_cost_history");

            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                schema: "public",
                table: "liabilities",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.AddForeignKey(
                name: "FK_inventory_cost_history_branches_branch_id",
                schema: "public",
                table: "inventory_cost_history",
                column: "branch_id",
                principalSchema: "public",
                principalTable: "branches",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_inventory_cost_history_product_variants_product_variant_id",
                schema: "public",
                table: "inventory_cost_history",
                column: "product_variant_id",
                principalSchema: "public",
                principalTable: "product_variants",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_inventory_cost_history_products_product_id",
                schema: "public",
                table: "inventory_cost_history",
                column: "product_id",
                principalSchema: "public",
                principalTable: "products",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_inventory_cost_history_purchases_purchase_id",
                schema: "public",
                table: "inventory_cost_history",
                column: "purchase_id",
                principalSchema: "public",
                principalTable: "purchases",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_inventory_cost_history_branches_branch_id",
                schema: "public",
                table: "inventory_cost_history");

            migrationBuilder.DropForeignKey(
                name: "FK_inventory_cost_history_product_variants_product_variant_id",
                schema: "public",
                table: "inventory_cost_history");

            migrationBuilder.DropForeignKey(
                name: "FK_inventory_cost_history_products_product_id",
                schema: "public",
                table: "inventory_cost_history");

            migrationBuilder.DropForeignKey(
                name: "FK_inventory_cost_history_purchases_purchase_id",
                schema: "public",
                table: "inventory_cost_history");

            migrationBuilder.DropColumn(
                name: "xmin",
                schema: "public",
                table: "liabilities");

            migrationBuilder.AddForeignKey(
                name: "FK_inventory_cost_history_branches_branch_id",
                schema: "public",
                table: "inventory_cost_history",
                column: "branch_id",
                principalSchema: "public",
                principalTable: "branches",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_inventory_cost_history_product_variants_product_variant_id",
                schema: "public",
                table: "inventory_cost_history",
                column: "product_variant_id",
                principalSchema: "public",
                principalTable: "product_variants",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_inventory_cost_history_products_product_id",
                schema: "public",
                table: "inventory_cost_history",
                column: "product_id",
                principalSchema: "public",
                principalTable: "products",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_inventory_cost_history_purchases_purchase_id",
                schema: "public",
                table: "inventory_cost_history",
                column: "purchase_id",
                principalSchema: "public",
                principalTable: "purchases",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
