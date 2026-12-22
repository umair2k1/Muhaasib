using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Muhaasib.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class _059_CustomerSavingsScheme : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "savings_benefit_discount_amount",
                schema: "public",
                table: "sales",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "savings_benefit_percent",
                schema: "public",
                table: "sales",
                type: "numeric(5,2)",
                precision: 5,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<Guid>(
                name: "savings_stack_override_approval_request_id",
                schema: "public",
                table: "sales",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_savings_special_price_applied",
                schema: "public",
                table: "sale_items",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "savings_special_price_snapshot",
                schema: "public",
                table: "sale_items",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "savings_special_price",
                schema: "public",
                table: "products",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "savings_special_price",
                schema: "public",
                table: "product_variants",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "customer_savings_accounts",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    enrolled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_by_device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_customer_savings_accounts", x => x.id);
                    table.CheckConstraint("ck_customer_savings_accounts_closed_at", "(status = 'Closed' AND closed_at IS NOT NULL) OR (status = 'Active' AND closed_at IS NULL)");
                    table.CheckConstraint("ck_customer_savings_accounts_status", "status IN ('Active', 'Closed')");
                    table.ForeignKey(
                        name: "FK_customer_savings_accounts_customers_customer_id",
                        column: x => x.customer_id,
                        principalSchema: "public",
                        principalTable: "customers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_savings_accounts_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "public",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_savings_accounts_users_created_by_user_id",
                        column: x => x.created_by_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "customer_savings_gifts",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    savings_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sale_id = table.Column<Guid>(type: "uuid", nullable: true),
                    gift_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    occasion_name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    product_id = table.Column<Guid>(type: "uuid", nullable: true),
                    product_variant_id = table.Column<Guid>(type: "uuid", nullable: true),
                    item_description = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: false),
                    quantity = table.Column<int>(type: "integer", nullable: false),
                    estimated_value = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    stock_deducted = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    given_date = table.Column<DateOnly>(type: "date", nullable: false),
                    recorded_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    operation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_customer_savings_gifts", x => x.id);
                    table.CheckConstraint("ck_customer_savings_gifts_qty", "quantity > 0");
                    table.CheckConstraint("ck_customer_savings_gifts_sale_link", "gift_type <> 'WithPurchase' OR sale_id IS NOT NULL");
                    table.CheckConstraint("ck_customer_savings_gifts_stock_product", "NOT stock_deducted OR product_id IS NOT NULL");
                    table.CheckConstraint("ck_customer_savings_gifts_type", "gift_type IN ('WithPurchase', 'SpecialOccasion')");
                    table.CheckConstraint("ck_customer_savings_gifts_value", "estimated_value >= 0");
                    table.ForeignKey(
                        name: "FK_customer_savings_gifts_branches_branch_id",
                        column: x => x.branch_id,
                        principalSchema: "public",
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_savings_gifts_customer_savings_accounts_savings_ac~",
                        column: x => x.savings_account_id,
                        principalSchema: "public",
                        principalTable: "customer_savings_accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_savings_gifts_customers_customer_id",
                        column: x => x.customer_id,
                        principalSchema: "public",
                        principalTable: "customers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_savings_gifts_product_variants_product_variant_id",
                        column: x => x.product_variant_id,
                        principalSchema: "public",
                        principalTable: "product_variants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_savings_gifts_products_product_id",
                        column: x => x.product_id,
                        principalSchema: "public",
                        principalTable: "products",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_savings_gifts_sales_sale_id",
                        column: x => x.sale_id,
                        principalSchema: "public",
                        principalTable: "sales",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_savings_gifts_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "public",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_savings_gifts_users_recorded_by_user_id",
                        column: x => x.recorded_by_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "customer_savings_ledger_entries",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    savings_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: true),
                    entry_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    debit = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    credit = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    entry_date = table.Column<DateOnly>(type: "date", nullable: false),
                    payment_mode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    payment_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reference = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    sale_id = table.Column<Guid>(type: "uuid", nullable: true),
                    counterparty_customer_id = table.Column<Guid>(type: "uuid", nullable: true),
                    transfer_group_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reversed_entry_id = table.Column<Guid>(type: "uuid", nullable: true),
                    approval_request_id = table.Column<Guid>(type: "uuid", nullable: true),
                    approved_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    approved_by_device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    recorded_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    operation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_customer_savings_ledger_entries", x => x.id);
                    table.CheckConstraint("ck_customer_savings_ledger_approval_required", "entry_type NOT IN ('Withdrawal', 'TransferOut', 'UdhaarSettlement') OR (approved_by_user_id IS NOT NULL AND approved_at IS NOT NULL AND approved_by_device_id IS NOT NULL)");
                    table.CheckConstraint("ck_customer_savings_ledger_debit_credit", "debit >= 0 AND credit >= 0 AND ((debit > 0 AND credit = 0) OR (credit > 0 AND debit = 0))");
                    table.CheckConstraint("ck_customer_savings_ledger_direction", "(entry_type IN ('Deposit', 'RedemptionReversal', 'TransferIn', 'Bonus') AND credit > 0 AND debit = 0) OR (entry_type IN ('Redemption', 'Withdrawal', 'TransferOut', 'UdhaarSettlement') AND debit > 0 AND credit = 0)");
                    table.CheckConstraint("ck_customer_savings_ledger_entry_type", "entry_type IN ('Deposit', 'Redemption', 'RedemptionReversal', 'Withdrawal', 'TransferOut', 'TransferIn', 'UdhaarSettlement', 'Bonus')");
                    table.CheckConstraint("ck_customer_savings_ledger_mode_required", "(entry_type IN ('Deposit', 'Withdrawal') AND payment_mode IS NOT NULL) OR (entry_type = 'UdhaarSettlement' AND payment_mode IS NULL) OR (entry_type NOT IN ('Deposit', 'Withdrawal', 'UdhaarSettlement'))");
                    table.CheckConstraint("ck_customer_savings_ledger_payment_mode", "payment_mode IS NULL OR payment_mode IN ('Cash', 'UPI', 'BankTransfer', 'DebitCard', 'CreditCard', 'Cheque')");
                    table.CheckConstraint("ck_customer_savings_ledger_reversal_link", "(entry_type = 'RedemptionReversal' AND reversed_entry_id IS NOT NULL) OR (entry_type <> 'RedemptionReversal' AND reversed_entry_id IS NULL)");
                    table.CheckConstraint("ck_customer_savings_ledger_sale_link", "(entry_type IN ('Redemption', 'RedemptionReversal') AND sale_id IS NOT NULL) OR (entry_type NOT IN ('Redemption', 'RedemptionReversal'))");
                    table.CheckConstraint("ck_customer_savings_ledger_transfer_link", "(entry_type IN ('TransferOut', 'TransferIn') AND counterparty_customer_id IS NOT NULL AND counterparty_customer_id <> customer_id AND transfer_group_id IS NOT NULL) OR (entry_type NOT IN ('TransferOut', 'TransferIn') AND counterparty_customer_id IS NULL AND transfer_group_id IS NULL)");
                    table.ForeignKey(
                        name: "FK_customer_savings_ledger_entries_approval_requests_approval_~",
                        column: x => x.approval_request_id,
                        principalSchema: "public",
                        principalTable: "approval_requests",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_savings_ledger_entries_branches_branch_id",
                        column: x => x.branch_id,
                        principalSchema: "public",
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_savings_ledger_entries_customer_savings_accounts_s~",
                        column: x => x.savings_account_id,
                        principalSchema: "public",
                        principalTable: "customer_savings_accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_savings_ledger_entries_customer_savings_ledger_ent~",
                        column: x => x.reversed_entry_id,
                        principalSchema: "public",
                        principalTable: "customer_savings_ledger_entries",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_savings_ledger_entries_customers_counterparty_cust~",
                        column: x => x.counterparty_customer_id,
                        principalSchema: "public",
                        principalTable: "customers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_savings_ledger_entries_customers_customer_id",
                        column: x => x.customer_id,
                        principalSchema: "public",
                        principalTable: "customers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_savings_ledger_entries_sales_sale_id",
                        column: x => x.sale_id,
                        principalSchema: "public",
                        principalTable: "sales",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_savings_ledger_entries_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "public",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_savings_ledger_entries_users_approved_by_user_id",
                        column: x => x.approved_by_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_savings_ledger_entries_users_recorded_by_user_id",
                        column: x => x.recorded_by_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_customer_savings_accounts_created_by_user_id",
                schema: "public",
                table: "customer_savings_accounts",
                column: "created_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_customer_savings_accounts_customer_id",
                schema: "public",
                table: "customer_savings_accounts",
                column: "customer_id");

            migrationBuilder.CreateIndex(
                name: "ix_customer_savings_accounts_tenant_status",
                schema: "public",
                table: "customer_savings_accounts",
                columns: new[] { "tenant_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ux_customer_savings_accounts_tenant_customer",
                schema: "public",
                table: "customer_savings_accounts",
                columns: new[] { "tenant_id", "customer_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_customer_savings_gifts_branch_id",
                schema: "public",
                table: "customer_savings_gifts",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "IX_customer_savings_gifts_customer_id",
                schema: "public",
                table: "customer_savings_gifts",
                column: "customer_id");

            migrationBuilder.CreateIndex(
                name: "IX_customer_savings_gifts_product_id",
                schema: "public",
                table: "customer_savings_gifts",
                column: "product_id");

            migrationBuilder.CreateIndex(
                name: "IX_customer_savings_gifts_product_variant_id",
                schema: "public",
                table: "customer_savings_gifts",
                column: "product_variant_id");

            migrationBuilder.CreateIndex(
                name: "IX_customer_savings_gifts_recorded_by_user_id",
                schema: "public",
                table: "customer_savings_gifts",
                column: "recorded_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_customer_savings_gifts_sale_id",
                schema: "public",
                table: "customer_savings_gifts",
                column: "sale_id");

            migrationBuilder.CreateIndex(
                name: "IX_customer_savings_gifts_savings_account_id",
                schema: "public",
                table: "customer_savings_gifts",
                column: "savings_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_customer_savings_gifts_tenant_branch_date",
                schema: "public",
                table: "customer_savings_gifts",
                columns: new[] { "tenant_id", "branch_id", "given_date" });

            migrationBuilder.CreateIndex(
                name: "ix_customer_savings_gifts_tenant_customer_date",
                schema: "public",
                table: "customer_savings_gifts",
                columns: new[] { "tenant_id", "customer_id", "given_date" });

            migrationBuilder.CreateIndex(
                name: "IX_customer_savings_ledger_entries_approval_request_id",
                schema: "public",
                table: "customer_savings_ledger_entries",
                column: "approval_request_id");

            migrationBuilder.CreateIndex(
                name: "IX_customer_savings_ledger_entries_approved_by_user_id",
                schema: "public",
                table: "customer_savings_ledger_entries",
                column: "approved_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_customer_savings_ledger_entries_branch_id",
                schema: "public",
                table: "customer_savings_ledger_entries",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "IX_customer_savings_ledger_entries_counterparty_customer_id",
                schema: "public",
                table: "customer_savings_ledger_entries",
                column: "counterparty_customer_id");

            migrationBuilder.CreateIndex(
                name: "IX_customer_savings_ledger_entries_customer_id",
                schema: "public",
                table: "customer_savings_ledger_entries",
                column: "customer_id");

            migrationBuilder.CreateIndex(
                name: "IX_customer_savings_ledger_entries_recorded_by_user_id",
                schema: "public",
                table: "customer_savings_ledger_entries",
                column: "recorded_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_customer_savings_ledger_entries_sale_id",
                schema: "public",
                table: "customer_savings_ledger_entries",
                column: "sale_id");

            migrationBuilder.CreateIndex(
                name: "IX_customer_savings_ledger_entries_savings_account_id",
                schema: "public",
                table: "customer_savings_ledger_entries",
                column: "savings_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_customer_savings_ledger_tenant_account_date",
                schema: "public",
                table: "customer_savings_ledger_entries",
                columns: new[] { "tenant_id", "savings_account_id", "entry_date" });

            migrationBuilder.CreateIndex(
                name: "ix_customer_savings_ledger_tenant_customer_date",
                schema: "public",
                table: "customer_savings_ledger_entries",
                columns: new[] { "tenant_id", "customer_id", "entry_date" });

            migrationBuilder.CreateIndex(
                name: "ix_customer_savings_ledger_tenant_sale",
                schema: "public",
                table: "customer_savings_ledger_entries",
                columns: new[] { "tenant_id", "sale_id" },
                filter: "sale_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_customer_savings_ledger_approval_request_id",
                schema: "public",
                table: "customer_savings_ledger_entries",
                columns: new[] { "tenant_id", "approval_request_id" },
                unique: true,
                filter: "approval_request_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_customer_savings_ledger_reversed_entry_id",
                schema: "public",
                table: "customer_savings_ledger_entries",
                column: "reversed_entry_id",
                unique: true,
                filter: "reversed_entry_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_customer_savings_ledger_transfer_group_type",
                schema: "public",
                table: "customer_savings_ledger_entries",
                columns: new[] { "tenant_id", "transfer_group_id", "entry_type" },
                unique: true,
                filter: "transfer_group_id IS NOT NULL");

            migrationBuilder.Sql(@"
                ALTER TABLE public.customer_savings_accounts ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.customer_savings_accounts FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation_policy ON public.customer_savings_accounts
                    USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

                ALTER TABLE public.customer_savings_ledger_entries ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.customer_savings_ledger_entries FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation_policy ON public.customer_savings_ledger_entries
                    USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

                ALTER TABLE public.customer_savings_gifts ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.customer_savings_gifts FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation_policy ON public.customer_savings_gifts
                    USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'storeos_app') THEN
                        GRANT SELECT, INSERT, UPDATE, DELETE ON public.customer_savings_accounts TO storeos_app;
                        GRANT SELECT, INSERT, UPDATE, DELETE ON public.customer_savings_gifts TO storeos_app;
                        GRANT SELECT, INSERT ON public.customer_savings_ledger_entries TO storeos_app;
                        REVOKE UPDATE, DELETE, TRUNCATE ON public.customer_savings_ledger_entries FROM storeos_app;
                    END IF;
                END $$;
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
                DROP POLICY IF EXISTS tenant_isolation_policy ON public.customer_savings_gifts;
                DROP POLICY IF EXISTS tenant_isolation_policy ON public.customer_savings_ledger_entries;
                DROP POLICY IF EXISTS tenant_isolation_policy ON public.customer_savings_accounts;
            ");

            migrationBuilder.DropTable(
                name: "customer_savings_gifts",
                schema: "public");

            migrationBuilder.DropTable(
                name: "customer_savings_ledger_entries",
                schema: "public");

            migrationBuilder.DropTable(
                name: "customer_savings_accounts",
                schema: "public");

            migrationBuilder.DropColumn(
                name: "savings_benefit_discount_amount",
                schema: "public",
                table: "sales");

            migrationBuilder.DropColumn(
                name: "savings_benefit_percent",
                schema: "public",
                table: "sales");

            migrationBuilder.DropColumn(
                name: "savings_stack_override_approval_request_id",
                schema: "public",
                table: "sales");

            migrationBuilder.DropColumn(
                name: "is_savings_special_price_applied",
                schema: "public",
                table: "sale_items");

            migrationBuilder.DropColumn(
                name: "savings_special_price_snapshot",
                schema: "public",
                table: "sale_items");

            migrationBuilder.DropColumn(
                name: "savings_special_price",
                schema: "public",
                table: "products");

            migrationBuilder.DropColumn(
                name: "savings_special_price",
                schema: "public",
                table: "product_variants");
        }
    }
}
