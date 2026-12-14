using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Muhaasib.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class _034_RemovePhoneZoneLeftovers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "down_payment",
                schema: "public",
                table: "sales");

            migrationBuilder.DropColumn(
                name: "emi_details",
                schema: "public",
                table: "sales");

            migrationBuilder.DropColumn(
                name: "finance_provider",
                schema: "public",
                table: "sales");

            migrationBuilder.DropColumn(
                name: "financer_name",
                schema: "public",
                table: "sales");

            migrationBuilder.DropColumn(
                name: "is_margin_scheme",
                schema: "public",
                table: "sale_items");

            migrationBuilder.DropColumn(
                name: "is_margin_scheme",
                schema: "public",
                table: "products");

            migrationBuilder.AlterColumn<string>(
                name: "category",
                schema: "public",
                table: "products",
                type: "character varying(100)",
                maxLength: 100,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "text");

            migrationBuilder.Sql("""
                ALTER TABLE public.products DROP CONSTRAINT IF EXISTS ck_products_category;
                ALTER TABLE public.products ADD CONSTRAINT ck_products_category CHECK (char_length(btrim(category)) > 0);

                ALTER TABLE public.sales DROP CONSTRAINT IF EXISTS ck_sales_payment_mode;
                ALTER TABLE public.sales ADD CONSTRAINT ck_sales_payment_mode CHECK (payment_mode IS NULL OR payment_mode IN ('Cash','UPI','Card','Credit')) NOT VALID;

                DELETE FROM public.settings WHERE key = 'pos.finance_providers';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE public.products DROP CONSTRAINT IF EXISTS ck_products_category;
                ALTER TABLE public.products ADD CONSTRAINT ck_products_category CHECK (category IN ('NewPhone','UsedPhone','Accessory')) NOT VALID;

                ALTER TABLE public.sales DROP CONSTRAINT IF EXISTS ck_sales_payment_mode;
                ALTER TABLE public.sales ADD CONSTRAINT ck_sales_payment_mode CHECK (payment_mode IS NULL OR payment_mode IN ('Cash','UPI','Card','Credit','Finance')) NOT VALID;
                """);

            migrationBuilder.AddColumn<decimal>(
                name: "down_payment",
                schema: "public",
                table: "sales",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "emi_details",
                schema: "public",
                table: "sales",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "finance_provider",
                schema: "public",
                table: "sales",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "financer_name",
                schema: "public",
                table: "sales",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_margin_scheme",
                schema: "public",
                table: "sale_items",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AlterColumn<string>(
                name: "category",
                schema: "public",
                table: "products",
                type: "text",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(100)",
                oldMaxLength: 100);

            migrationBuilder.AddColumn<bool>(
                name: "is_margin_scheme",
                schema: "public",
                table: "products",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }
    }
}
