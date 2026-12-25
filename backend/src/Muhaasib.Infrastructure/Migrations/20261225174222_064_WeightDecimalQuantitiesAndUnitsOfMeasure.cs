using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Muhaasib.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class _064_WeightDecimalQuantitiesAndUnitsOfMeasure : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<decimal>(
                name: "total_qty",
                schema: "public",
                table: "supplier_returns",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AlterColumn<decimal>(
                name: "qty",
                schema: "public",
                table: "supplier_return_items",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AlterColumn<decimal>(
                name: "system_qty",
                schema: "public",
                table: "stock_count_lines",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AlterColumn<decimal>(
                name: "counted_qty",
                schema: "public",
                table: "stock_count_lines",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AlterColumn<decimal>(
                name: "qty",
                schema: "public",
                table: "sale_items",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddColumn<decimal>(
                name: "entered_qty",
                schema: "public",
                table: "sale_items",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "entered_unit",
                schema: "public",
                table: "sale_items",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "unit_of_measure_snapshot",
                schema: "public",
                table: "sale_items",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "pcs");

            migrationBuilder.AlterColumn<decimal>(
                name: "qty",
                schema: "public",
                table: "sale_exchange_items",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AlterColumn<decimal>(
                name: "qty",
                schema: "public",
                table: "purchases",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddColumn<bool>(
                name: "allow_decimal_qty",
                schema: "public",
                table: "products",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "secondary_to_base_factor",
                schema: "public",
                table: "products",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "secondary_unit_of_measure",
                schema: "public",
                table: "products",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "unit_of_measure",
                schema: "public",
                table: "products",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "pcs");

            migrationBuilder.AddColumn<bool>(
                name: "allow_decimal_qty",
                schema: "public",
                table: "product_variants",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "secondary_to_base_factor",
                schema: "public",
                table: "product_variants",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "secondary_unit_of_measure",
                schema: "public",
                table: "product_variants",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "unit_of_measure",
                schema: "public",
                table: "product_variants",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "shortage_qty",
                schema: "public",
                table: "pending_stock_discrepancies",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AlterColumn<decimal>(
                name: "requested_qty",
                schema: "public",
                table: "pending_stock_discrepancies",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AlterColumn<decimal>(
                name: "available_qty_before_sale",
                schema: "public",
                table: "pending_stock_discrepancies",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AlterColumn<decimal>(
                name: "adjustment_qty",
                schema: "public",
                table: "pending_stock_discrepancies",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "quantity",
                schema: "public",
                table: "opening_balance_staged_lines",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "short_qty",
                schema: "public",
                table: "inventory_transfers",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 0m,
                oldClrType: typeof(int),
                oldType: "integer",
                oldDefaultValue: 0);

            migrationBuilder.AlterColumn<decimal>(
                name: "received_qty",
                schema: "public",
                table: "inventory_transfers",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 0m,
                oldClrType: typeof(int),
                oldType: "integer",
                oldDefaultValue: 0);

            migrationBuilder.AlterColumn<decimal>(
                name: "qty",
                schema: "public",
                table: "inventory_transfers",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AlterColumn<decimal>(
                name: "damaged_qty",
                schema: "public",
                table: "inventory_transfers",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 0m,
                oldClrType: typeof(int),
                oldType: "integer",
                oldDefaultValue: 0);

            migrationBuilder.AlterColumn<decimal>(
                name: "short_qty",
                schema: "public",
                table: "inventory_transfer_receipts",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 0m,
                oldClrType: typeof(int),
                oldType: "integer",
                oldDefaultValue: 0);

            migrationBuilder.AlterColumn<decimal>(
                name: "received_qty",
                schema: "public",
                table: "inventory_transfer_receipts",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 0m,
                oldClrType: typeof(int),
                oldType: "integer",
                oldDefaultValue: 0);

            migrationBuilder.AlterColumn<decimal>(
                name: "damaged_qty",
                schema: "public",
                table: "inventory_transfer_receipts",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 0m,
                oldClrType: typeof(int),
                oldType: "integer",
                oldDefaultValue: 0);

            migrationBuilder.AlterColumn<decimal>(
                name: "qty",
                schema: "public",
                table: "inventory_transfer_discrepancies",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AlterColumn<decimal>(
                name: "qty_delta",
                schema: "public",
                table: "inventory_movements",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AlterColumn<decimal>(
                name: "total_qty",
                schema: "public",
                table: "inventory_cost_pools",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 0m,
                oldClrType: typeof(int),
                oldType: "integer",
                oldDefaultValue: 0);

            migrationBuilder.AlterColumn<decimal>(
                name: "previous_total_qty",
                schema: "public",
                table: "inventory_cost_history",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AlterColumn<decimal>(
                name: "new_total_qty",
                schema: "public",
                table: "inventory_cost_history",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AlterColumn<decimal>(
                name: "added_qty",
                schema: "public",
                table: "inventory_cost_history",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AlterColumn<decimal>(
                name: "quantity",
                schema: "public",
                table: "customer_savings_gifts",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AlterColumn<decimal>(
                name: "stock_qty",
                schema: "public",
                table: "branch_inventory",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 0m,
                oldClrType: typeof(int),
                oldType: "integer",
                oldDefaultValue: 0);

            migrationBuilder.AlterColumn<decimal>(
                name: "low_stock_threshold",
                schema: "public",
                table: "branch_inventory",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 3m,
                oldClrType: typeof(int),
                oldType: "integer",
                oldDefaultValue: 3);

            migrationBuilder.AlterColumn<decimal>(
                name: "in_transit_qty",
                schema: "public",
                table: "branch_inventory",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 0m,
                oldClrType: typeof(int),
                oldType: "integer",
                oldDefaultValue: 0);

            migrationBuilder.AlterColumn<decimal>(
                name: "damaged_qty",
                schema: "public",
                table: "branch_inventory",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 0m,
                oldClrType: typeof(int),
                oldType: "integer",
                oldDefaultValue: 0);

            migrationBuilder.AddCheckConstraint(
                name: "ck_products_secondary_uom_pair",
                schema: "public",
                table: "products",
                sql: "(secondary_unit_of_measure IS NULL AND secondary_to_base_factor IS NULL) OR (secondary_unit_of_measure IS NOT NULL AND secondary_to_base_factor > 0 AND secondary_unit_of_measure <> unit_of_measure AND secondary_unit_of_measure IN ('pcs','kg','g','L','ml','m','cm','box','pack','bag'))");

            migrationBuilder.AddCheckConstraint(
                name: "ck_products_serialized_no_decimal",
                schema: "public",
                table: "products",
                sql: "NOT (is_serialized AND allow_decimal_qty)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_products_unit_of_measure",
                schema: "public",
                table: "products",
                sql: "unit_of_measure IN ('pcs','kg','g','L','ml','m','cm','box','pack','bag')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_product_variants_secondary_uom_pair",
                schema: "public",
                table: "product_variants",
                sql: "(secondary_unit_of_measure IS NULL AND secondary_to_base_factor IS NULL) OR (secondary_unit_of_measure IS NOT NULL AND secondary_to_base_factor > 0 AND secondary_unit_of_measure IN ('pcs','kg','g','L','ml','m','cm','box','pack','bag') AND (unit_of_measure IS NULL OR secondary_unit_of_measure <> unit_of_measure))");

            migrationBuilder.AddCheckConstraint(
                name: "ck_product_variants_unit_of_measure",
                schema: "public",
                table: "product_variants",
                sql: "unit_of_measure IS NULL OR unit_of_measure IN ('pcs','kg','g','L','ml','m','cm','box','pack','bag')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sale_items_entered_qty",
                schema: "public",
                table: "sale_items",
                sql: "entered_qty IS NULL OR entered_qty > 0");

            migrationBuilder.Sql(@"
                DROP FUNCTION IF EXISTS public.release_branch_in_transit_stock(uuid, uuid, uuid, uuid, integer);

                CREATE OR REPLACE FUNCTION public.release_branch_in_transit_stock(
                    p_tenant_id uuid,
                    p_from_branch_id uuid,
                    p_product_id uuid,
                    p_product_variant_id uuid,
                    p_qty numeric)
                RETURNS boolean
                LANGUAGE plpgsql
                SECURITY DEFINER
                AS $$
                DECLARE
                    v_affected integer;
                BEGIN
                    IF session_user = 'storeos_app'
                       AND NULLIF(current_setting('app.tenant_id', true), '')::uuid IS DISTINCT FROM p_tenant_id THEN
                        RAISE EXCEPTION 'Tenant mismatch for release_branch_in_transit_stock' USING ERRCODE = '42501';
                    END IF;

                    IF p_qty IS NULL OR p_qty <= 0 THEN
                        RETURN false;
                    END IF;

                    UPDATE public.branch_inventory
                    SET in_transit_qty = in_transit_qty - p_qty
                    WHERE tenant_id = p_tenant_id
                      AND branch_id = p_from_branch_id
                      AND product_id = p_product_id
                      AND product_variant_id IS NOT DISTINCT FROM p_product_variant_id
                      AND in_transit_qty >= p_qty;

                    GET DIAGNOSTICS v_affected = ROW_COUNT;
                    RETURN v_affected > 0;
                END;
                $$;

                REVOKE ALL ON FUNCTION public.release_branch_in_transit_stock(uuid, uuid, uuid, uuid, numeric) FROM PUBLIC;
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'storeos_app') THEN
                        GRANT EXECUTE ON FUNCTION public.release_branch_in_transit_stock(uuid, uuid, uuid, uuid, numeric) TO storeos_app;
                    END IF;
                END $$;
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
                DROP FUNCTION IF EXISTS public.release_branch_in_transit_stock(uuid, uuid, uuid, uuid, numeric);

                CREATE OR REPLACE FUNCTION public.release_branch_in_transit_stock(
                    p_tenant_id uuid,
                    p_from_branch_id uuid,
                    p_product_id uuid,
                    p_product_variant_id uuid,
                    p_qty integer)
                RETURNS boolean
                LANGUAGE plpgsql
                SECURITY DEFINER
                AS $$
                DECLARE
                    v_affected integer;
                BEGIN
                    IF session_user = 'storeos_app'
                       AND NULLIF(current_setting('app.tenant_id', true), '')::uuid IS DISTINCT FROM p_tenant_id THEN
                        RAISE EXCEPTION 'Tenant mismatch for release_branch_in_transit_stock' USING ERRCODE = '42501';
                    END IF;

                    IF p_qty IS NULL OR p_qty <= 0 THEN
                        RETURN false;
                    END IF;

                    UPDATE public.branch_inventory
                    SET in_transit_qty = in_transit_qty - p_qty
                    WHERE tenant_id = p_tenant_id
                      AND branch_id = p_from_branch_id
                      AND product_id = p_product_id
                      AND product_variant_id IS NOT DISTINCT FROM p_product_variant_id
                      AND in_transit_qty >= p_qty;

                    GET DIAGNOSTICS v_affected = ROW_COUNT;
                    RETURN v_affected > 0;
                END;
                $$;

                REVOKE ALL ON FUNCTION public.release_branch_in_transit_stock(uuid, uuid, uuid, uuid, integer) FROM PUBLIC;
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'storeos_app') THEN
                        GRANT EXECUTE ON FUNCTION public.release_branch_in_transit_stock(uuid, uuid, uuid, uuid, integer) TO storeos_app;
                    END IF;
                END $$;
            ");

            migrationBuilder.DropCheckConstraint(
                name: "ck_sale_items_entered_qty",
                schema: "public",
                table: "sale_items");
            migrationBuilder.DropCheckConstraint(
                name: "ck_products_secondary_uom_pair",
                schema: "public",
                table: "products");

            migrationBuilder.DropCheckConstraint(
                name: "ck_products_serialized_no_decimal",
                schema: "public",
                table: "products");

            migrationBuilder.DropCheckConstraint(
                name: "ck_products_unit_of_measure",
                schema: "public",
                table: "products");

            migrationBuilder.DropCheckConstraint(
                name: "ck_product_variants_secondary_uom_pair",
                schema: "public",
                table: "product_variants");

            migrationBuilder.DropCheckConstraint(
                name: "ck_product_variants_unit_of_measure",
                schema: "public",
                table: "product_variants");

            migrationBuilder.DropColumn(
                name: "entered_qty",
                schema: "public",
                table: "sale_items");

            migrationBuilder.DropColumn(
                name: "entered_unit",
                schema: "public",
                table: "sale_items");

            migrationBuilder.DropColumn(
                name: "unit_of_measure_snapshot",
                schema: "public",
                table: "sale_items");

            migrationBuilder.DropColumn(
                name: "allow_decimal_qty",
                schema: "public",
                table: "products");

            migrationBuilder.DropColumn(
                name: "secondary_to_base_factor",
                schema: "public",
                table: "products");

            migrationBuilder.DropColumn(
                name: "secondary_unit_of_measure",
                schema: "public",
                table: "products");

            migrationBuilder.DropColumn(
                name: "unit_of_measure",
                schema: "public",
                table: "products");

            migrationBuilder.DropColumn(
                name: "allow_decimal_qty",
                schema: "public",
                table: "product_variants");

            migrationBuilder.DropColumn(
                name: "secondary_to_base_factor",
                schema: "public",
                table: "product_variants");

            migrationBuilder.DropColumn(
                name: "secondary_unit_of_measure",
                schema: "public",
                table: "product_variants");

            migrationBuilder.DropColumn(
                name: "unit_of_measure",
                schema: "public",
                table: "product_variants");

            migrationBuilder.AlterColumn<int>(
                name: "total_qty",
                schema: "public",
                table: "supplier_returns",
                type: "integer",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,3)",
                oldPrecision: 18,
                oldScale: 3);

            migrationBuilder.AlterColumn<int>(
                name: "qty",
                schema: "public",
                table: "supplier_return_items",
                type: "integer",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,3)",
                oldPrecision: 18,
                oldScale: 3);

            migrationBuilder.AlterColumn<int>(
                name: "system_qty",
                schema: "public",
                table: "stock_count_lines",
                type: "integer",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,3)",
                oldPrecision: 18,
                oldScale: 3);

            migrationBuilder.AlterColumn<int>(
                name: "counted_qty",
                schema: "public",
                table: "stock_count_lines",
                type: "integer",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,3)",
                oldPrecision: 18,
                oldScale: 3);

            migrationBuilder.AlterColumn<int>(
                name: "qty",
                schema: "public",
                table: "sale_items",
                type: "integer",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,3)",
                oldPrecision: 18,
                oldScale: 3);

            migrationBuilder.AlterColumn<int>(
                name: "qty",
                schema: "public",
                table: "sale_exchange_items",
                type: "integer",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,3)",
                oldPrecision: 18,
                oldScale: 3);

            migrationBuilder.AlterColumn<int>(
                name: "qty",
                schema: "public",
                table: "purchases",
                type: "integer",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,3)",
                oldPrecision: 18,
                oldScale: 3);

            migrationBuilder.AlterColumn<int>(
                name: "shortage_qty",
                schema: "public",
                table: "pending_stock_discrepancies",
                type: "integer",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,3)",
                oldPrecision: 18,
                oldScale: 3);

            migrationBuilder.AlterColumn<int>(
                name: "requested_qty",
                schema: "public",
                table: "pending_stock_discrepancies",
                type: "integer",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,3)",
                oldPrecision: 18,
                oldScale: 3);

            migrationBuilder.AlterColumn<int>(
                name: "available_qty_before_sale",
                schema: "public",
                table: "pending_stock_discrepancies",
                type: "integer",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,3)",
                oldPrecision: 18,
                oldScale: 3);

            migrationBuilder.AlterColumn<int>(
                name: "adjustment_qty",
                schema: "public",
                table: "pending_stock_discrepancies",
                type: "integer",
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,3)",
                oldPrecision: 18,
                oldScale: 3,
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "quantity",
                schema: "public",
                table: "opening_balance_staged_lines",
                type: "integer",
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,3)",
                oldPrecision: 18,
                oldScale: 3,
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "short_qty",
                schema: "public",
                table: "inventory_transfers",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,3)",
                oldPrecision: 18,
                oldScale: 3,
                oldDefaultValue: 0m);

            migrationBuilder.AlterColumn<int>(
                name: "received_qty",
                schema: "public",
                table: "inventory_transfers",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,3)",
                oldPrecision: 18,
                oldScale: 3,
                oldDefaultValue: 0m);

            migrationBuilder.AlterColumn<int>(
                name: "qty",
                schema: "public",
                table: "inventory_transfers",
                type: "integer",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,3)",
                oldPrecision: 18,
                oldScale: 3);

            migrationBuilder.AlterColumn<int>(
                name: "damaged_qty",
                schema: "public",
                table: "inventory_transfers",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,3)",
                oldPrecision: 18,
                oldScale: 3,
                oldDefaultValue: 0m);

            migrationBuilder.AlterColumn<int>(
                name: "short_qty",
                schema: "public",
                table: "inventory_transfer_receipts",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,3)",
                oldPrecision: 18,
                oldScale: 3,
                oldDefaultValue: 0m);

            migrationBuilder.AlterColumn<int>(
                name: "received_qty",
                schema: "public",
                table: "inventory_transfer_receipts",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,3)",
                oldPrecision: 18,
                oldScale: 3,
                oldDefaultValue: 0m);

            migrationBuilder.AlterColumn<int>(
                name: "damaged_qty",
                schema: "public",
                table: "inventory_transfer_receipts",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,3)",
                oldPrecision: 18,
                oldScale: 3,
                oldDefaultValue: 0m);

            migrationBuilder.AlterColumn<int>(
                name: "qty",
                schema: "public",
                table: "inventory_transfer_discrepancies",
                type: "integer",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,3)",
                oldPrecision: 18,
                oldScale: 3);

            migrationBuilder.AlterColumn<int>(
                name: "qty_delta",
                schema: "public",
                table: "inventory_movements",
                type: "integer",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,3)",
                oldPrecision: 18,
                oldScale: 3);

            migrationBuilder.AlterColumn<int>(
                name: "total_qty",
                schema: "public",
                table: "inventory_cost_pools",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,3)",
                oldPrecision: 18,
                oldScale: 3,
                oldDefaultValue: 0m);

            migrationBuilder.AlterColumn<int>(
                name: "previous_total_qty",
                schema: "public",
                table: "inventory_cost_history",
                type: "integer",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,3)",
                oldPrecision: 18,
                oldScale: 3);

            migrationBuilder.AlterColumn<int>(
                name: "new_total_qty",
                schema: "public",
                table: "inventory_cost_history",
                type: "integer",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,3)",
                oldPrecision: 18,
                oldScale: 3);

            migrationBuilder.AlterColumn<int>(
                name: "added_qty",
                schema: "public",
                table: "inventory_cost_history",
                type: "integer",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,3)",
                oldPrecision: 18,
                oldScale: 3);

            migrationBuilder.AlterColumn<int>(
                name: "quantity",
                schema: "public",
                table: "customer_savings_gifts",
                type: "integer",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,3)",
                oldPrecision: 18,
                oldScale: 3);

            migrationBuilder.AlterColumn<int>(
                name: "stock_qty",
                schema: "public",
                table: "branch_inventory",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,3)",
                oldPrecision: 18,
                oldScale: 3,
                oldDefaultValue: 0m);

            migrationBuilder.AlterColumn<int>(
                name: "low_stock_threshold",
                schema: "public",
                table: "branch_inventory",
                type: "integer",
                nullable: false,
                defaultValue: 3,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,3)",
                oldPrecision: 18,
                oldScale: 3,
                oldDefaultValue: 3m);

            migrationBuilder.AlterColumn<int>(
                name: "in_transit_qty",
                schema: "public",
                table: "branch_inventory",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,3)",
                oldPrecision: 18,
                oldScale: 3,
                oldDefaultValue: 0m);

            migrationBuilder.AlterColumn<int>(
                name: "damaged_qty",
                schema: "public",
                table: "branch_inventory",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,3)",
                oldPrecision: 18,
                oldScale: 3,
                oldDefaultValue: 0m);
        }
    }
}
