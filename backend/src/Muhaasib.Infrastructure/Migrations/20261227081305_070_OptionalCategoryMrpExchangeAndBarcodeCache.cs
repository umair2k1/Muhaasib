using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Muhaasib.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class _070_OptionalCategoryMrpExchangeAndBarcodeCache : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "category",
                schema: "public",
                table: "products",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(100)",
                oldMaxLength: 100);

            migrationBuilder.AddColumn<decimal>(
                name: "exchange_price",
                schema: "public",
                table: "products",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "mrp",
                schema: "public",
                table: "products",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "exchange_price",
                schema: "public",
                table: "product_variants",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "mrp",
                schema: "public",
                table: "product_variants",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "external_barcode_cache",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    normalized_barcode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    raw_barcode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    found = table.Column<bool>(type: "boolean", nullable: false),
                    product_name = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: true),
                    brand = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    category_hint = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    sub_category = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    manufacturer = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    country_of_origin = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    quantity_label = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    suggested_hsn_code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    suggested_gst_rate = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: true),
                    hsn_from_provider = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    mrp = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    is_verified = table.Column<bool>(type: "boolean", nullable: true),
                    source_provider = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    fetched_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_external_barcode_cache", x => x.id);
                    table.CheckConstraint("ck_external_barcode_cache_mrp_non_negative", "mrp IS NULL OR mrp >= 0");
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_products_exchange_price_non_negative",
                schema: "public",
                table: "products",
                sql: "exchange_price IS NULL OR exchange_price >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_products_mrp_non_negative",
                schema: "public",
                table: "products",
                sql: "mrp IS NULL OR mrp >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_product_variants_exchange_price_non_negative",
                schema: "public",
                table: "product_variants",
                sql: "exchange_price IS NULL OR exchange_price >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_product_variants_mrp_non_negative",
                schema: "public",
                table: "product_variants",
                sql: "mrp IS NULL OR mrp >= 0");

            migrationBuilder.CreateIndex(
                name: "ux_external_barcode_cache_tenant_barcode",
                schema: "public",
                table: "external_barcode_cache",
                columns: new[] { "tenant_id", "normalized_barcode" },
                unique: true);

            migrationBuilder.Sql("""
                ALTER TABLE public.external_barcode_cache ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.external_barcode_cache FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation_policy ON public.external_barcode_cache
                USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "external_barcode_cache",
                schema: "public");

            migrationBuilder.DropCheckConstraint(
                name: "ck_products_exchange_price_non_negative",
                schema: "public",
                table: "products");

            migrationBuilder.DropCheckConstraint(
                name: "ck_products_mrp_non_negative",
                schema: "public",
                table: "products");

            migrationBuilder.DropCheckConstraint(
                name: "ck_product_variants_exchange_price_non_negative",
                schema: "public",
                table: "product_variants");

            migrationBuilder.DropCheckConstraint(
                name: "ck_product_variants_mrp_non_negative",
                schema: "public",
                table: "product_variants");

            migrationBuilder.DropColumn(
                name: "exchange_price",
                schema: "public",
                table: "products");

            migrationBuilder.DropColumn(
                name: "mrp",
                schema: "public",
                table: "products");

            migrationBuilder.DropColumn(
                name: "exchange_price",
                schema: "public",
                table: "product_variants");

            migrationBuilder.DropColumn(
                name: "mrp",
                schema: "public",
                table: "product_variants");

            migrationBuilder.AlterColumn<string>(
                name: "category",
                schema: "public",
                table: "products",
                type: "character varying(100)",
                maxLength: 100,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "character varying(100)",
                oldMaxLength: 100,
                oldNullable: true);
        }
    }
}
