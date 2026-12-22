using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Muhaasib.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class _061_OpeningBalanceMigrationAndReconciliation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_worker_cash_ledger_entry_type",
                schema: "public",
                table: "wasooli_worker_cash_ledger_entries");

            migrationBuilder.DropCheckConstraint(
                name: "ck_customer_savings_ledger_direction",
                schema: "public",
                table: "customer_savings_ledger_entries");

            migrationBuilder.DropCheckConstraint(
                name: "ck_customer_savings_ledger_entry_type",
                schema: "public",
                table: "customer_savings_ledger_entries");

            migrationBuilder.DropCheckConstraint(
                name: "ck_customer_savings_ledger_mode_required",
                schema: "public",
                table: "customer_savings_ledger_entries");

            migrationBuilder.CreateTable(
                name: "opening_balance_sessions",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    as_of_date = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    control_totals_json = table.Column<string>(type: "jsonb", nullable: false, defaultValueSql: "'{}'::jsonb"),
                    signed_off_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    signed_off_by_device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    signed_off_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    sign_off_notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_opening_balance_sessions", x => x.id);
                    table.CheckConstraint("ck_opening_balance_sessions_signoff", "status <> 'Completed' OR (signed_off_by_user_id IS NOT NULL AND signed_off_at IS NOT NULL AND signed_off_by_device_id IS NOT NULL)");
                    table.CheckConstraint("ck_opening_balance_sessions_status", "status IN ('Draft', 'Completed')");
                    table.ForeignKey(
                        name: "FK_opening_balance_sessions_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "public",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_opening_balance_sessions_users_created_by_user_id",
                        column: x => x.created_by_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_opening_balance_sessions_users_signed_off_by_user_id",
                        column: x => x.signed_off_by_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "opening_balance_batches",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    session_id = table.Column<Guid>(type: "uuid", nullable: false),
                    batch_number = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: false),
                    category = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    source_format = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    file_name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    as_of_date = table.Column<DateOnly>(type: "date", nullable: false),
                    payload_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    total_rows = table.Column<int>(type: "integer", nullable: false),
                    valid_rows = table.Column<int>(type: "integer", nullable: false),
                    invalid_rows = table.Column<int>(type: "integer", nullable: false),
                    duplicate_rows = table.Column<int>(type: "integer", nullable: false),
                    total_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    submitted_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    submitted_by_device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    operation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    posted_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    posted_by_device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    posted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_opening_balance_batches", x => x.id);
                    table.CheckConstraint("ck_opening_balance_batches_category", "category IN ('Customers', 'Suppliers', 'Savings', 'Inventory', 'ShopCash', 'WorkerCash', 'Bank', 'Upi', 'CardClearing', 'PendingVerificationClearing')");
                    table.CheckConstraint("ck_opening_balance_batches_counts", "total_rows >= 0 AND valid_rows >= 0 AND invalid_rows >= 0 AND duplicate_rows >= 0 AND total_amount >= 0");
                    table.CheckConstraint("ck_opening_balance_batches_format", "source_format IN ('Manual', 'Csv', 'Xlsx')");
                    table.CheckConstraint("ck_opening_balance_batches_status", "status IN ('Staged', 'Posted', 'Discarded')");
                    table.ForeignKey(
                        name: "FK_opening_balance_batches_opening_balance_sessions_session_id",
                        column: x => x.session_id,
                        principalSchema: "public",
                        principalTable: "opening_balance_sessions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_opening_balance_batches_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "public",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_opening_balance_batches_users_posted_by_user_id",
                        column: x => x.posted_by_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_opening_balance_batches_users_submitted_by_user_id",
                        column: x => x.submitted_by_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "opening_balance_journal_entries",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    session_id = table.Column<Guid>(type: "uuid", nullable: false),
                    batch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    category = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    account_code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    account_name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    account_side = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    debit = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    credit = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    entry_date = table.Column<DateOnly>(type: "date", nullable: false),
                    sub_ledger_type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    sub_ledger_ref_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    entity_id = table.Column<Guid>(type: "uuid", nullable: true),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: true),
                    notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    recorded_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    operation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_opening_balance_journal_entries", x => x.id);
                    table.CheckConstraint("ck_opening_balance_journal_category", "category IN ('Customers', 'Suppliers', 'Savings', 'Inventory', 'ShopCash', 'WorkerCash', 'Bank', 'Upi', 'CardClearing', 'PendingVerificationClearing')");
                    table.CheckConstraint("ck_opening_balance_journal_debit_credit", "debit >= 0 AND credit >= 0 AND ((debit > 0 AND credit = 0) OR (credit > 0 AND debit = 0))");
                    table.CheckConstraint("ck_opening_balance_journal_side", "account_side IN ('Asset', 'Liability', 'Equity')");
                    table.ForeignKey(
                        name: "FK_opening_balance_journal_entries_branches_branch_id",
                        column: x => x.branch_id,
                        principalSchema: "public",
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_opening_balance_journal_entries_opening_balance_batches_bat~",
                        column: x => x.batch_id,
                        principalSchema: "public",
                        principalTable: "opening_balance_batches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_opening_balance_journal_entries_opening_balance_sessions_se~",
                        column: x => x.session_id,
                        principalSchema: "public",
                        principalTable: "opening_balance_sessions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_opening_balance_journal_entries_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "public",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_opening_balance_journal_entries_users_recorded_by_user_id",
                        column: x => x.recorded_by_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "opening_balance_staged_lines",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    batch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_number = table.Column<int>(type: "integer", nullable: false),
                    external_ref = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    entity_key = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    quantity = table.Column<int>(type: "integer", nullable: true),
                    unit_cost = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    normalized_data_json = table.Column<string>(type: "jsonb", nullable: false, defaultValueSql: "'{}'::jsonb"),
                    is_valid = table.Column<bool>(type: "boolean", nullable: false),
                    is_duplicate = table.Column<bool>(type: "boolean", nullable: false),
                    validation_errors_json = table.Column<string>(type: "jsonb", nullable: false, defaultValueSql: "'[]'::jsonb"),
                    posted_ref_type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    posted_ref_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_opening_balance_staged_lines", x => x.id);
                    table.CheckConstraint("ck_opening_balance_staged_lines_values", "line_number > 0 AND amount >= 0 AND (quantity IS NULL OR quantity >= 0) AND (unit_cost IS NULL OR unit_cost >= 0)");
                    table.ForeignKey(
                        name: "FK_opening_balance_staged_lines_opening_balance_batches_batch_~",
                        column: x => x.batch_id,
                        principalSchema: "public",
                        principalTable: "opening_balance_batches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_opening_balance_staged_lines_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "public",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_worker_cash_ledger_entry_type",
                schema: "public",
                table: "wasooli_worker_cash_ledger_entries",
                sql: "entry_type IN ('CollectionDeclared', 'OwnerDirectEntryIn', 'DepositVerified', 'OwnerDirectDepositOut', 'OpeningBalance')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_customer_savings_ledger_direction",
                schema: "public",
                table: "customer_savings_ledger_entries",
                sql: "(entry_type IN ('Deposit', 'RedemptionReversal', 'TransferIn', 'Bonus', 'OpeningBalance') AND credit > 0 AND debit = 0) OR (entry_type IN ('Redemption', 'Withdrawal', 'TransferOut', 'UdhaarSettlement') AND debit > 0 AND credit = 0)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_customer_savings_ledger_entry_type",
                schema: "public",
                table: "customer_savings_ledger_entries",
                sql: "entry_type IN ('Deposit', 'Redemption', 'RedemptionReversal', 'Withdrawal', 'TransferOut', 'TransferIn', 'UdhaarSettlement', 'Bonus', 'OpeningBalance')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_customer_savings_ledger_mode_required",
                schema: "public",
                table: "customer_savings_ledger_entries",
                sql: "(entry_type IN ('Deposit', 'Withdrawal') AND payment_mode IS NOT NULL) OR (entry_type IN ('UdhaarSettlement', 'OpeningBalance') AND payment_mode IS NULL) OR (entry_type NOT IN ('Deposit', 'Withdrawal', 'UdhaarSettlement', 'OpeningBalance'))");

            migrationBuilder.CreateIndex(
                name: "IX_opening_balance_batches_posted_by_user_id",
                schema: "public",
                table: "opening_balance_batches",
                column: "posted_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_opening_balance_batches_session_id",
                schema: "public",
                table: "opening_balance_batches",
                column: "session_id");

            migrationBuilder.CreateIndex(
                name: "IX_opening_balance_batches_submitted_by_user_id",
                schema: "public",
                table: "opening_balance_batches",
                column: "submitted_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_opening_balance_batches_tenant_category_status",
                schema: "public",
                table: "opening_balance_batches",
                columns: new[] { "tenant_id", "category", "status" });

            migrationBuilder.CreateIndex(
                name: "ux_opening_balance_batches_active_payload",
                schema: "public",
                table: "opening_balance_batches",
                columns: new[] { "tenant_id", "session_id", "category", "payload_hash" },
                unique: true,
                filter: "status <> 'Discarded'");

            migrationBuilder.CreateIndex(
                name: "ux_opening_balance_batches_tenant_number",
                schema: "public",
                table: "opening_balance_batches",
                columns: new[] { "tenant_id", "batch_number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_opening_balance_journal_entries_batch_id",
                schema: "public",
                table: "opening_balance_journal_entries",
                column: "batch_id");

            migrationBuilder.CreateIndex(
                name: "IX_opening_balance_journal_entries_branch_id",
                schema: "public",
                table: "opening_balance_journal_entries",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "IX_opening_balance_journal_entries_recorded_by_user_id",
                schema: "public",
                table: "opening_balance_journal_entries",
                column: "recorded_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_opening_balance_journal_entries_session_id",
                schema: "public",
                table: "opening_balance_journal_entries",
                column: "session_id");

            migrationBuilder.CreateIndex(
                name: "ix_opening_balance_journal_tenant_batch",
                schema: "public",
                table: "opening_balance_journal_entries",
                columns: new[] { "tenant_id", "batch_id" });

            migrationBuilder.CreateIndex(
                name: "ix_opening_balance_journal_tenant_session_cat",
                schema: "public",
                table: "opening_balance_journal_entries",
                columns: new[] { "tenant_id", "session_id", "category", "id" });

            migrationBuilder.CreateIndex(
                name: "IX_opening_balance_sessions_created_by_user_id",
                schema: "public",
                table: "opening_balance_sessions",
                column: "created_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_opening_balance_sessions_signed_off_by_user_id",
                schema: "public",
                table: "opening_balance_sessions",
                column: "signed_off_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ux_opening_balance_sessions_tenant",
                schema: "public",
                table: "opening_balance_sessions",
                column: "tenant_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_opening_balance_staged_lines_batch_id",
                schema: "public",
                table: "opening_balance_staged_lines",
                column: "batch_id");

            migrationBuilder.CreateIndex(
                name: "ix_opening_balance_staged_lines_entity_key",
                schema: "public",
                table: "opening_balance_staged_lines",
                columns: new[] { "tenant_id", "entity_key" },
                filter: "entity_key IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_opening_balance_staged_lines_batch_line",
                schema: "public",
                table: "opening_balance_staged_lines",
                columns: new[] { "tenant_id", "batch_id", "line_number" },
                unique: true);

            migrationBuilder.Sql(@"
                ALTER TABLE public.opening_balance_sessions ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.opening_balance_sessions FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation_policy ON public.opening_balance_sessions
                    USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

                ALTER TABLE public.opening_balance_batches ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.opening_balance_batches FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation_policy ON public.opening_balance_batches
                    USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

                ALTER TABLE public.opening_balance_staged_lines ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.opening_balance_staged_lines FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation_policy ON public.opening_balance_staged_lines
                    USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

                ALTER TABLE public.opening_balance_journal_entries ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.opening_balance_journal_entries FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation_policy ON public.opening_balance_journal_entries
                    USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'storeos_app') THEN
                        GRANT SELECT, INSERT, UPDATE, DELETE ON public.opening_balance_sessions TO storeos_app;
                        GRANT SELECT, INSERT, UPDATE, DELETE ON public.opening_balance_batches TO storeos_app;
                        GRANT SELECT, INSERT, UPDATE, DELETE ON public.opening_balance_staged_lines TO storeos_app;
                        GRANT SELECT, INSERT ON public.opening_balance_journal_entries TO storeos_app;
                        REVOKE UPDATE, DELETE, TRUNCATE ON public.opening_balance_journal_entries FROM storeos_app;
                        GRANT USAGE, SELECT ON SEQUENCE public.opening_balance_journal_entries_id_seq TO storeos_app;
                    END IF;
                END $$;
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
                DROP POLICY IF EXISTS tenant_isolation_policy ON public.opening_balance_journal_entries;
                DROP POLICY IF EXISTS tenant_isolation_policy ON public.opening_balance_staged_lines;
                DROP POLICY IF EXISTS tenant_isolation_policy ON public.opening_balance_batches;
                DROP POLICY IF EXISTS tenant_isolation_policy ON public.opening_balance_sessions;
            ");

            migrationBuilder.DropTable(
                name: "opening_balance_journal_entries",
                schema: "public");

            migrationBuilder.DropTable(
                name: "opening_balance_staged_lines",
                schema: "public");

            migrationBuilder.DropTable(
                name: "opening_balance_batches",
                schema: "public");

            migrationBuilder.DropTable(
                name: "opening_balance_sessions",
                schema: "public");

            migrationBuilder.DropCheckConstraint(
                name: "ck_worker_cash_ledger_entry_type",
                schema: "public",
                table: "wasooli_worker_cash_ledger_entries");

            migrationBuilder.DropCheckConstraint(
                name: "ck_customer_savings_ledger_direction",
                schema: "public",
                table: "customer_savings_ledger_entries");

            migrationBuilder.DropCheckConstraint(
                name: "ck_customer_savings_ledger_entry_type",
                schema: "public",
                table: "customer_savings_ledger_entries");

            migrationBuilder.DropCheckConstraint(
                name: "ck_customer_savings_ledger_mode_required",
                schema: "public",
                table: "customer_savings_ledger_entries");

            migrationBuilder.AddCheckConstraint(
                name: "ck_worker_cash_ledger_entry_type",
                schema: "public",
                table: "wasooli_worker_cash_ledger_entries",
                sql: "entry_type IN ('CollectionDeclared', 'OwnerDirectEntryIn', 'DepositVerified', 'OwnerDirectDepositOut')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_customer_savings_ledger_direction",
                schema: "public",
                table: "customer_savings_ledger_entries",
                sql: "(entry_type IN ('Deposit', 'RedemptionReversal', 'TransferIn', 'Bonus') AND credit > 0 AND debit = 0) OR (entry_type IN ('Redemption', 'Withdrawal', 'TransferOut', 'UdhaarSettlement') AND debit > 0 AND credit = 0)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_customer_savings_ledger_entry_type",
                schema: "public",
                table: "customer_savings_ledger_entries",
                sql: "entry_type IN ('Deposit', 'Redemption', 'RedemptionReversal', 'Withdrawal', 'TransferOut', 'TransferIn', 'UdhaarSettlement', 'Bonus')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_customer_savings_ledger_mode_required",
                schema: "public",
                table: "customer_savings_ledger_entries",
                sql: "(entry_type IN ('Deposit', 'Withdrawal') AND payment_mode IS NOT NULL) OR (entry_type = 'UdhaarSettlement' AND payment_mode IS NULL) OR (entry_type NOT IN ('Deposit', 'Withdrawal', 'UdhaarSettlement'))");
        }
    }
}
