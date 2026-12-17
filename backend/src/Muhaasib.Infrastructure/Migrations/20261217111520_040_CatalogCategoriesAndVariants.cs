using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Muhaasib.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class _040_CatalogCategoriesAndVariants : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_branch_inventory_tenant_branch_product",
                schema: "public",
                table: "branch_inventory");

            migrationBuilder.AddColumn<string>(
                name: "attribute_values",
                schema: "public",
                table: "products",
                type: "jsonb",
                nullable: false,
                defaultValueSql: "'{}'::jsonb");

            migrationBuilder.AddColumn<Guid>(
                name: "category_id",
                schema: "public",
                table: "products",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                schema: "public",
                table: "products",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.AddColumn<Guid>(
                name: "product_variant_id",
                schema: "public",
                table: "inventory_movements",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "product_variant_id",
                schema: "public",
                table: "branch_inventory",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "product_categories",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_product_categories", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "product_variants",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sku = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    sell_price = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    purchase_price = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false, defaultValue: 0m),
                    attribute_values = table.Column<string>(type: "jsonb", nullable: false, defaultValueSql: "'{}'::jsonb"),
                    is_default = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_product_variants", x => x.id);
                    table.ForeignKey(
                        name: "FK_product_variants_products_product_id",
                        column: x => x.product_id,
                        principalSchema: "public",
                        principalTable: "products",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "category_attributes",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    category_id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    data_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    is_required = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    unit = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    allowed_values = table.Column<string>(type: "jsonb", nullable: false, defaultValueSql: "'[]'::jsonb"),
                    sort_order = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_category_attributes", x => x.id);
                    table.ForeignKey(
                        name: "FK_category_attributes_product_categories_category_id",
                        column: x => x.category_id,
                        principalSchema: "public",
                        principalTable: "product_categories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_products_category_id",
                schema: "public",
                table: "products",
                column: "category_id");

            migrationBuilder.CreateIndex(
                name: "ix_products_tenant_cat_id",
                schema: "public",
                table: "products",
                columns: new[] { "tenant_id", "category_id" });

            migrationBuilder.CreateIndex(
                name: "IX_branch_inventory_product_variant_id",
                schema: "public",
                table: "branch_inventory",
                column: "product_variant_id");

            migrationBuilder.CreateIndex(
                name: "ux_branch_inventory_tenant_branch_product_no_variant",
                schema: "public",
                table: "branch_inventory",
                columns: new[] { "tenant_id", "branch_id", "product_id" },
                unique: true,
                filter: "product_variant_id IS NULL");

            migrationBuilder.CreateIndex(
                name: "ux_branch_inventory_tenant_branch_variant",
                schema: "public",
                table: "branch_inventory",
                columns: new[] { "tenant_id", "branch_id", "product_variant_id" },
                unique: true,
                filter: "product_variant_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_category_attributes_category_key",
                schema: "public",
                table: "category_attributes",
                columns: new[] { "category_id", "key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_product_categories_tenant_name",
                schema: "public",
                table: "product_categories",
                columns: new[] { "tenant_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_product_variants_product_id",
                schema: "public",
                table: "product_variants",
                column: "product_id");

            migrationBuilder.CreateIndex(
                name: "ix_product_variants_tenant_product",
                schema: "public",
                table: "product_variants",
                columns: new[] { "tenant_id", "product_id" });

            migrationBuilder.CreateIndex(
                name: "ux_product_variants_tenant_sku",
                schema: "public",
                table: "product_variants",
                columns: new[] { "tenant_id", "sku" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_branch_inventory_product_variants_product_variant_id",
                schema: "public",
                table: "branch_inventory",
                column: "product_variant_id",
                principalSchema: "public",
                principalTable: "product_variants",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_products_product_categories_category_id",
                schema: "public",
                table: "products",
                column: "category_id",
                principalSchema: "public",
                principalTable: "product_categories",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.Sql("""
                CREATE UNIQUE INDEX IF NOT EXISTS ux_product_categories_tenant_lower_name
                    ON public.product_categories (tenant_id, lower(btrim(name)));

                CREATE UNIQUE INDEX IF NOT EXISTS ux_product_variants_tenant_lower_sku
                    ON public.product_variants (tenant_id, lower(btrim(sku)));

                CREATE INDEX IF NOT EXISTS ix_products_attribute_values_gin
                    ON public.products USING gin (attribute_values);

                CREATE INDEX IF NOT EXISTS ix_product_variants_attribute_values_gin
                    ON public.product_variants USING gin (attribute_values);

                ALTER TABLE public.product_categories ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.product_categories FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation_policy ON public.product_categories
                USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

                ALTER TABLE public.category_attributes ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.category_attributes FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation_policy ON public.category_attributes
                USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

                ALTER TABLE public.product_variants ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.product_variants FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation_policy ON public.product_variants
                USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP INDEX IF EXISTS public.ix_products_attribute_values_gin;
                DROP INDEX IF EXISTS public.ix_product_variants_attribute_values_gin;
                DROP INDEX IF EXISTS public.ux_product_categories_tenant_lower_name;
                DROP INDEX IF EXISTS public.ux_product_variants_tenant_lower_sku;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_branch_inventory_product_variants_product_variant_id",
                schema: "public",
                table: "branch_inventory");

            migrationBuilder.DropForeignKey(
                name: "FK_products_product_categories_category_id",
                schema: "public",
                table: "products");

            migrationBuilder.DropTable(
                name: "category_attributes",
                schema: "public");

            migrationBuilder.DropTable(
                name: "product_variants",
                schema: "public");

            migrationBuilder.DropTable(
                name: "product_categories",
                schema: "public");

            migrationBuilder.DropIndex(
                name: "IX_products_category_id",
                schema: "public",
                table: "products");

            migrationBuilder.DropIndex(
                name: "ix_products_tenant_cat_id",
                schema: "public",
                table: "products");

            migrationBuilder.DropIndex(
                name: "IX_branch_inventory_product_variant_id",
                schema: "public",
                table: "branch_inventory");

            migrationBuilder.DropIndex(
                name: "ux_branch_inventory_tenant_branch_product_no_variant",
                schema: "public",
                table: "branch_inventory");

            migrationBuilder.DropIndex(
                name: "ux_branch_inventory_tenant_branch_variant",
                schema: "public",
                table: "branch_inventory");

            migrationBuilder.DropColumn(
                name: "attribute_values",
                schema: "public",
                table: "products");

            migrationBuilder.DropColumn(
                name: "category_id",
                schema: "public",
                table: "products");

            migrationBuilder.DropColumn(
                name: "xmin",
                schema: "public",
                table: "products");

            migrationBuilder.DropColumn(
                name: "product_variant_id",
                schema: "public",
                table: "inventory_movements");

            migrationBuilder.DropColumn(
                name: "product_variant_id",
                schema: "public",
                table: "branch_inventory");

            migrationBuilder.CreateIndex(
                name: "ix_branch_inventory_tenant_branch_product",
                schema: "public",
                table: "branch_inventory",
                columns: new[] { "tenant_id", "branch_id", "product_id" },
                unique: true);
        }
    }
}
