using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Muhaasib.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class _051_CustomerPaymentAllocationReversals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "customer_payment_allocation_reversals",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_payment_allocation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_account_payment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sale_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    target_branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    reversal_date = table.Column<DateOnly>(type: "date", nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    reversed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_customer_payment_allocation_reversals", x => x.id);
                    table.ForeignKey(
                        name: "FK_customer_payment_allocation_reversals_branches_source_branc~",
                        column: x => x.source_branch_id,
                        principalSchema: "public",
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_payment_allocation_reversals_branches_target_branc~",
                        column: x => x.target_branch_id,
                        principalSchema: "public",
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_payment_allocation_reversals_customer_account_paym~",
                        column: x => x.customer_account_payment_id,
                        principalSchema: "public",
                        principalTable: "customer_account_payments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_payment_allocation_reversals_customer_payment_allo~",
                        column: x => x.customer_payment_allocation_id,
                        principalSchema: "public",
                        principalTable: "customer_payment_allocations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_payment_allocation_reversals_customers_customer_id",
                        column: x => x.customer_id,
                        principalSchema: "public",
                        principalTable: "customers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_payment_allocation_reversals_sales_sale_id",
                        column: x => x.sale_id,
                        principalSchema: "public",
                        principalTable: "sales",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_customer_payment_allocation_reversals_customer_account_paym~",
                schema: "public",
                table: "customer_payment_allocation_reversals",
                column: "customer_account_payment_id");

            migrationBuilder.CreateIndex(
                name: "IX_customer_payment_allocation_reversals_customer_id",
                schema: "public",
                table: "customer_payment_allocation_reversals",
                column: "customer_id");

            migrationBuilder.CreateIndex(
                name: "IX_customer_payment_allocation_reversals_customer_payment_allo~",
                schema: "public",
                table: "customer_payment_allocation_reversals",
                column: "customer_payment_allocation_id");

            migrationBuilder.CreateIndex(
                name: "IX_customer_payment_allocation_reversals_sale_id",
                schema: "public",
                table: "customer_payment_allocation_reversals",
                column: "sale_id");

            migrationBuilder.CreateIndex(
                name: "IX_customer_payment_allocation_reversals_source_branch_id",
                schema: "public",
                table: "customer_payment_allocation_reversals",
                column: "source_branch_id");

            migrationBuilder.CreateIndex(
                name: "IX_customer_payment_allocation_reversals_target_branch_id",
                schema: "public",
                table: "customer_payment_allocation_reversals",
                column: "target_branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_custpayallocrev_customer",
                schema: "public",
                table: "customer_payment_allocation_reversals",
                columns: new[] { "tenant_id", "customer_id" });

            migrationBuilder.CreateIndex(
                name: "ix_custpayallocrev_payment",
                schema: "public",
                table: "customer_payment_allocation_reversals",
                columns: new[] { "tenant_id", "customer_account_payment_id" });

            migrationBuilder.CreateIndex(
                name: "ix_custpayallocrev_sale",
                schema: "public",
                table: "customer_payment_allocation_reversals",
                columns: new[] { "tenant_id", "sale_id" });

            migrationBuilder.CreateIndex(
                name: "ux_custpayallocrev_allocation",
                schema: "public",
                table: "customer_payment_allocation_reversals",
                columns: new[] { "tenant_id", "customer_payment_allocation_id" },
                unique: true);

            migrationBuilder.Sql(@"
                ALTER TABLE public.customer_payment_allocation_reversals
                    ADD CONSTRAINT ck_customer_payment_allocation_reversals_amount CHECK (amount > 0);

                ALTER TABLE public.customer_payment_allocation_reversals ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.customer_payment_allocation_reversals FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation_policy ON public.customer_payment_allocation_reversals USING (
                    tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid
                );

                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'storeos_app') THEN
                        GRANT SELECT, INSERT ON public.customer_payment_allocation_reversals TO storeos_app;
                        REVOKE UPDATE, DELETE, TRUNCATE ON public.customer_payment_allocation_reversals FROM storeos_app;
                    END IF;
                END $$;
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP POLICY IF EXISTS tenant_isolation_policy ON public.customer_payment_allocation_reversals;");

            migrationBuilder.DropTable(
                name: "customer_payment_allocation_reversals",
                schema: "public");
        }
    }
}
