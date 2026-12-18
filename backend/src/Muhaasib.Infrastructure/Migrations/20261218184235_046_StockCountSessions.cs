using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Muhaasib.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class _046_StockCountSessions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "stock_count_sessions",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    count_number = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    reconciled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    reconciled_by = table.Column<Guid>(type: "uuid", nullable: true),
                    cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancelled_by = table.Column<Guid>(type: "uuid", nullable: true),
                    cancel_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    operation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_stock_count_sessions", x => x.id);
                    table.ForeignKey(
                        name: "FK_stock_count_sessions_branches_branch_id",
                        column: x => x.branch_id,
                        principalSchema: "public",
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "stock_count_lines",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    session_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_variant_id = table.Column<Guid>(type: "uuid", nullable: true),
                    system_qty = table.Column<int>(type: "integer", nullable: false),
                    counted_qty = table.Column<int>(type: "integer", nullable: false),
                    unit_cost = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    notes = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_stock_count_lines", x => x.id);
                    table.ForeignKey(
                        name: "FK_stock_count_lines_product_variants_product_variant_id",
                        column: x => x.product_variant_id,
                        principalSchema: "public",
                        principalTable: "product_variants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_stock_count_lines_products_product_id",
                        column: x => x.product_id,
                        principalSchema: "public",
                        principalTable: "products",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_stock_count_lines_stock_count_sessions_session_id",
                        column: x => x.session_id,
                        principalSchema: "public",
                        principalTable: "stock_count_sessions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_stock_count_lines_product_id",
                schema: "public",
                table: "stock_count_lines",
                column: "product_id");

            migrationBuilder.CreateIndex(
                name: "IX_stock_count_lines_product_variant_id",
                schema: "public",
                table: "stock_count_lines",
                column: "product_variant_id");

            migrationBuilder.CreateIndex(
                name: "IX_stock_count_lines_session_id",
                schema: "public",
                table: "stock_count_lines",
                column: "session_id");

            migrationBuilder.CreateIndex(
                name: "ux_stock_count_lines_session_product_no_variant",
                schema: "public",
                table: "stock_count_lines",
                columns: new[] { "tenant_id", "session_id", "product_id" },
                unique: true,
                filter: "product_variant_id IS NULL");

            migrationBuilder.CreateIndex(
                name: "ux_stock_count_lines_session_variant",
                schema: "public",
                table: "stock_count_lines",
                columns: new[] { "tenant_id", "session_id", "product_variant_id" },
                unique: true,
                filter: "product_variant_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_stock_count_sessions_branch_id",
                schema: "public",
                table: "stock_count_sessions",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_count_sessions_tenant_branch_status",
                schema: "public",
                table: "stock_count_sessions",
                columns: new[] { "tenant_id", "branch_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ux_stock_count_sessions_tenant_number",
                schema: "public",
                table: "stock_count_sessions",
                columns: new[] { "tenant_id", "count_number" },
                unique: true);

            migrationBuilder.Sql("ALTER TABLE public.stock_count_sessions ADD CONSTRAINT ck_stock_count_sessions_status CHECK (status IN ('Draft','Reconciled','Cancelled'));");
            migrationBuilder.Sql(@"
                ALTER TABLE public.stock_count_sessions ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.stock_count_sessions FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_branch_isolation_policy ON public.stock_count_sessions USING (
                  tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid
                  AND (
                    COALESCE(NULLIF(current_setting('app.all_branches', true), ''), 'false') = 'true'
                    OR branch_id = ANY (string_to_array(NULLIF(current_setting('app.branch_ids', true), ''), ',')::uuid[])
                  )
                );
            ");

            migrationBuilder.Sql("ALTER TABLE public.stock_count_lines ADD CONSTRAINT ck_stock_count_lines_qtys CHECK (system_qty >= 0 AND counted_qty >= 0 AND unit_cost >= 0);");
            migrationBuilder.Sql(@"
                ALTER TABLE public.stock_count_lines ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.stock_count_lines FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation_policy ON public.stock_count_lines USING (
                  tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid
                );
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "stock_count_lines",
                schema: "public");

            migrationBuilder.DropTable(
                name: "stock_count_sessions",
                schema: "public");
        }
    }
}
