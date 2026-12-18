using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Muhaasib.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class _045_TransferInTransitAndDiscrepancies : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "close_reason",
                schema: "public",
                table: "inventory_transfers",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "closed_at",
                schema: "public",
                table: "inventory_transfers",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "closed_by",
                schema: "public",
                table: "inventory_transfers",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "damaged_qty",
                schema: "public",
                table: "inventory_transfers",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "dispatched_at",
                schema: "public",
                table: "inventory_transfers",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "dispatched_by",
                schema: "public",
                table: "inventory_transfers",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "received_qty",
                schema: "public",
                table: "inventory_transfers",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "short_qty",
                schema: "public",
                table: "inventory_transfers",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "damaged_qty",
                schema: "public",
                table: "branch_inventory",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "in_transit_qty",
                schema: "public",
                table: "branch_inventory",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "inventory_transfer_receipts",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    transfer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    received_qty = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    damaged_qty = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    short_qty = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    received_by = table.Column<Guid>(type: "uuid", nullable: false),
                    received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    operation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_inventory_transfer_receipts", x => x.id);
                    table.ForeignKey(
                        name: "FK_inventory_transfer_receipts_branches_branch_id",
                        column: x => x.branch_id,
                        principalSchema: "public",
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_inventory_transfer_receipts_inventory_transfers_transfer_id",
                        column: x => x.transfer_id,
                        principalSchema: "public",
                        principalTable: "inventory_transfers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "inventory_transfer_discrepancies",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    transfer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    transfer_receipt_id = table.Column<Guid>(type: "uuid", nullable: true),
                    from_branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    to_branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_variant_id = table.Column<Guid>(type: "uuid", nullable: true),
                    discrepancy_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    qty = table.Column<int>(type: "integer", nullable: false),
                    unit_cost = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    recorded_by = table.Column<Guid>(type: "uuid", nullable: false),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    operation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_inventory_transfer_discrepancies", x => x.id);
                    table.ForeignKey(
                        name: "FK_inventory_transfer_discrepancies_branches_from_branch_id",
                        column: x => x.from_branch_id,
                        principalSchema: "public",
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_inventory_transfer_discrepancies_branches_to_branch_id",
                        column: x => x.to_branch_id,
                        principalSchema: "public",
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_inventory_transfer_discrepancies_inventory_transfer_receipt~",
                        column: x => x.transfer_receipt_id,
                        principalSchema: "public",
                        principalTable: "inventory_transfer_receipts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_inventory_transfer_discrepancies_inventory_transfers_transf~",
                        column: x => x.transfer_id,
                        principalSchema: "public",
                        principalTable: "inventory_transfers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_inventory_transfer_discrepancies_product_variants_product_v~",
                        column: x => x.product_variant_id,
                        principalSchema: "public",
                        principalTable: "product_variants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_inventory_transfer_discrepancies_products_product_id",
                        column: x => x.product_id,
                        principalSchema: "public",
                        principalTable: "products",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_inventory_transfer_discrepancies_from_branch_id",
                schema: "public",
                table: "inventory_transfer_discrepancies",
                column: "from_branch_id");

            migrationBuilder.CreateIndex(
                name: "IX_inventory_transfer_discrepancies_product_id",
                schema: "public",
                table: "inventory_transfer_discrepancies",
                column: "product_id");

            migrationBuilder.CreateIndex(
                name: "IX_inventory_transfer_discrepancies_product_variant_id",
                schema: "public",
                table: "inventory_transfer_discrepancies",
                column: "product_variant_id");

            migrationBuilder.CreateIndex(
                name: "IX_inventory_transfer_discrepancies_to_branch_id",
                schema: "public",
                table: "inventory_transfer_discrepancies",
                column: "to_branch_id");

            migrationBuilder.CreateIndex(
                name: "IX_inventory_transfer_discrepancies_transfer_id",
                schema: "public",
                table: "inventory_transfer_discrepancies",
                column: "transfer_id");

            migrationBuilder.CreateIndex(
                name: "IX_inventory_transfer_discrepancies_transfer_receipt_id",
                schema: "public",
                table: "inventory_transfer_discrepancies",
                column: "transfer_receipt_id");

            migrationBuilder.CreateIndex(
                name: "ix_transfer_discrepancies_tenant_transfer",
                schema: "public",
                table: "inventory_transfer_discrepancies",
                columns: new[] { "tenant_id", "transfer_id" });

            migrationBuilder.CreateIndex(
                name: "IX_inventory_transfer_receipts_branch_id",
                schema: "public",
                table: "inventory_transfer_receipts",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "IX_inventory_transfer_receipts_transfer_id",
                schema: "public",
                table: "inventory_transfer_receipts",
                column: "transfer_id");

            migrationBuilder.CreateIndex(
                name: "ix_transfer_receipts_tenant_transfer",
                schema: "public",
                table: "inventory_transfer_receipts",
                columns: new[] { "tenant_id", "transfer_id" });

            migrationBuilder.Sql("ALTER TABLE public.branch_inventory ADD CONSTRAINT ck_branch_inventory_in_transit_qty CHECK (in_transit_qty >= 0);");
            migrationBuilder.Sql("ALTER TABLE public.branch_inventory ADD CONSTRAINT ck_branch_inventory_damaged_qty CHECK (damaged_qty >= 0);");

            migrationBuilder.Sql("ALTER TABLE public.inventory_transfers DROP CONSTRAINT IF EXISTS ck_inventory_transfers_status;");
            migrationBuilder.Sql("ALTER TABLE public.inventory_transfers ADD CONSTRAINT ck_inventory_transfers_status CHECK (status IN ('Draft','Pending','PartiallyReceived','Received','ClosedWithDiscrepancy'));");
            migrationBuilder.Sql("ALTER TABLE public.inventory_transfers ADD CONSTRAINT ck_inventory_transfers_qtys CHECK (received_qty >= 0 AND damaged_qty >= 0 AND short_qty >= 0 AND (received_qty + damaged_qty + short_qty) <= qty);");

            migrationBuilder.Sql("ALTER TABLE public.inventory_imeis DROP CONSTRAINT IF EXISTS ck_inventory_imeis_status;");
            migrationBuilder.Sql("ALTER TABLE public.inventory_imeis ADD CONSTRAINT ck_inventory_imeis_status CHECK (status IN ('InStock','Sold','ReturnedToSupplier','InTransit','Damaged','Shortage'));");

            migrationBuilder.Sql(@"
                UPDATE public.inventory_transfers
                SET received_qty = qty
                WHERE status = 'Received' AND received_qty = 0;

                UPDATE public.branch_inventory bi
                SET in_transit_qty = bi.in_transit_qty + agg.total_qty
                FROM (
                    SELECT tenant_id, from_branch_id, product_id, product_variant_id, SUM(qty) AS total_qty
                    FROM public.inventory_transfers
                    WHERE status = 'Pending'
                    GROUP BY tenant_id, from_branch_id, product_id, product_variant_id
                ) agg
                WHERE bi.tenant_id = agg.tenant_id
                  AND bi.branch_id = agg.from_branch_id
                  AND bi.product_id = agg.product_id
                  AND bi.product_variant_id IS NOT DISTINCT FROM agg.product_variant_id;
            ");

            migrationBuilder.Sql("ALTER TABLE public.inventory_transfer_receipts ADD CONSTRAINT ck_transfer_receipts_qtys CHECK (received_qty >= 0 AND damaged_qty >= 0 AND short_qty >= 0 AND (received_qty + damaged_qty + short_qty) > 0);");
            migrationBuilder.Sql(@"
                ALTER TABLE public.inventory_transfer_receipts ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.inventory_transfer_receipts FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_branch_isolation_policy ON public.inventory_transfer_receipts USING (
                  tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid
                  AND (
                    COALESCE(NULLIF(current_setting('app.all_branches', true), ''), 'false') = 'true'
                    OR branch_id = ANY (string_to_array(NULLIF(current_setting('app.branch_ids', true), ''), ',')::uuid[])
                  )
                );
            ");

            migrationBuilder.Sql("ALTER TABLE public.inventory_transfer_discrepancies ADD CONSTRAINT ck_transfer_discrepancies_qty CHECK (qty > 0 AND unit_cost >= 0 AND discrepancy_type IN ('Damaged','Shortage'));");
            migrationBuilder.Sql(@"
                ALTER TABLE public.inventory_transfer_discrepancies ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.inventory_transfer_discrepancies FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_branch_dual_isolation_policy ON public.inventory_transfer_discrepancies USING (
                  tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid
                  AND (
                    COALESCE(NULLIF(current_setting('app.all_branches', true), ''), 'false') = 'true'
                    OR from_branch_id = ANY (string_to_array(NULLIF(current_setting('app.branch_ids', true), ''), ',')::uuid[])
                    OR to_branch_id = ANY (string_to_array(NULLIF(current_setting('app.branch_ids', true), ''), ',')::uuid[])
                  )
                );
            ");

            migrationBuilder.Sql(@"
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
            ");

            migrationBuilder.Sql(@"
                REVOKE ALL ON FUNCTION public.release_branch_in_transit_stock(uuid, uuid, uuid, uuid, integer) FROM PUBLIC;
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'storeos_app') THEN
                        REVOKE UPDATE, DELETE, TRUNCATE ON public.inventory_transfer_receipts FROM storeos_app;
                        REVOKE UPDATE, DELETE, TRUNCATE ON public.inventory_transfer_discrepancies FROM storeos_app;
                        GRANT EXECUTE ON FUNCTION public.release_branch_in_transit_stock(uuid, uuid, uuid, uuid, integer) TO storeos_app;
                    END IF;
                END $$;
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS public.release_branch_in_transit_stock(uuid, uuid, uuid, uuid, integer);");
            migrationBuilder.Sql("DROP POLICY IF EXISTS tenant_branch_dual_isolation_policy ON public.inventory_transfer_discrepancies;");
            migrationBuilder.Sql("DROP POLICY IF EXISTS tenant_branch_isolation_policy ON public.inventory_transfer_receipts;");

            migrationBuilder.Sql("ALTER TABLE public.inventory_imeis DROP CONSTRAINT IF EXISTS ck_inventory_imeis_status;");
            migrationBuilder.Sql("ALTER TABLE public.inventory_imeis ADD CONSTRAINT ck_inventory_imeis_status CHECK (status IN ('InStock','Sold','ReturnedToSupplier','InTransit'));");

            migrationBuilder.Sql("ALTER TABLE public.inventory_transfers DROP CONSTRAINT IF EXISTS ck_inventory_transfers_qtys;");
            migrationBuilder.Sql("ALTER TABLE public.inventory_transfers DROP CONSTRAINT IF EXISTS ck_inventory_transfers_status;");
            migrationBuilder.Sql("ALTER TABLE public.inventory_transfers ADD CONSTRAINT ck_inventory_transfers_status CHECK (status IN ('Pending','Received'));");

            migrationBuilder.Sql("ALTER TABLE public.branch_inventory DROP CONSTRAINT IF EXISTS ck_branch_inventory_damaged_qty;");
            migrationBuilder.Sql("ALTER TABLE public.branch_inventory DROP CONSTRAINT IF EXISTS ck_branch_inventory_in_transit_qty;");
            migrationBuilder.DropTable(
                name: "inventory_transfer_discrepancies",
                schema: "public");

            migrationBuilder.DropTable(
                name: "inventory_transfer_receipts",
                schema: "public");

            migrationBuilder.DropColumn(
                name: "close_reason",
                schema: "public",
                table: "inventory_transfers");

            migrationBuilder.DropColumn(
                name: "closed_at",
                schema: "public",
                table: "inventory_transfers");

            migrationBuilder.DropColumn(
                name: "closed_by",
                schema: "public",
                table: "inventory_transfers");

            migrationBuilder.DropColumn(
                name: "damaged_qty",
                schema: "public",
                table: "inventory_transfers");

            migrationBuilder.DropColumn(
                name: "dispatched_at",
                schema: "public",
                table: "inventory_transfers");

            migrationBuilder.DropColumn(
                name: "dispatched_by",
                schema: "public",
                table: "inventory_transfers");

            migrationBuilder.DropColumn(
                name: "received_qty",
                schema: "public",
                table: "inventory_transfers");

            migrationBuilder.DropColumn(
                name: "short_qty",
                schema: "public",
                table: "inventory_transfers");

            migrationBuilder.DropColumn(
                name: "damaged_qty",
                schema: "public",
                table: "branch_inventory");

            migrationBuilder.DropColumn(
                name: "in_transit_qty",
                schema: "public",
                table: "branch_inventory");
        }
    }
}
