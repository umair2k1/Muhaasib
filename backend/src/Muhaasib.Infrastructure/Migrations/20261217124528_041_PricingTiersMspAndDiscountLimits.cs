using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Muhaasib.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class _041_PricingTiersMspAndDiscountLimits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "max_discount_amount",
                schema: "public",
                table: "users",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "max_discount_percent",
                schema: "public",
                table: "users",
                type: "numeric(5,2)",
                precision: 5,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "below_msp_approval_request_id",
                schema: "public",
                table: "sales",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "excess_discount_approval_request_id",
                schema: "public",
                table: "sales",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "price_tier",
                schema: "public",
                table: "sale_items",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Retail");

            migrationBuilder.AddColumn<Guid>(
                name: "product_variant_id",
                schema: "public",
                table: "sale_items",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "minimum_selling_price",
                schema: "public",
                table: "products",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "wholesale_price",
                schema: "public",
                table: "products",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "minimum_selling_price",
                schema: "public",
                table: "product_variants",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "wholesale_price",
                schema: "public",
                table: "product_variants",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_products_wholesale_price_non_negative",
                schema: "public",
                table: "products",
                sql: "wholesale_price IS NULL OR wholesale_price >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_products_msp_non_negative",
                schema: "public",
                table: "products",
                sql: "minimum_selling_price IS NULL OR minimum_selling_price >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_product_variants_wholesale_price_non_negative",
                schema: "public",
                table: "product_variants",
                sql: "wholesale_price IS NULL OR wholesale_price >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_product_variants_msp_non_negative",
                schema: "public",
                table: "product_variants",
                sql: "minimum_selling_price IS NULL OR minimum_selling_price >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_users_max_discount_percent_range",
                schema: "public",
                table: "users",
                sql: "max_discount_percent IS NULL OR (max_discount_percent >= 0 AND max_discount_percent <= 100)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_users_max_discount_amount_non_negative",
                schema: "public",
                table: "users",
                sql: "max_discount_amount IS NULL OR max_discount_amount >= 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_products_wholesale_price_non_negative",
                schema: "public",
                table: "products");

            migrationBuilder.DropCheckConstraint(
                name: "ck_products_msp_non_negative",
                schema: "public",
                table: "products");

            migrationBuilder.DropCheckConstraint(
                name: "ck_product_variants_wholesale_price_non_negative",
                schema: "public",
                table: "product_variants");

            migrationBuilder.DropCheckConstraint(
                name: "ck_product_variants_msp_non_negative",
                schema: "public",
                table: "product_variants");

            migrationBuilder.DropCheckConstraint(
                name: "ck_users_max_discount_percent_range",
                schema: "public",
                table: "users");

            migrationBuilder.DropCheckConstraint(
                name: "ck_users_max_discount_amount_non_negative",
                schema: "public",
                table: "users");
            migrationBuilder.DropColumn(
                name: "max_discount_amount",
                schema: "public",
                table: "users");

            migrationBuilder.DropColumn(
                name: "max_discount_percent",
                schema: "public",
                table: "users");

            migrationBuilder.DropColumn(
                name: "below_msp_approval_request_id",
                schema: "public",
                table: "sales");

            migrationBuilder.DropColumn(
                name: "excess_discount_approval_request_id",
                schema: "public",
                table: "sales");

            migrationBuilder.DropColumn(
                name: "price_tier",
                schema: "public",
                table: "sale_items");

            migrationBuilder.DropColumn(
                name: "product_variant_id",
                schema: "public",
                table: "sale_items");

            migrationBuilder.DropColumn(
                name: "minimum_selling_price",
                schema: "public",
                table: "products");

            migrationBuilder.DropColumn(
                name: "wholesale_price",
                schema: "public",
                table: "products");

            migrationBuilder.DropColumn(
                name: "minimum_selling_price",
                schema: "public",
                table: "product_variants");

            migrationBuilder.DropColumn(
                name: "wholesale_price",
                schema: "public",
                table: "product_variants");
        }
    }
}
