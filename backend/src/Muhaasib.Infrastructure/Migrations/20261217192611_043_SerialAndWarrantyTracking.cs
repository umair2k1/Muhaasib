using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Muhaasib.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class _043_SerialAndWarrantyTracking : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "serial_status",
                schema: "public",
                table: "sale_items",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "NotRequired");

            migrationBuilder.AddColumn<bool>(
                name: "is_serialized",
                schema: "public",
                table: "products",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "requires_serial_for_warranty",
                schema: "public",
                table: "products",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<int>(
                name: "warranty_months",
                schema: "public",
                table: "products",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "warranty_registrations",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sale_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sale_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_index = table.Column<int>(type: "integer", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_variant_id = table.Column<Guid>(type: "uuid", nullable: true),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: true),
                    customer_name_snapshot = table.Column<string>(type: "text", nullable: true),
                    inventory_imei_id = table.Column<Guid>(type: "uuid", nullable: true),
                    serial_number = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    serial_status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    warranty_status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    warranty_months = table.Column<int>(type: "integer", nullable: true),
                    requires_serial_for_warranty = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    warranty_start_date = table.Column<DateOnly>(type: "date", nullable: true),
                    warranty_end_date = table.Column<DateOnly>(type: "date", nullable: true),
                    serial_registered_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    serial_registered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    warranty_activated_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    warranty_activated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_updated_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    last_updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_warranty_registrations", x => x.id);
                    table.ForeignKey(
                        name: "FK_warranty_registrations_branches_branch_id",
                        column: x => x.branch_id,
                        principalSchema: "public",
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_warranty_registrations_customers_customer_id",
                        column: x => x.customer_id,
                        principalSchema: "public",
                        principalTable: "customers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_warranty_registrations_inventory_imeis_inventory_imei_id",
                        column: x => x.inventory_imei_id,
                        principalSchema: "public",
                        principalTable: "inventory_imeis",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_warranty_registrations_products_product_id",
                        column: x => x.product_id,
                        principalSchema: "public",
                        principalTable: "products",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_warranty_registrations_sale_items_sale_item_id",
                        column: x => x.sale_item_id,
                        principalSchema: "public",
                        principalTable: "sale_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_warranty_registrations_sales_sale_id",
                        column: x => x.sale_id,
                        principalSchema: "public",
                        principalTable: "sales",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_warranty_registrations_branch_id",
                schema: "public",
                table: "warranty_registrations",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "IX_warranty_registrations_customer_id",
                schema: "public",
                table: "warranty_registrations",
                column: "customer_id");

            migrationBuilder.CreateIndex(
                name: "IX_warranty_registrations_inventory_imei_id",
                schema: "public",
                table: "warranty_registrations",
                column: "inventory_imei_id");

            migrationBuilder.CreateIndex(
                name: "IX_warranty_registrations_product_id",
                schema: "public",
                table: "warranty_registrations",
                column: "product_id");

            migrationBuilder.CreateIndex(
                name: "ix_warranty_registrations_sale",
                schema: "public",
                table: "warranty_registrations",
                columns: new[] { "tenant_id", "sale_id" });

            migrationBuilder.CreateIndex(
                name: "IX_warranty_registrations_sale_id",
                schema: "public",
                table: "warranty_registrations",
                column: "sale_id");

            migrationBuilder.CreateIndex(
                name: "ix_warranty_registrations_serial_status",
                schema: "public",
                table: "warranty_registrations",
                columns: new[] { "tenant_id", "serial_status", "branch_id" });

            migrationBuilder.CreateIndex(
                name: "ux_warranty_registrations_sale_item_unit",
                schema: "public",
                table: "warranty_registrations",
                columns: new[] { "sale_item_id", "unit_index" },
                unique: true);

            migrationBuilder.Sql("""
                ALTER TABLE public.sale_items
                    ADD CONSTRAINT ck_sale_items_serial_status
                    CHECK (serial_status IN ('NotRequired','AwaitingRegistration','Registered','Voided'));

                ALTER TABLE public.warranty_registrations
                    ADD CONSTRAINT ck_warranty_registrations_serial_status
                    CHECK (serial_status IN ('NotRequired','AwaitingRegistration','Registered','Voided'));

                ALTER TABLE public.warranty_registrations
                    ADD CONSTRAINT ck_warranty_registrations_warranty_status
                    CHECK (warranty_status IN ('NotApplicable','PendingSerial','PendingActivation','Active','Voided'));

                ALTER TABLE public.warranty_registrations ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.warranty_registrations FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_branch_isolation_policy ON public.warranty_registrations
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
                DROP POLICY IF EXISTS tenant_branch_isolation_policy ON public.warranty_registrations;
                ALTER TABLE public.sale_items DROP CONSTRAINT IF EXISTS ck_sale_items_serial_status;
                """);

            migrationBuilder.DropTable(
                name: "warranty_registrations",
                schema: "public");

            migrationBuilder.DropColumn(
                name: "serial_status",
                schema: "public",
                table: "sale_items");

            migrationBuilder.DropColumn(
                name: "is_serialized",
                schema: "public",
                table: "products");

            migrationBuilder.DropColumn(
                name: "requires_serial_for_warranty",
                schema: "public",
                table: "products");

            migrationBuilder.DropColumn(
                name: "warranty_months",
                schema: "public",
                table: "products");
        }
    }
}
