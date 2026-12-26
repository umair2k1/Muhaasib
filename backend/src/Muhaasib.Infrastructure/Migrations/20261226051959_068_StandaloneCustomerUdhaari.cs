using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Muhaasib.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class _068_StandaloneCustomerUdhaari : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_custpayalloc_sale",
                schema: "public",
                table: "customer_payment_allocations");

            migrationBuilder.DropIndex(
                name: "ix_custpayallocrev_sale",
                schema: "public",
                table: "customer_payment_allocation_reversals");

            migrationBuilder.DropCheckConstraint(
                name: "ck_approval_thresholds_operation_type",
                schema: "public",
                table: "approval_thresholds");

            migrationBuilder.AddColumn<Guid>(
                name: "customer_udhaari_id",
                schema: "public",
                table: "payment_reminders",
                type: "uuid",
                nullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "sale_id",
                schema: "public",
                table: "customer_payment_allocations",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<Guid>(
                name: "customer_udhaari_id",
                schema: "public",
                table: "customer_payment_allocations",
                type: "uuid",
                nullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "sale_id",
                schema: "public",
                table: "customer_payment_allocation_reversals",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<Guid>(
                name: "customer_udhaari_id",
                schema: "public",
                table: "customer_payment_allocation_reversals",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "customer_udhaari_id",
                schema: "public",
                table: "customer_ledger_entries",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "customer_udhaari",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    udhaari_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    udhaari_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    entry_date = table.Column<DateOnly>(type: "date", nullable: false),
                    due_date = table.Column<DateOnly>(type: "date", nullable: true),
                    notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    reference = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    payment_mode = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    payment_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    approval_request_id = table.Column<Guid>(type: "uuid", nullable: true),
                    credit_limit_approval_override = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    operation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    idempotency_key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_customer_udhaari", x => x.id);
                    table.CheckConstraint("ck_customer_udhaari_amount", "amount > 0");
                    table.CheckConstraint("ck_customer_udhaari_due_date", "due_date IS NULL OR due_date >= entry_date");
                    table.CheckConstraint("ck_customer_udhaari_payment_account_consistency", "(udhaari_type = 'CashGiven' AND payment_account_id IS NOT NULL AND payment_mode IS NOT NULL) OR (udhaari_type = 'UnitemizedCredit' AND payment_account_id IS NULL AND payment_mode IS NULL)");
                    table.CheckConstraint("ck_customer_udhaari_type", "udhaari_type IN ('UnitemizedCredit', 'CashGiven')");
                    table.ForeignKey(
                        name: "FK_customer_udhaari_approval_requests_approval_request_id",
                        column: x => x.approval_request_id,
                        principalSchema: "public",
                        principalTable: "approval_requests",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_udhaari_branches_branch_id",
                        column: x => x.branch_id,
                        principalSchema: "public",
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_udhaari_customers_customer_id",
                        column: x => x.customer_id,
                        principalSchema: "public",
                        principalTable: "customers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_udhaari_financial_accounts_payment_account_id",
                        column: x => x.payment_account_id,
                        principalSchema: "public",
                        principalTable: "financial_accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_udhaari_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "public",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_udhaari_users_created_by",
                        column: x => x.created_by,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "customer_udhaari_reversals",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_udhaari_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    reversal_date = table.Column<DateOnly>(type: "date", nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    payment_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reversed_by = table.Column<Guid>(type: "uuid", nullable: false),
                    reversed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    operation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    idempotency_key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_customer_udhaari_reversals", x => x.id);
                    table.CheckConstraint("ck_customer_udhaari_reversals_amount", "amount > 0");
                    table.ForeignKey(
                        name: "FK_customer_udhaari_reversals_branches_branch_id",
                        column: x => x.branch_id,
                        principalSchema: "public",
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_udhaari_reversals_customer_udhaari_customer_udhaar~",
                        column: x => x.customer_udhaari_id,
                        principalSchema: "public",
                        principalTable: "customer_udhaari",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_udhaari_reversals_customers_customer_id",
                        column: x => x.customer_id,
                        principalSchema: "public",
                        principalTable: "customers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_udhaari_reversals_financial_accounts_payment_accou~",
                        column: x => x.payment_account_id,
                        principalSchema: "public",
                        principalTable: "financial_accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_udhaari_reversals_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "public",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_udhaari_reversals_users_reversed_by",
                        column: x => x.reversed_by,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_payment_reminders_customer_udhaari_id",
                schema: "public",
                table: "payment_reminders",
                column: "customer_udhaari_id");

            migrationBuilder.CreateIndex(
                name: "ix_payrem_tenant_udhaari_sent_at",
                schema: "public",
                table: "payment_reminders",
                columns: new[] { "tenant_id", "customer_udhaari_id", "sent_at" },
                filter: "customer_udhaari_id IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_payment_reminders_single_target",
                schema: "public",
                table: "payment_reminders",
                sql: "NOT (sale_id IS NOT NULL AND customer_udhaari_id IS NOT NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_customer_payment_allocations_customer_udhaari_id",
                schema: "public",
                table: "customer_payment_allocations",
                column: "customer_udhaari_id");

            migrationBuilder.CreateIndex(
                name: "ix_custpayalloc_sale",
                schema: "public",
                table: "customer_payment_allocations",
                columns: new[] { "tenant_id", "sale_id" },
                filter: "sale_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_custpayalloc_udhaari",
                schema: "public",
                table: "customer_payment_allocations",
                columns: new[] { "tenant_id", "customer_udhaari_id" },
                filter: "customer_udhaari_id IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_custpayalloc_single_target",
                schema: "public",
                table: "customer_payment_allocations",
                sql: "(sale_id IS NOT NULL) <> (customer_udhaari_id IS NOT NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_customer_payment_allocation_reversals_customer_udhaari_id",
                schema: "public",
                table: "customer_payment_allocation_reversals",
                column: "customer_udhaari_id");

            migrationBuilder.CreateIndex(
                name: "ix_custpayallocrev_sale",
                schema: "public",
                table: "customer_payment_allocation_reversals",
                columns: new[] { "tenant_id", "sale_id" },
                filter: "sale_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_custpayallocrev_udhaari",
                schema: "public",
                table: "customer_payment_allocation_reversals",
                columns: new[] { "tenant_id", "customer_udhaari_id" },
                filter: "customer_udhaari_id IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_custpayallocrev_single_target",
                schema: "public",
                table: "customer_payment_allocation_reversals",
                sql: "(sale_id IS NOT NULL) <> (customer_udhaari_id IS NOT NULL)");

            migrationBuilder.CreateIndex(
                name: "ix_custledger_udhaari",
                schema: "public",
                table: "customer_ledger_entries",
                columns: new[] { "tenant_id", "customer_udhaari_id" },
                filter: "customer_udhaari_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_customer_ledger_entries_customer_udhaari_id",
                schema: "public",
                table: "customer_ledger_entries",
                column: "customer_udhaari_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_approval_thresholds_operation_type",
                schema: "public",
                table: "approval_thresholds",
                sql: "operation_type IN ('ExpenseThreshold', 'SupplierPaymentThreshold', 'ManualUdhaariThreshold')");

            migrationBuilder.CreateIndex(
                name: "IX_customer_udhaari_approval_request_id",
                schema: "public",
                table: "customer_udhaari",
                column: "approval_request_id");

            migrationBuilder.CreateIndex(
                name: "ix_customer_udhaari_branch_date",
                schema: "public",
                table: "customer_udhaari",
                columns: new[] { "tenant_id", "branch_id", "entry_date" });

            migrationBuilder.CreateIndex(
                name: "IX_customer_udhaari_branch_id",
                schema: "public",
                table: "customer_udhaari",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "IX_customer_udhaari_created_by",
                schema: "public",
                table: "customer_udhaari",
                column: "created_by");

            migrationBuilder.CreateIndex(
                name: "ix_customer_udhaari_customer",
                schema: "public",
                table: "customer_udhaari",
                columns: new[] { "tenant_id", "customer_id", "entry_date" });

            migrationBuilder.CreateIndex(
                name: "IX_customer_udhaari_customer_id",
                schema: "public",
                table: "customer_udhaari",
                column: "customer_id");

            migrationBuilder.CreateIndex(
                name: "IX_customer_udhaari_payment_account_id",
                schema: "public",
                table: "customer_udhaari",
                column: "payment_account_id");

            migrationBuilder.CreateIndex(
                name: "ux_customer_udhaari_approval_req",
                schema: "public",
                table: "customer_udhaari",
                columns: new[] { "tenant_id", "approval_request_id" },
                unique: true,
                filter: "approval_request_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_customer_udhaari_number",
                schema: "public",
                table: "customer_udhaari",
                columns: new[] { "tenant_id", "udhaari_number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_customer_udhaari_operation_id",
                schema: "public",
                table: "customer_udhaari",
                columns: new[] { "tenant_id", "operation_id" },
                unique: true,
                filter: "operation_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_customer_udhaari_rev_branch_date",
                schema: "public",
                table: "customer_udhaari_reversals",
                columns: new[] { "tenant_id", "branch_id", "reversal_date" });

            migrationBuilder.CreateIndex(
                name: "IX_customer_udhaari_reversals_branch_id",
                schema: "public",
                table: "customer_udhaari_reversals",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "IX_customer_udhaari_reversals_customer_id",
                schema: "public",
                table: "customer_udhaari_reversals",
                column: "customer_id");

            migrationBuilder.CreateIndex(
                name: "IX_customer_udhaari_reversals_customer_udhaari_id",
                schema: "public",
                table: "customer_udhaari_reversals",
                column: "customer_udhaari_id");

            migrationBuilder.CreateIndex(
                name: "IX_customer_udhaari_reversals_payment_account_id",
                schema: "public",
                table: "customer_udhaari_reversals",
                column: "payment_account_id");

            migrationBuilder.CreateIndex(
                name: "IX_customer_udhaari_reversals_reversed_by",
                schema: "public",
                table: "customer_udhaari_reversals",
                column: "reversed_by");

            migrationBuilder.CreateIndex(
                name: "ux_customer_udhaari_rev_operation_id",
                schema: "public",
                table: "customer_udhaari_reversals",
                columns: new[] { "tenant_id", "operation_id" },
                unique: true,
                filter: "operation_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_customer_udhaari_rev_original",
                schema: "public",
                table: "customer_udhaari_reversals",
                columns: new[] { "tenant_id", "customer_udhaari_id" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_customer_ledger_entries_customer_udhaari_customer_udhaari_id",
                schema: "public",
                table: "customer_ledger_entries",
                column: "customer_udhaari_id",
                principalSchema: "public",
                principalTable: "customer_udhaari",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_customer_payment_allocation_reversals_customer_udhaari_cust~",
                schema: "public",
                table: "customer_payment_allocation_reversals",
                column: "customer_udhaari_id",
                principalSchema: "public",
                principalTable: "customer_udhaari",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_customer_payment_allocations_customer_udhaari_customer_udha~",
                schema: "public",
                table: "customer_payment_allocations",
                column: "customer_udhaari_id",
                principalSchema: "public",
                principalTable: "customer_udhaari",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_payment_reminders_customer_udhaari_customer_udhaari_id",
                schema: "public",
                table: "payment_reminders",
                column: "customer_udhaari_id",
                principalSchema: "public",
                principalTable: "customer_udhaari",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.Sql(@"
                ALTER TABLE public.customer_udhaari ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.customer_udhaari FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation_policy ON public.customer_udhaari
                    USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

                ALTER TABLE public.customer_udhaari_reversals ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.customer_udhaari_reversals FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation_policy ON public.customer_udhaari_reversals
                    USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'storeos_app') THEN
                        GRANT SELECT, INSERT ON public.customer_udhaari TO storeos_app;
                        REVOKE UPDATE, DELETE, TRUNCATE ON public.customer_udhaari FROM storeos_app;
                        GRANT SELECT, INSERT ON public.customer_udhaari_reversals TO storeos_app;
                        REVOKE UPDATE, DELETE, TRUNCATE ON public.customer_udhaari_reversals FROM storeos_app;
                    END IF;
                END $$;
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
                DROP POLICY IF EXISTS tenant_isolation_policy ON public.customer_udhaari_reversals;
                DROP POLICY IF EXISTS tenant_isolation_policy ON public.customer_udhaari;
            ");

            migrationBuilder.DropForeignKey(
                name: "FK_customer_ledger_entries_customer_udhaari_customer_udhaari_id",
                schema: "public",
                table: "customer_ledger_entries");

            migrationBuilder.DropForeignKey(
                name: "FK_customer_payment_allocation_reversals_customer_udhaari_cust~",
                schema: "public",
                table: "customer_payment_allocation_reversals");

            migrationBuilder.DropForeignKey(
                name: "FK_customer_payment_allocations_customer_udhaari_customer_udha~",
                schema: "public",
                table: "customer_payment_allocations");

            migrationBuilder.DropForeignKey(
                name: "FK_payment_reminders_customer_udhaari_customer_udhaari_id",
                schema: "public",
                table: "payment_reminders");

            migrationBuilder.DropTable(
                name: "customer_udhaari_reversals",
                schema: "public");

            migrationBuilder.DropTable(
                name: "customer_udhaari",
                schema: "public");

            migrationBuilder.DropIndex(
                name: "IX_payment_reminders_customer_udhaari_id",
                schema: "public",
                table: "payment_reminders");

            migrationBuilder.DropIndex(
                name: "ix_payrem_tenant_udhaari_sent_at",
                schema: "public",
                table: "payment_reminders");

            migrationBuilder.DropCheckConstraint(
                name: "ck_payment_reminders_single_target",
                schema: "public",
                table: "payment_reminders");

            migrationBuilder.DropIndex(
                name: "IX_customer_payment_allocations_customer_udhaari_id",
                schema: "public",
                table: "customer_payment_allocations");

            migrationBuilder.DropIndex(
                name: "ix_custpayalloc_sale",
                schema: "public",
                table: "customer_payment_allocations");

            migrationBuilder.DropIndex(
                name: "ix_custpayalloc_udhaari",
                schema: "public",
                table: "customer_payment_allocations");

            migrationBuilder.DropCheckConstraint(
                name: "ck_custpayalloc_single_target",
                schema: "public",
                table: "customer_payment_allocations");

            migrationBuilder.DropIndex(
                name: "IX_customer_payment_allocation_reversals_customer_udhaari_id",
                schema: "public",
                table: "customer_payment_allocation_reversals");

            migrationBuilder.DropIndex(
                name: "ix_custpayallocrev_sale",
                schema: "public",
                table: "customer_payment_allocation_reversals");

            migrationBuilder.DropIndex(
                name: "ix_custpayallocrev_udhaari",
                schema: "public",
                table: "customer_payment_allocation_reversals");

            migrationBuilder.DropCheckConstraint(
                name: "ck_custpayallocrev_single_target",
                schema: "public",
                table: "customer_payment_allocation_reversals");

            migrationBuilder.DropIndex(
                name: "ix_custledger_udhaari",
                schema: "public",
                table: "customer_ledger_entries");

            migrationBuilder.DropIndex(
                name: "IX_customer_ledger_entries_customer_udhaari_id",
                schema: "public",
                table: "customer_ledger_entries");

            migrationBuilder.DropCheckConstraint(
                name: "ck_approval_thresholds_operation_type",
                schema: "public",
                table: "approval_thresholds");

            migrationBuilder.DropColumn(
                name: "customer_udhaari_id",
                schema: "public",
                table: "payment_reminders");

            migrationBuilder.DropColumn(
                name: "customer_udhaari_id",
                schema: "public",
                table: "customer_payment_allocations");

            migrationBuilder.DropColumn(
                name: "customer_udhaari_id",
                schema: "public",
                table: "customer_payment_allocation_reversals");

            migrationBuilder.DropColumn(
                name: "customer_udhaari_id",
                schema: "public",
                table: "customer_ledger_entries");

            migrationBuilder.AlterColumn<Guid>(
                name: "sale_id",
                schema: "public",
                table: "customer_payment_allocations",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "sale_id",
                schema: "public",
                table: "customer_payment_allocation_reversals",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_custpayalloc_sale",
                schema: "public",
                table: "customer_payment_allocations",
                columns: new[] { "tenant_id", "sale_id" });

            migrationBuilder.CreateIndex(
                name: "ix_custpayallocrev_sale",
                schema: "public",
                table: "customer_payment_allocation_reversals",
                columns: new[] { "tenant_id", "sale_id" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_approval_thresholds_operation_type",
                schema: "public",
                table: "approval_thresholds",
                sql: "operation_type IN ('ExpenseThreshold', 'SupplierPaymentThreshold')");
        }
    }
}
