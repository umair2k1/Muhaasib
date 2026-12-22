using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Muhaasib.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class _060_CashAccountsTransfersAndDailyClose : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "payment_account_id",
                schema: "public",
                table: "liability_payments",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "payment_account_id",
                schema: "public",
                table: "customer_payments",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "payment_account_id",
                schema: "public",
                table: "customer_account_payments",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "daily_cash_sessions",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    business_date = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    opening_cash = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    opening_notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    opened_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    opened_by_device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    opened_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    expected_closing_cash = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    counted_closing_cash = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    discrepancy_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    discrepancy_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    submitted_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    submitted_by_device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    approved_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    approved_by_device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    approval_notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    reopen_count = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    last_reopened_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    last_reopened_by_device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    last_reopened_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_reopen_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_daily_cash_sessions", x => x.id);
                    table.CheckConstraint("ck_daily_cash_sessions_closed_at", "(status = 'Closed' AND closed_at IS NOT NULL) OR (status <> 'Closed' AND closed_at IS NULL)");
                    table.CheckConstraint("ck_daily_cash_sessions_counted_non_negative", "counted_closing_cash IS NULL OR counted_closing_cash >= 0");
                    table.CheckConstraint("ck_daily_cash_sessions_opening_non_negative", "opening_cash >= 0");
                    table.CheckConstraint("ck_daily_cash_sessions_reopen_count", "reopen_count >= 0");
                    table.CheckConstraint("ck_daily_cash_sessions_status", "status IN ('Open', 'PendingApproval', 'Closed')");
                    table.ForeignKey(
                        name: "FK_daily_cash_sessions_branches_branch_id",
                        column: x => x.branch_id,
                        principalSchema: "public",
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_daily_cash_sessions_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "public",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_daily_cash_sessions_users_approved_by_user_id",
                        column: x => x.approved_by_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_daily_cash_sessions_users_last_reopened_by_user_id",
                        column: x => x.last_reopened_by_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_daily_cash_sessions_users_opened_by_user_id",
                        column: x => x.opened_by_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_daily_cash_sessions_users_submitted_by_user_id",
                        column: x => x.submitted_by_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "financial_accounts",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    account_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: true),
                    owner_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    bank_name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    account_number_last4 = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: true),
                    upi_vpa = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    is_system = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_financial_accounts", x => x.id);
                    table.CheckConstraint("ck_financial_accounts_last4", "account_number_last4 IS NULL OR account_number_last4 ~ '^[0-9]{4}$'");
                    table.CheckConstraint("ck_financial_accounts_shop_cash_branch", "(account_type <> 'ShopCash') OR (branch_id IS NOT NULL)");
                    table.CheckConstraint("ck_financial_accounts_type", "account_type IN ('ShopCash', 'WorkerCash', 'Bank', 'Upi', 'CardClearing', 'PendingVerificationClearing', 'SupplierPayables', 'CustomerSavingsLiability')");
                    table.CheckConstraint("ck_financial_accounts_worker_cash_user", "(account_type = 'WorkerCash' AND owner_user_id IS NOT NULL) OR (account_type <> 'WorkerCash' AND owner_user_id IS NULL)");
                    table.ForeignKey(
                        name: "FK_financial_accounts_branches_branch_id",
                        column: x => x.branch_id,
                        principalSchema: "public",
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_financial_accounts_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "public",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_financial_accounts_users_created_by_user_id",
                        column: x => x.created_by_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_financial_accounts_users_owner_user_id",
                        column: x => x.owner_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "daily_cash_session_events",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    session_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    business_date = table.Column<DateOnly>(type: "date", nullable: false),
                    event_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    opening_cash = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    expected_closing_cash = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    counted_closing_cash = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    discrepancy_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    actor_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    operation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_daily_cash_session_events", x => x.id);
                    table.CheckConstraint("ck_daily_cash_session_events_type", "event_type IN ('Opened', 'ClosingSubmitted', 'ClosingApproved', 'ClosingRejected', 'DayReopened')");
                    table.ForeignKey(
                        name: "FK_daily_cash_session_events_branches_branch_id",
                        column: x => x.branch_id,
                        principalSchema: "public",
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_daily_cash_session_events_daily_cash_sessions_session_id",
                        column: x => x.session_id,
                        principalSchema: "public",
                        principalTable: "daily_cash_sessions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_daily_cash_session_events_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "public",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_daily_cash_session_events_users_actor_user_id",
                        column: x => x.actor_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "internal_transfers",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    transfer_number = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: false),
                    from_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    to_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_branch_id = table.Column<Guid>(type: "uuid", nullable: true),
                    to_branch_id = table.Column<Guid>(type: "uuid", nullable: true),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    transfer_date = table.Column<DateOnly>(type: "date", nullable: false),
                    reference = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    reversal_of_transfer_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reversal_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    recorded_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    operation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    idempotency_key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_internal_transfers", x => x.id);
                    table.CheckConstraint("ck_internal_transfers_amount_positive", "amount > 0");
                    table.CheckConstraint("ck_internal_transfers_distinct_accounts", "from_account_id <> to_account_id");
                    table.CheckConstraint("ck_internal_transfers_reversal_reason", "(reversal_of_transfer_id IS NULL) OR (reversal_reason IS NOT NULL AND length(btrim(reversal_reason)) > 0)");
                    table.ForeignKey(
                        name: "FK_internal_transfers_branches_from_branch_id",
                        column: x => x.from_branch_id,
                        principalSchema: "public",
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_internal_transfers_branches_to_branch_id",
                        column: x => x.to_branch_id,
                        principalSchema: "public",
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_internal_transfers_financial_accounts_from_account_id",
                        column: x => x.from_account_id,
                        principalSchema: "public",
                        principalTable: "financial_accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_internal_transfers_financial_accounts_to_account_id",
                        column: x => x.to_account_id,
                        principalSchema: "public",
                        principalTable: "financial_accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_internal_transfers_internal_transfers_reversal_of_transfer_~",
                        column: x => x.reversal_of_transfer_id,
                        principalSchema: "public",
                        principalTable: "internal_transfers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_internal_transfers_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "public",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_internal_transfers_users_recorded_by_user_id",
                        column: x => x.recorded_by_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "financial_account_ledger_entries",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: true),
                    entry_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    debit = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    credit = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    entry_date = table.Column<DateOnly>(type: "date", nullable: false),
                    transfer_id = table.Column<Guid>(type: "uuid", nullable: true),
                    ref_type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ref_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    recorded_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    operation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_financial_account_ledger_entries", x => x.id);
                    table.CheckConstraint("ck_financial_account_ledger_debit_credit", "debit >= 0 AND credit >= 0 AND ((debit > 0 AND credit = 0) OR (credit > 0 AND debit = 0))");
                    table.CheckConstraint("ck_financial_account_ledger_direction", "(entry_type IN ('OpeningBalance', 'TransferIn', 'TransferReversalIn', 'PaymentIn', 'AdjustmentDebit') AND debit > 0 AND credit = 0) OR (entry_type IN ('TransferOut', 'TransferReversalOut', 'PaymentOut', 'AdjustmentCredit') AND credit > 0 AND debit = 0)");
                    table.CheckConstraint("ck_financial_account_ledger_entry_type", "entry_type IN ('OpeningBalance', 'TransferOut', 'TransferIn', 'TransferReversalOut', 'TransferReversalIn', 'PaymentIn', 'PaymentOut', 'AdjustmentDebit', 'AdjustmentCredit')");
                    table.ForeignKey(
                        name: "FK_financial_account_ledger_entries_branches_branch_id",
                        column: x => x.branch_id,
                        principalSchema: "public",
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_financial_account_ledger_entries_financial_accounts_account~",
                        column: x => x.account_id,
                        principalSchema: "public",
                        principalTable: "financial_accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_financial_account_ledger_entries_internal_transfers_transfe~",
                        column: x => x.transfer_id,
                        principalSchema: "public",
                        principalTable: "internal_transfers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_financial_account_ledger_entries_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "public",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_financial_account_ledger_entries_users_recorded_by_user_id",
                        column: x => x.recorded_by_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_daily_cash_session_events_actor_user_id",
                schema: "public",
                table: "daily_cash_session_events",
                column: "actor_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_daily_cash_session_events_branch_id",
                schema: "public",
                table: "daily_cash_session_events",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_daily_cash_session_events_session",
                schema: "public",
                table: "daily_cash_session_events",
                columns: new[] { "tenant_id", "session_id", "id" });

            migrationBuilder.CreateIndex(
                name: "IX_daily_cash_session_events_session_id",
                schema: "public",
                table: "daily_cash_session_events",
                column: "session_id");

            migrationBuilder.CreateIndex(
                name: "IX_daily_cash_sessions_approved_by_user_id",
                schema: "public",
                table: "daily_cash_sessions",
                column: "approved_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_daily_cash_sessions_branch_id",
                schema: "public",
                table: "daily_cash_sessions",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "IX_daily_cash_sessions_last_reopened_by_user_id",
                schema: "public",
                table: "daily_cash_sessions",
                column: "last_reopened_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_daily_cash_sessions_opened_by_user_id",
                schema: "public",
                table: "daily_cash_sessions",
                column: "opened_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_daily_cash_sessions_submitted_by_user_id",
                schema: "public",
                table: "daily_cash_sessions",
                column: "submitted_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_daily_cash_sessions_tenant_status_date",
                schema: "public",
                table: "daily_cash_sessions",
                columns: new[] { "tenant_id", "status", "business_date" });

            migrationBuilder.CreateIndex(
                name: "ux_daily_cash_sessions_tenant_branch_date",
                schema: "public",
                table: "daily_cash_sessions",
                columns: new[] { "tenant_id", "branch_id", "business_date" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_financial_account_ledger_account_date",
                schema: "public",
                table: "financial_account_ledger_entries",
                columns: new[] { "tenant_id", "account_id", "entry_date", "id" });

            migrationBuilder.CreateIndex(
                name: "IX_financial_account_ledger_entries_account_id",
                schema: "public",
                table: "financial_account_ledger_entries",
                column: "account_id");

            migrationBuilder.CreateIndex(
                name: "IX_financial_account_ledger_entries_branch_id",
                schema: "public",
                table: "financial_account_ledger_entries",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "IX_financial_account_ledger_entries_recorded_by_user_id",
                schema: "public",
                table: "financial_account_ledger_entries",
                column: "recorded_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_financial_account_ledger_entries_transfer_id",
                schema: "public",
                table: "financial_account_ledger_entries",
                column: "transfer_id");

            migrationBuilder.CreateIndex(
                name: "ix_financial_account_ledger_transfer",
                schema: "public",
                table: "financial_account_ledger_entries",
                columns: new[] { "tenant_id", "transfer_id" },
                filter: "transfer_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_financial_accounts_branch_id",
                schema: "public",
                table: "financial_accounts",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "IX_financial_accounts_created_by_user_id",
                schema: "public",
                table: "financial_accounts",
                column: "created_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_financial_accounts_owner_user_id",
                schema: "public",
                table: "financial_accounts",
                column: "owner_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_financial_accounts_tenant_type_active",
                schema: "public",
                table: "financial_accounts",
                columns: new[] { "tenant_id", "account_type", "is_active" });

            migrationBuilder.CreateIndex(
                name: "ux_financial_accounts_shop_cash_branch",
                schema: "public",
                table: "financial_accounts",
                columns: new[] { "tenant_id", "branch_id" },
                unique: true,
                filter: "account_type = 'ShopCash' AND branch_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_financial_accounts_tenant_code",
                schema: "public",
                table: "financial_accounts",
                columns: new[] { "tenant_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_financial_accounts_worker_cash_user",
                schema: "public",
                table: "financial_accounts",
                columns: new[] { "tenant_id", "owner_user_id" },
                unique: true,
                filter: "account_type = 'WorkerCash' AND owner_user_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_internal_transfers_from_account",
                schema: "public",
                table: "internal_transfers",
                columns: new[] { "tenant_id", "from_account_id", "transfer_date" });

            migrationBuilder.CreateIndex(
                name: "IX_internal_transfers_from_account_id",
                schema: "public",
                table: "internal_transfers",
                column: "from_account_id");

            migrationBuilder.CreateIndex(
                name: "IX_internal_transfers_from_branch_id",
                schema: "public",
                table: "internal_transfers",
                column: "from_branch_id");

            migrationBuilder.CreateIndex(
                name: "IX_internal_transfers_recorded_by_user_id",
                schema: "public",
                table: "internal_transfers",
                column: "recorded_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_internal_transfers_tenant_date",
                schema: "public",
                table: "internal_transfers",
                columns: new[] { "tenant_id", "transfer_date" });

            migrationBuilder.CreateIndex(
                name: "ix_internal_transfers_to_account",
                schema: "public",
                table: "internal_transfers",
                columns: new[] { "tenant_id", "to_account_id", "transfer_date" });

            migrationBuilder.CreateIndex(
                name: "IX_internal_transfers_to_account_id",
                schema: "public",
                table: "internal_transfers",
                column: "to_account_id");

            migrationBuilder.CreateIndex(
                name: "IX_internal_transfers_to_branch_id",
                schema: "public",
                table: "internal_transfers",
                column: "to_branch_id");

            migrationBuilder.CreateIndex(
                name: "ux_internal_transfers_reversal_of_id",
                schema: "public",
                table: "internal_transfers",
                column: "reversal_of_transfer_id",
                unique: true,
                filter: "reversal_of_transfer_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_internal_transfers_tenant_number",
                schema: "public",
                table: "internal_transfers",
                columns: new[] { "tenant_id", "transfer_number" },
                unique: true);

            migrationBuilder.Sql(@"
                ALTER TABLE public.financial_accounts ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.financial_accounts FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation_policy ON public.financial_accounts
                    USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

                ALTER TABLE public.internal_transfers ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.internal_transfers FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation_policy ON public.internal_transfers
                    USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

                ALTER TABLE public.financial_account_ledger_entries ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.financial_account_ledger_entries FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation_policy ON public.financial_account_ledger_entries
                    USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

                ALTER TABLE public.daily_cash_sessions ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.daily_cash_sessions FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation_policy ON public.daily_cash_sessions
                    USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

                ALTER TABLE public.daily_cash_session_events ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.daily_cash_session_events FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation_policy ON public.daily_cash_session_events
                    USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'storeos_app') THEN
                        GRANT SELECT, INSERT, UPDATE, DELETE ON public.financial_accounts TO storeos_app;
                        GRANT SELECT, INSERT, UPDATE, DELETE ON public.daily_cash_sessions TO storeos_app;
                        GRANT SELECT, INSERT ON public.internal_transfers TO storeos_app;
                        REVOKE UPDATE, DELETE, TRUNCATE ON public.internal_transfers FROM storeos_app;
                        GRANT SELECT, INSERT ON public.financial_account_ledger_entries TO storeos_app;
                        REVOKE UPDATE, DELETE, TRUNCATE ON public.financial_account_ledger_entries FROM storeos_app;
                        GRANT SELECT, INSERT ON public.daily_cash_session_events TO storeos_app;
                        REVOKE UPDATE, DELETE, TRUNCATE ON public.daily_cash_session_events FROM storeos_app;
                    END IF;
                END $$;
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
                DROP POLICY IF EXISTS tenant_isolation_policy ON public.daily_cash_session_events;
                DROP POLICY IF EXISTS tenant_isolation_policy ON public.daily_cash_sessions;
                DROP POLICY IF EXISTS tenant_isolation_policy ON public.financial_account_ledger_entries;
                DROP POLICY IF EXISTS tenant_isolation_policy ON public.internal_transfers;
                DROP POLICY IF EXISTS tenant_isolation_policy ON public.financial_accounts;
            ");

            migrationBuilder.DropTable(
                name: "daily_cash_session_events",
                schema: "public");

            migrationBuilder.DropTable(
                name: "financial_account_ledger_entries",
                schema: "public");

            migrationBuilder.DropTable(
                name: "daily_cash_sessions",
                schema: "public");

            migrationBuilder.DropTable(
                name: "internal_transfers",
                schema: "public");

            migrationBuilder.DropTable(
                name: "financial_accounts",
                schema: "public");

            migrationBuilder.DropColumn(
                name: "payment_account_id",
                schema: "public",
                table: "liability_payments");

            migrationBuilder.DropColumn(
                name: "payment_account_id",
                schema: "public",
                table: "customer_payments");

            migrationBuilder.DropColumn(
                name: "payment_account_id",
                schema: "public",
                table: "customer_account_payments");
        }
    }
}
