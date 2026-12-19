using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Muhaasib.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class _050_CustomerAccountPaymentsAndAllocations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "customer_account_payments",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    payment_mode = table.Column<string>(type: "text", nullable: false),
                    payment_date = table.Column<DateOnly>(type: "date", nullable: false),
                    reference = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    received_by = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    operation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    idempotency_key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_customer_account_payments", x => x.id);
                    table.ForeignKey(
                        name: "FK_customer_account_payments_branches_branch_id",
                        column: x => x.branch_id,
                        principalSchema: "public",
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_account_payments_customers_customer_id",
                        column: x => x.customer_id,
                        principalSchema: "public",
                        principalTable: "customers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "customer_payment_allocations",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_account_payment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sale_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    target_branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    allocation_batch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    allocation_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    allocation_date = table.Column<DateOnly>(type: "date", nullable: false),
                    allocated_by = table.Column<Guid>(type: "uuid", nullable: false),
                    notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    operation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    idempotency_key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_customer_payment_allocations", x => x.id);
                    table.ForeignKey(
                        name: "FK_customer_payment_allocations_branches_source_branch_id",
                        column: x => x.source_branch_id,
                        principalSchema: "public",
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_payment_allocations_branches_target_branch_id",
                        column: x => x.target_branch_id,
                        principalSchema: "public",
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_payment_allocations_customer_account_payments_cust~",
                        column: x => x.customer_account_payment_id,
                        principalSchema: "public",
                        principalTable: "customer_account_payments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_payment_allocations_customers_customer_id",
                        column: x => x.customer_id,
                        principalSchema: "public",
                        principalTable: "customers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_payment_allocations_sales_sale_id",
                        column: x => x.sale_id,
                        principalSchema: "public",
                        principalTable: "sales",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_custacctpay_branch",
                schema: "public",
                table: "customer_account_payments",
                columns: new[] { "tenant_id", "branch_id", "payment_date" });

            migrationBuilder.CreateIndex(
                name: "ix_custacctpay_customer",
                schema: "public",
                table: "customer_account_payments",
                columns: new[] { "tenant_id", "customer_id", "payment_date", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_custacctpay_customer_idem",
                schema: "public",
                table: "customer_account_payments",
                columns: new[] { "tenant_id", "customer_id", "received_by", "idempotency_key" },
                unique: true,
                filter: "idempotency_key IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_customer_account_payments_branch_id",
                schema: "public",
                table: "customer_account_payments",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "IX_customer_account_payments_customer_id",
                schema: "public",
                table: "customer_account_payments",
                column: "customer_id");

            migrationBuilder.CreateIndex(
                name: "IX_customer_payment_allocations_customer_account_payment_id",
                schema: "public",
                table: "customer_payment_allocations",
                column: "customer_account_payment_id");

            migrationBuilder.CreateIndex(
                name: "IX_customer_payment_allocations_customer_id",
                schema: "public",
                table: "customer_payment_allocations",
                column: "customer_id");

            migrationBuilder.CreateIndex(
                name: "IX_customer_payment_allocations_sale_id",
                schema: "public",
                table: "customer_payment_allocations",
                column: "sale_id");

            migrationBuilder.CreateIndex(
                name: "IX_customer_payment_allocations_source_branch_id",
                schema: "public",
                table: "customer_payment_allocations",
                column: "source_branch_id");

            migrationBuilder.CreateIndex(
                name: "IX_customer_payment_allocations_target_branch_id",
                schema: "public",
                table: "customer_payment_allocations",
                column: "target_branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_custpayalloc_batch",
                schema: "public",
                table: "customer_payment_allocations",
                columns: new[] { "tenant_id", "allocation_batch_id" });

            migrationBuilder.CreateIndex(
                name: "ix_custpayalloc_customer",
                schema: "public",
                table: "customer_payment_allocations",
                columns: new[] { "tenant_id", "customer_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_custpayalloc_payment",
                schema: "public",
                table: "customer_payment_allocations",
                columns: new[] { "tenant_id", "customer_account_payment_id" });

            migrationBuilder.CreateIndex(
                name: "ix_custpayalloc_sale",
                schema: "public",
                table: "customer_payment_allocations",
                columns: new[] { "tenant_id", "sale_id" });

            migrationBuilder.Sql(@"
                ALTER TABLE public.customer_account_payments
                    ADD CONSTRAINT ck_customer_account_payments_amount CHECK (amount > 0);
                ALTER TABLE public.customer_account_payments
                    ADD CONSTRAINT ck_customer_account_payments_mode CHECK (payment_mode <> 'Credit');

                ALTER TABLE public.customer_payment_allocations
                    ADD CONSTRAINT ck_customer_payment_allocations_amount CHECK (amount > 0);
                ALTER TABLE public.customer_payment_allocations
                    ADD CONSTRAINT ck_customer_payment_allocations_type CHECK (allocation_type IN ('Manual', 'FIFO'));

                ALTER TABLE public.customer_account_payments ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.customer_account_payments FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation_policy ON public.customer_account_payments USING (
                    tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid
                );

                ALTER TABLE public.customer_payment_allocations ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.customer_payment_allocations FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation_policy ON public.customer_payment_allocations USING (
                    tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid
                );

                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'storeos_app') THEN
                        GRANT SELECT, INSERT ON public.customer_account_payments TO storeos_app;
                        REVOKE UPDATE, DELETE, TRUNCATE ON public.customer_account_payments FROM storeos_app;
                        GRANT SELECT, INSERT ON public.customer_payment_allocations TO storeos_app;
                        REVOKE UPDATE, DELETE, TRUNCATE ON public.customer_payment_allocations FROM storeos_app;
                    END IF;
                END $$;
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP POLICY IF EXISTS tenant_isolation_policy ON public.customer_payment_allocations;");
            migrationBuilder.Sql("DROP POLICY IF EXISTS tenant_isolation_policy ON public.customer_account_payments;");

            migrationBuilder.DropTable(
                name: "customer_payment_allocations",
                schema: "public");

            migrationBuilder.DropTable(
                name: "customer_account_payments",
                schema: "public");
        }
    }
}
