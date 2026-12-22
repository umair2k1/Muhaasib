using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Muhaasib.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class _057_WasooliCollectionsAndCashInHand : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "wasooli_assignments",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    worker_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: true),
                    target_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    due_date = table.Column<DateOnly>(type: "date", nullable: true),
                    notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    assigned_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancelled_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    cancel_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_wasooli_assignments", x => x.id);
                    table.CheckConstraint("ck_wasooli_assignments_status", "status IN ('Active', 'Completed', 'Cancelled')");
                    table.CheckConstraint("ck_wasooli_assignments_target_amount", "target_amount IS NULL OR target_amount > 0");
                    table.ForeignKey(
                        name: "FK_wasooli_assignments_branches_branch_id",
                        column: x => x.branch_id,
                        principalSchema: "public",
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_wasooli_assignments_customers_customer_id",
                        column: x => x.customer_id,
                        principalSchema: "public",
                        principalTable: "customers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_wasooli_assignments_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "public",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_wasooli_assignments_users_assigned_by_user_id",
                        column: x => x.assigned_by_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_wasooli_assignments_users_cancelled_by_user_id",
                        column: x => x.cancelled_by_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_wasooli_assignments_users_worker_user_id",
                        column: x => x.worker_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "wasooli_deposits",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    worker_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    declared_deposit_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    verified_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    discrepancy_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    source = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    deposit_date = table.Column<DateOnly>(type: "date", nullable: false),
                    submitted_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    verified_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    verified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    verification_notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    operation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    idempotency_key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_wasooli_deposits", x => x.id);
                    table.CheckConstraint("ck_wasooli_deposits_declared_amount", "declared_deposit_amount > 0");
                    table.CheckConstraint("ck_wasooli_deposits_source", "source IN ('WorkerSubmitted', 'OwnerDirectEntry')");
                    table.CheckConstraint("ck_wasooli_deposits_status", "status IN ('PendingVerification', 'Verified', 'Rejected')");
                    table.CheckConstraint("ck_wasooli_deposits_verified_amount", "(status = 'PendingVerification' AND verified_amount IS NULL AND discrepancy_amount IS NULL) OR (status = 'Verified' AND verified_amount > 0 AND verified_amount <= declared_deposit_amount AND discrepancy_amount = declared_deposit_amount - verified_amount) OR (status = 'Rejected' AND verified_amount = 0 AND discrepancy_amount = declared_deposit_amount)");
                    table.ForeignKey(
                        name: "FK_wasooli_deposits_branches_branch_id",
                        column: x => x.branch_id,
                        principalSchema: "public",
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_wasooli_deposits_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "public",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_wasooli_deposits_users_submitted_by_user_id",
                        column: x => x.submitted_by_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_wasooli_deposits_users_verified_by_user_id",
                        column: x => x.verified_by_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_wasooli_deposits_users_worker_user_id",
                        column: x => x.worker_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "wasooli_collections",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_account_payment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    assignment_id = table.Column<Guid>(type: "uuid", nullable: true),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    worker_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    entered_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    payment_mode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    collection_date = table.Column<DateOnly>(type: "date", nullable: false),
                    reference = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    operation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    idempotency_key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_wasooli_collections", x => x.id);
                    table.CheckConstraint("ck_wasooli_collections_amount", "amount > 0");
                    table.CheckConstraint("ck_wasooli_collections_payment_mode", "payment_mode IN ('Cash', 'UPI', 'DebitCard', 'CreditCard', 'Card')");
                    table.CheckConstraint("ck_wasooli_collections_source", "source IN ('WorkerDeclared', 'OwnerDirectEntry')");
                    table.ForeignKey(
                        name: "FK_wasooli_collections_branches_branch_id",
                        column: x => x.branch_id,
                        principalSchema: "public",
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_wasooli_collections_customer_account_payments_customer_acco~",
                        column: x => x.customer_account_payment_id,
                        principalSchema: "public",
                        principalTable: "customer_account_payments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_wasooli_collections_customers_customer_id",
                        column: x => x.customer_id,
                        principalSchema: "public",
                        principalTable: "customers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_wasooli_collections_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "public",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_wasooli_collections_users_entered_by_user_id",
                        column: x => x.entered_by_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_wasooli_collections_users_worker_user_id",
                        column: x => x.worker_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_wasooli_collections_wasooli_assignments_assignment_id",
                        column: x => x.assignment_id,
                        principalSchema: "public",
                        principalTable: "wasooli_assignments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "wasooli_worker_cash_ledger_entries",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    worker_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    entry_type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    debit = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    credit = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    entry_date = table.Column<DateOnly>(type: "date", nullable: false),
                    collection_id = table.Column<Guid>(type: "uuid", nullable: true),
                    deposit_id = table.Column<Guid>(type: "uuid", nullable: true),
                    ref_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    recorded_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    operation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_wasooli_worker_cash_ledger_entries", x => x.id);
                    table.CheckConstraint("ck_worker_cash_ledger_entry_type", "entry_type IN ('CollectionDeclared', 'OwnerDirectEntryIn', 'DepositVerified', 'OwnerDirectDepositOut')");
                    table.CheckConstraint("ck_worker_cash_ledger_one_side", "(debit > 0 AND credit = 0) OR (credit > 0 AND debit = 0)");
                    table.ForeignKey(
                        name: "FK_wasooli_worker_cash_ledger_entries_branches_branch_id",
                        column: x => x.branch_id,
                        principalSchema: "public",
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_wasooli_worker_cash_ledger_entries_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "public",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_wasooli_worker_cash_ledger_entries_users_recorded_by_user_id",
                        column: x => x.recorded_by_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_wasooli_worker_cash_ledger_entries_users_worker_user_id",
                        column: x => x.worker_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_wasooli_worker_cash_ledger_entries_wasooli_collections_coll~",
                        column: x => x.collection_id,
                        principalSchema: "public",
                        principalTable: "wasooli_collections",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_wasooli_worker_cash_ledger_entries_wasooli_deposits_deposit~",
                        column: x => x.deposit_id,
                        principalSchema: "public",
                        principalTable: "wasooli_deposits",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_wasooli_assignments_assigned_by_user_id",
                schema: "public",
                table: "wasooli_assignments",
                column: "assigned_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_wasooli_assignments_branch_id",
                schema: "public",
                table: "wasooli_assignments",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "IX_wasooli_assignments_cancelled_by_user_id",
                schema: "public",
                table: "wasooli_assignments",
                column: "cancelled_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_wasooli_assignments_customer_id",
                schema: "public",
                table: "wasooli_assignments",
                column: "customer_id");

            migrationBuilder.CreateIndex(
                name: "ix_wasooli_assignments_tenant_customer_status",
                schema: "public",
                table: "wasooli_assignments",
                columns: new[] { "tenant_id", "customer_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_wasooli_assignments_tenant_worker_status",
                schema: "public",
                table: "wasooli_assignments",
                columns: new[] { "tenant_id", "worker_user_id", "status" });

            migrationBuilder.CreateIndex(
                name: "IX_wasooli_assignments_worker_user_id",
                schema: "public",
                table: "wasooli_assignments",
                column: "worker_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_wasooli_collections_assignment_id",
                schema: "public",
                table: "wasooli_collections",
                column: "assignment_id");

            migrationBuilder.CreateIndex(
                name: "IX_wasooli_collections_branch_id",
                schema: "public",
                table: "wasooli_collections",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "IX_wasooli_collections_customer_id",
                schema: "public",
                table: "wasooli_collections",
                column: "customer_id");

            migrationBuilder.CreateIndex(
                name: "IX_wasooli_collections_entered_by_user_id",
                schema: "public",
                table: "wasooli_collections",
                column: "entered_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_wasooli_collections_tenant_assignment",
                schema: "public",
                table: "wasooli_collections",
                columns: new[] { "tenant_id", "assignment_id" });

            migrationBuilder.CreateIndex(
                name: "ix_wasooli_collections_tenant_customer_date",
                schema: "public",
                table: "wasooli_collections",
                columns: new[] { "tenant_id", "customer_id", "collection_date" });

            migrationBuilder.CreateIndex(
                name: "ix_wasooli_collections_tenant_worker_date",
                schema: "public",
                table: "wasooli_collections",
                columns: new[] { "tenant_id", "worker_user_id", "collection_date" });

            migrationBuilder.CreateIndex(
                name: "IX_wasooli_collections_worker_user_id",
                schema: "public",
                table: "wasooli_collections",
                column: "worker_user_id");

            migrationBuilder.CreateIndex(
                name: "ux_wasooli_collections_customer_account_payment_id",
                schema: "public",
                table: "wasooli_collections",
                column: "customer_account_payment_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_wasooli_deposits_branch_id",
                schema: "public",
                table: "wasooli_deposits",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "IX_wasooli_deposits_submitted_by_user_id",
                schema: "public",
                table: "wasooli_deposits",
                column: "submitted_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_wasooli_deposits_tenant_branch_date",
                schema: "public",
                table: "wasooli_deposits",
                columns: new[] { "tenant_id", "branch_id", "deposit_date" });

            migrationBuilder.CreateIndex(
                name: "ix_wasooli_deposits_tenant_worker_status",
                schema: "public",
                table: "wasooli_deposits",
                columns: new[] { "tenant_id", "worker_user_id", "status" });

            migrationBuilder.CreateIndex(
                name: "IX_wasooli_deposits_verified_by_user_id",
                schema: "public",
                table: "wasooli_deposits",
                column: "verified_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_wasooli_deposits_worker_user_id",
                schema: "public",
                table: "wasooli_deposits",
                column: "worker_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_wasooli_worker_cash_ledger_entries_branch_id",
                schema: "public",
                table: "wasooli_worker_cash_ledger_entries",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "IX_wasooli_worker_cash_ledger_entries_collection_id",
                schema: "public",
                table: "wasooli_worker_cash_ledger_entries",
                column: "collection_id");

            migrationBuilder.CreateIndex(
                name: "IX_wasooli_worker_cash_ledger_entries_deposit_id",
                schema: "public",
                table: "wasooli_worker_cash_ledger_entries",
                column: "deposit_id");

            migrationBuilder.CreateIndex(
                name: "IX_wasooli_worker_cash_ledger_entries_recorded_by_user_id",
                schema: "public",
                table: "wasooli_worker_cash_ledger_entries",
                column: "recorded_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_wasooli_worker_cash_ledger_entries_worker_user_id",
                schema: "public",
                table: "wasooli_worker_cash_ledger_entries",
                column: "worker_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_worker_cash_ledger_tenant_branch_date",
                schema: "public",
                table: "wasooli_worker_cash_ledger_entries",
                columns: new[] { "tenant_id", "branch_id", "entry_date" });

            migrationBuilder.CreateIndex(
                name: "ix_worker_cash_ledger_tenant_worker_date",
                schema: "public",
                table: "wasooli_worker_cash_ledger_entries",
                columns: new[] { "tenant_id", "worker_user_id", "entry_date", "id" });

            migrationBuilder.Sql(@"
                CREATE UNIQUE INDEX IF NOT EXISTS ux_wasooli_assignments_active_scope
                    ON public.wasooli_assignments (
                        tenant_id,
                        worker_user_id,
                        customer_id,
                        COALESCE(branch_id, '00000000-0000-0000-0000-000000000000'::uuid)
                    )
                    WHERE status = 'Active';

                ALTER TABLE public.wasooli_assignments ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.wasooli_assignments FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation_policy ON public.wasooli_assignments
                    USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

                ALTER TABLE public.wasooli_collections ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.wasooli_collections FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation_policy ON public.wasooli_collections
                    USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

                ALTER TABLE public.wasooli_deposits ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.wasooli_deposits FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation_policy ON public.wasooli_deposits
                    USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

                ALTER TABLE public.wasooli_worker_cash_ledger_entries ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.wasooli_worker_cash_ledger_entries FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation_policy ON public.wasooli_worker_cash_ledger_entries
                    USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'storeos_app') THEN
                        GRANT SELECT, INSERT, UPDATE, DELETE ON public.wasooli_assignments TO storeos_app;
                        GRANT SELECT, INSERT, UPDATE, DELETE ON public.wasooli_deposits TO storeos_app;
                        GRANT SELECT, INSERT ON public.wasooli_collections TO storeos_app;
                        REVOKE UPDATE, DELETE, TRUNCATE ON public.wasooli_collections FROM storeos_app;
                        GRANT SELECT, INSERT ON public.wasooli_worker_cash_ledger_entries TO storeos_app;
                        REVOKE UPDATE, DELETE, TRUNCATE ON public.wasooli_worker_cash_ledger_entries FROM storeos_app;
                        GRANT USAGE, SELECT ON SEQUENCE public.wasooli_worker_cash_ledger_entries_id_seq TO storeos_app;
                    END IF;
                END $$;

                -- Backfill new wasooli permissions for existing tenant roles.
                INSERT INTO public.role_permissions (role_id, permission_code)
                SELECT r.id, 'wasooli:manage'
                FROM public.roles r
                WHERE r.is_owner = true
                ON CONFLICT DO NOTHING;

                INSERT INTO public.role_permissions (role_id, permission_code)
                SELECT r.id, 'wasooli:collect'
                FROM public.roles r
                WHERE r.is_owner = true OR lower(r.name) = 'worker'
                ON CONFLICT DO NOTHING;
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
                DELETE FROM public.role_permissions
                WHERE permission_code IN ('wasooli:manage', 'wasooli:collect');

                DROP POLICY IF EXISTS tenant_isolation_policy ON public.wasooli_worker_cash_ledger_entries;
                DROP POLICY IF EXISTS tenant_isolation_policy ON public.wasooli_deposits;
                DROP POLICY IF EXISTS tenant_isolation_policy ON public.wasooli_collections;
                DROP POLICY IF EXISTS tenant_isolation_policy ON public.wasooli_assignments;
                DROP INDEX IF EXISTS public.ux_wasooli_assignments_active_scope;
            ");

            migrationBuilder.DropTable(
                name: "wasooli_worker_cash_ledger_entries",
                schema: "public");

            migrationBuilder.DropTable(
                name: "wasooli_collections",
                schema: "public");

            migrationBuilder.DropTable(
                name: "wasooli_deposits",
                schema: "public");

            migrationBuilder.DropTable(
                name: "wasooli_assignments",
                schema: "public");
        }
    }
}
