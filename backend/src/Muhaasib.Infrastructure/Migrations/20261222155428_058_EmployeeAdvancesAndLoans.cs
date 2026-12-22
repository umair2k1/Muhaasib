using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Muhaasib.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class _058_EmployeeAdvancesAndLoans : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "employee_advances",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: true),
                    advance_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    principal_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    advance_date = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_by_device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    approved_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    approved_by_device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    disbursed_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    disbursed_by_device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    disbursed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    disbursement_date = table.Column<DateOnly>(type: "date", nullable: true),
                    disbursement_payment_mode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    disbursement_payment_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    disbursement_reference = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    settled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancelled_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    cancelled_by_device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancel_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_employee_advances", x => x.id);
                    table.CheckConstraint("ck_employee_advances_disbursement_payment_mode", "disbursement_payment_mode IS NULL OR disbursement_payment_mode IN ('Cash', 'UPI', 'BankTransfer', 'Cheque')");
                    table.CheckConstraint("ck_employee_advances_principal_amount", "principal_amount > 0");
                    table.CheckConstraint("ck_employee_advances_status", "status IN ('Approved', 'Disbursed', 'Settled', 'Cancelled')");
                    table.CheckConstraint("ck_employee_advances_type", "advance_type IN ('SalaryAdvance', 'EmployeeLoan')");
                    table.ForeignKey(
                        name: "FK_employee_advances_branches_branch_id",
                        column: x => x.branch_id,
                        principalSchema: "public",
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_employee_advances_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "public",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_employee_advances_users_approved_by_user_id",
                        column: x => x.approved_by_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_employee_advances_users_cancelled_by_user_id",
                        column: x => x.cancelled_by_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_employee_advances_users_created_by_user_id",
                        column: x => x.created_by_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_employee_advances_users_disbursed_by_user_id",
                        column: x => x.disbursed_by_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_employee_advances_users_employee_user_id",
                        column: x => x.employee_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "employee_advance_ledger_entries",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    advance_id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: true),
                    entry_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    debit = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    credit = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    entry_date = table.Column<DateOnly>(type: "date", nullable: false),
                    payment_mode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    payment_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    linked_expense_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reversed_entry_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reference = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    recorded_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    operation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_employee_advance_ledger_entries", x => x.id);
                    table.CheckConstraint("ck_employee_advance_ledger_debit_credit_non_negative", "debit >= 0 AND credit >= 0 AND ((debit > 0 AND credit = 0) OR (credit > 0 AND debit = 0))");
                    table.CheckConstraint("ck_employee_advance_ledger_direction", "(entry_type IN ('Disbursement', 'RepaymentReversal') AND debit > 0 AND credit = 0) OR (entry_type IN ('Repayment', 'SalaryDeduction', 'DisbursementReversal') AND credit > 0 AND debit = 0)");
                    table.CheckConstraint("ck_employee_advance_ledger_entry_type", "entry_type IN ('Disbursement', 'Repayment', 'SalaryDeduction', 'DisbursementReversal', 'RepaymentReversal')");
                    table.CheckConstraint("ck_employee_advance_ledger_expense_link", "linked_expense_id IS NULL OR entry_type = 'SalaryDeduction'");
                    table.CheckConstraint("ck_employee_advance_ledger_payment_mode", "payment_mode IS NULL OR payment_mode IN ('Cash', 'UPI', 'BankTransfer', 'Cheque')");
                    table.CheckConstraint("ck_employee_advance_ledger_reversal_link", "(entry_type IN ('DisbursementReversal', 'RepaymentReversal') AND reversed_entry_id IS NOT NULL) OR (entry_type NOT IN ('DisbursementReversal', 'RepaymentReversal') AND reversed_entry_id IS NULL)");
                    table.ForeignKey(
                        name: "FK_employee_advance_ledger_entries_branches_branch_id",
                        column: x => x.branch_id,
                        principalSchema: "public",
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_employee_advance_ledger_entries_employee_advance_ledger_ent~",
                        column: x => x.reversed_entry_id,
                        principalSchema: "public",
                        principalTable: "employee_advance_ledger_entries",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_employee_advance_ledger_entries_employee_advances_advance_id",
                        column: x => x.advance_id,
                        principalSchema: "public",
                        principalTable: "employee_advances",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_employee_advance_ledger_entries_expenses_linked_expense_id",
                        column: x => x.linked_expense_id,
                        principalSchema: "public",
                        principalTable: "expenses",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_employee_advance_ledger_entries_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "public",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_employee_advance_ledger_entries_users_employee_user_id",
                        column: x => x.employee_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_employee_advance_ledger_entries_users_recorded_by_user_id",
                        column: x => x.recorded_by_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_employee_advance_ledger_entries_branch_id",
                schema: "public",
                table: "employee_advance_ledger_entries",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "IX_employee_advance_ledger_entries_employee_user_id",
                schema: "public",
                table: "employee_advance_ledger_entries",
                column: "employee_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_employee_advance_ledger_entries_linked_expense_id",
                schema: "public",
                table: "employee_advance_ledger_entries",
                column: "linked_expense_id");

            migrationBuilder.CreateIndex(
                name: "IX_employee_advance_ledger_entries_recorded_by_user_id",
                schema: "public",
                table: "employee_advance_ledger_entries",
                column: "recorded_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_employee_advance_ledger_tenant_advance_date",
                schema: "public",
                table: "employee_advance_ledger_entries",
                columns: new[] { "tenant_id", "advance_id", "entry_date" });

            migrationBuilder.CreateIndex(
                name: "ix_employee_advance_ledger_tenant_employee_date",
                schema: "public",
                table: "employee_advance_ledger_entries",
                columns: new[] { "tenant_id", "employee_user_id", "entry_date" });

            migrationBuilder.CreateIndex(
                name: "ux_employee_advance_ledger_disbursement_per_advance",
                schema: "public",
                table: "employee_advance_ledger_entries",
                column: "advance_id",
                unique: true,
                filter: "entry_type = 'Disbursement'");

            migrationBuilder.CreateIndex(
                name: "ux_employee_advance_ledger_reversed_entry_id",
                schema: "public",
                table: "employee_advance_ledger_entries",
                column: "reversed_entry_id",
                unique: true,
                filter: "reversed_entry_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_employee_advances_approved_by_user_id",
                schema: "public",
                table: "employee_advances",
                column: "approved_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_employee_advances_branch_id",
                schema: "public",
                table: "employee_advances",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "IX_employee_advances_cancelled_by_user_id",
                schema: "public",
                table: "employee_advances",
                column: "cancelled_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_employee_advances_created_by_user_id",
                schema: "public",
                table: "employee_advances",
                column: "created_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_employee_advances_disbursed_by_user_id",
                schema: "public",
                table: "employee_advances",
                column: "disbursed_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_employee_advances_employee_user_id",
                schema: "public",
                table: "employee_advances",
                column: "employee_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_employee_advances_tenant_branch_date",
                schema: "public",
                table: "employee_advances",
                columns: new[] { "tenant_id", "branch_id", "advance_date" });

            migrationBuilder.CreateIndex(
                name: "ix_employee_advances_tenant_employee_status",
                schema: "public",
                table: "employee_advances",
                columns: new[] { "tenant_id", "employee_user_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_employee_advances_tenant_status_date",
                schema: "public",
                table: "employee_advances",
                columns: new[] { "tenant_id", "status", "advance_date" });

            migrationBuilder.Sql(@"
                ALTER TABLE public.employee_advances ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.employee_advances FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation_policy ON public.employee_advances
                    USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

                ALTER TABLE public.employee_advance_ledger_entries ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.employee_advance_ledger_entries FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation_policy ON public.employee_advance_ledger_entries
                    USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'storeos_app') THEN
                        GRANT SELECT, INSERT, UPDATE, DELETE ON public.employee_advances TO storeos_app;
                        GRANT SELECT, INSERT ON public.employee_advance_ledger_entries TO storeos_app;
                        REVOKE UPDATE, DELETE, TRUNCATE ON public.employee_advance_ledger_entries FROM storeos_app;
                    END IF;
                END $$;
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
                DROP POLICY IF EXISTS tenant_isolation_policy ON public.employee_advance_ledger_entries;
                DROP POLICY IF EXISTS tenant_isolation_policy ON public.employee_advances;
            ");

            migrationBuilder.DropTable(
                name: "employee_advance_ledger_entries",
                schema: "public");

            migrationBuilder.DropTable(
                name: "employee_advances",
                schema: "public");
        }
    }
}
