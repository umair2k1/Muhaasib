using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Muhaasib.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class _042_ProductBarcodes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "product_barcodes",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_variant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    barcode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    normalized_barcode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    barcode_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    format = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    is_primary = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_product_barcodes", x => x.id);
                    table.ForeignKey(
                        name: "FK_product_barcodes_product_variants_product_variant_id",
                        column: x => x.product_variant_id,
                        principalSchema: "public",
                        principalTable: "product_variants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_product_barcodes_products_product_id",
                        column: x => x.product_id,
                        principalSchema: "public",
                        principalTable: "products",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_product_barcodes_product_id",
                schema: "public",
                table: "product_barcodes",
                column: "product_id");

            migrationBuilder.CreateIndex(
                name: "IX_product_barcodes_product_variant_id",
                schema: "public",
                table: "product_barcodes",
                column: "product_variant_id");

            migrationBuilder.CreateIndex(
                name: "ix_product_barcodes_tenant_normalized_barcode",
                schema: "public",
                table: "product_barcodes",
                columns: new[] { "tenant_id", "normalized_barcode" });

            migrationBuilder.CreateIndex(
                name: "ix_product_barcodes_tenant_variant",
                schema: "public",
                table: "product_barcodes",
                columns: new[] { "tenant_id", "product_variant_id" });

            migrationBuilder.CreateIndex(
                name: "ux_product_barcodes_tenant_variant_barcode",
                schema: "public",
                table: "product_barcodes",
                columns: new[] { "tenant_id", "product_variant_id", "normalized_barcode" },
                unique: true);

            migrationBuilder.Sql("""
                ALTER TABLE public.product_barcodes ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.product_barcodes FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation_policy ON public.product_barcodes
                USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP POLICY IF EXISTS tenant_isolation_policy ON public.product_barcodes;
                """);

            migrationBuilder.DropTable(
                name: "product_barcodes",
                schema: "public");
        }
    }
}
