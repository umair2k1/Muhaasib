using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Muhaasib.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class _035_LocationTypesAndApprovals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "is_owner",
                schema: "public",
                table: "roles",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "holds_inventory",
                schema: "public",
                table: "branches",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<string>(
                name: "location_type",
                schema: "public",
                table: "branches",
                type: "character varying(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "Shop");

            migrationBuilder.AddColumn<Guid>(
                name: "location_type_id",
                schema: "public",
                table: "branches",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "maintains_cash_balance",
                schema: "public",
                table: "branches",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.CreateTable(
                name: "approval_requests",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: true),
                    operation_type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    entity_type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    entity_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    requester_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    requester_device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    requested_value = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    baseline_value = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    request_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    metadata = table.Column<string>(type: "jsonb", nullable: true),
                    decision = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false, defaultValue: "Pending"),
                    approver_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    approver_device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    decision_comment = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_approval_requests", x => x.id);
                    table.CheckConstraint("ck_approval_requests_decision", "decision IN ('Pending','Approved','Rejected','Cancelled')");
                    table.CheckConstraint("ck_approval_requests_decision_evidence", "(decision = 'Pending' AND approver_user_id IS NULL AND decided_at IS NULL) OR (decision IN ('Approved','Rejected') AND approver_user_id IS NOT NULL AND decided_at IS NOT NULL) OR (decision = 'Cancelled' AND approver_user_id IS NULL AND decided_at IS NOT NULL)");
                    table.CheckConstraint("ck_approval_requests_not_self", "approver_user_id IS NULL OR approver_user_id <> requester_user_id");
                    table.CheckConstraint("ck_approval_requests_operation_type", "char_length(btrim(operation_type)) > 0");
                    table.ForeignKey(
                        name: "FK_approval_requests_branches_branch_id",
                        column: x => x.branch_id,
                        principalSchema: "public",
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_approval_requests_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "public",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_approval_requests_users_approver_user_id",
                        column: x => x.approver_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_approval_requests_users_requester_user_id",
                        column: x => x.requester_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "location_types",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    maintains_cash_balance = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    holds_inventory = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    is_built_in = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_location_types", x => x.id);
                    table.CheckConstraint("ck_location_types_capability", "holds_inventory = true OR maintains_cash_balance = true");
                    table.CheckConstraint("ck_location_types_code", "code ~ '^[A-Za-z][A-Za-z0-9_-]{1,49}$'");
                    table.ForeignKey(
                        name: "FK_location_types_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "public",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_branches_location_type_id",
                schema: "public",
                table: "branches",
                column: "location_type_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_branches_location_type",
                schema: "public",
                table: "branches",
                sql: "char_length(btrim(location_type)) > 0");

            migrationBuilder.CreateIndex(
                name: "IX_approval_requests_approver_user_id",
                schema: "public",
                table: "approval_requests",
                column: "approver_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_approval_requests_branch_id",
                schema: "public",
                table: "approval_requests",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "IX_approval_requests_requester_user_id",
                schema: "public",
                table: "approval_requests",
                column: "requester_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_approval_requests_tenant_decision_requested",
                schema: "public",
                table: "approval_requests",
                columns: new[] { "tenant_id", "decision", "requested_at" });

            migrationBuilder.CreateIndex(
                name: "ix_approval_requests_tenant_op_entity",
                schema: "public",
                table: "approval_requests",
                columns: new[] { "tenant_id", "operation_type", "entity_id" });

            migrationBuilder.CreateIndex(
                name: "ix_approval_requests_tenant_requester_requested",
                schema: "public",
                table: "approval_requests",
                columns: new[] { "tenant_id", "requester_user_id", "requested_at" });

            migrationBuilder.CreateIndex(
                name: "ux_location_types_tenant_code",
                schema: "public",
                table: "location_types",
                columns: new[] { "tenant_id", "code" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_branches_location_types_location_type_id",
                schema: "public",
                table: "branches",
                column: "location_type_id",
                principalSchema: "public",
                principalTable: "location_types",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.Sql("""
                UPDATE public.roles r
                SET is_owner = true
                WHERE lower(btrim(r.name)) = 'owner'
                  AND EXISTS (
                      SELECT 1
                      FROM public.role_permissions rp
                      WHERE rp.role_id = r.id
                        AND rp.permission_code IN ('users:manage', 'settings:manage', 'branches:manage')
                      GROUP BY rp.role_id
                      HAVING COUNT(DISTINCT rp.permission_code) = 3
                  );

                DO $$
                DECLARE
                    rec RECORD;
                    base_name text;
                    suffix text;
                    truncated_base text;
                    candidate text;
                    suffix_num int;
                    max_utf16 int;
                    acc_utf16 int;
                    idx int;
                    ch text;
                    ch_utf16 int;
                BEGIN
                    FOR rec IN (
                        SELECT id, tenant_id, name
                        FROM (
                            SELECT id, tenant_id, name,
                                   ROW_NUMBER() OVER (
                                       PARTITION BY tenant_id, lower(btrim(name))
                                       ORDER BY is_owner DESC, id ASC
                                   ) AS rn
                            FROM public.roles
                        ) ranked
                        WHERE rn > 1
                    ) LOOP
                        base_name := btrim(rec.name);
                        suffix := ' (' || substr(replace(rec.id::text, '-', ''), 1, 8) || ')';
                        suffix_num := 1;

                        LOOP
                            -- Budget base length in UTF-16 code units to match FluentValidation's string.Length(100)
                            max_utf16 := 100 - char_length(suffix);
                            acc_utf16 := 0;
                            idx := 1;
                            truncated_base := '';
                            WHILE idx <= char_length(base_name) LOOP
                                ch := substr(base_name, idx, 1);
                                ch_utf16 := CASE WHEN octet_length(ch) = 4 THEN 2 ELSE 1 END;
                                EXIT WHEN acc_utf16 + ch_utf16 > max_utf16;
                                acc_utf16 := acc_utf16 + ch_utf16;
                                truncated_base := truncated_base || ch;
                                idx := idx + 1;
                            END LOOP;

                            candidate := rtrim(truncated_base) || suffix;
                            EXIT WHEN NOT EXISTS (
                                SELECT 1 FROM public.roles r
                                WHERE r.tenant_id = rec.tenant_id
                                  AND r.id <> rec.id
                                  AND lower(btrim(r.name)) = lower(btrim(candidate))
                            );

                            suffix_num := suffix_num + 1;
                            suffix := ' (' || substr(replace(rec.id::text, '-', ''), 1, 8) || '-' || suffix_num || ')';
                        END LOOP;

                        UPDATE public.roles SET name = candidate WHERE id = rec.id;
                    END LOOP;
                END $$;

                CREATE UNIQUE INDEX IF NOT EXISTS ux_location_types_tenant_lower_code
                    ON public.location_types (tenant_id, lower(code));

                CREATE UNIQUE INDEX IF NOT EXISTS ux_roles_tenant_lower_name
                    ON public.roles (tenant_id, lower(btrim(name)));

                INSERT INTO public.location_types (id, tenant_id, code, name, maintains_cash_balance, holds_inventory, is_built_in, is_active, created_at)
                SELECT gen_random_uuid(), t.id, v.code, v.name, v.maintains_cash, v.holds_inv, true, true, now()
                FROM public.tenants t
                CROSS JOIN (VALUES
                    ('Shop', 'Retail Shop', true, true),
                    ('Godown', 'Godown / Central Warehouse', false, true),
                    ('HomeStorage', 'Home Storage', false, true)
                ) AS v(code, name, maintains_cash, holds_inv)
                ON CONFLICT (tenant_id, code) DO NOTHING;

                UPDATE public.branches b
                SET location_type_id = lt.id
                FROM public.location_types lt
                WHERE lt.tenant_id = b.tenant_id
                  AND lt.code = b.location_type
                  AND b.location_type_id IS NULL;

                ALTER TABLE public.location_types ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.location_types FORCE ROW LEVEL SECURITY;

                CREATE POLICY tenant_isolation_policy ON public.location_types
                USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

                ALTER TABLE public.approval_requests ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.approval_requests FORCE ROW LEVEL SECURITY;

                CREATE POLICY tenant_branch_isolation_policy ON public.approval_requests
                USING (
                    tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid
                    AND (
                        COALESCE(branch_id, '00000000-0000-0000-0000-000000000000'::uuid) = '00000000-0000-0000-0000-000000000000'::uuid
                        OR COALESCE(NULLIF(current_setting('app.all_branches', true), ''), 'false') = 'true'
                        OR branch_id = ANY (string_to_array(NULLIF(current_setting('app.branch_ids', true), ''), ',')::uuid[])
                    )
                )
                WITH CHECK (
                    tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid
                );

                CREATE OR REPLACE FUNCTION public.delete_tenant_data_for_restore(p_tenant_id uuid)
                RETURNS void
                LANGUAGE plpgsql
                SECURITY DEFINER
                AS $$
                BEGIN
                    IF session_user = 'storeos_app'
                       AND NULLIF(current_setting('app.tenant_id', true), '')::uuid IS DISTINCT FROM p_tenant_id THEN
                        RAISE EXCEPTION 'Tenant mismatch for delete_tenant_data_for_restore' USING ERRCODE = '42501';
                    END IF;
                    DELETE FROM public.customer_payments WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.sale_items WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.customer_ledger_entries WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.inventory_movements WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.inventory_transfers WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.inventory_imeis WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.sales WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.customers WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.supplier_return_items WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.supplier_returns WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.supplier_ledger_entries WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.supplier_transactions WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.purchases WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.import_batches WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.suppliers WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.liability_payments WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.liabilities WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.expenses WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.branch_inventory WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.products WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.approval_requests WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.invoice_sequences WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.refresh_tokens WHERE user_id IN (SELECT id FROM public.users WHERE tenant_id = p_tenant_id);
                    DELETE FROM public.user_role_assignments WHERE user_id IN (SELECT id FROM public.users WHERE tenant_id = p_tenant_id);
                    DELETE FROM public.user_branches WHERE user_id IN (SELECT id FROM public.users WHERE tenant_id = p_tenant_id);
                    DELETE FROM public.role_permissions WHERE role_id IN (SELECT id FROM public.roles WHERE tenant_id = p_tenant_id);
                    DELETE FROM public.roles WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.users WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.settings WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.branches WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.location_types WHERE tenant_id = p_tenant_id;
                END;
                $$;

                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'storeos_app') THEN
                        GRANT SELECT, INSERT, UPDATE, DELETE ON public.location_types TO storeos_app;
                        GRANT SELECT, INSERT, UPDATE, DELETE ON public.approval_requests TO storeos_app;
                        GRANT EXECUTE ON FUNCTION public.delete_tenant_data_for_restore(uuid) TO storeos_app;
                    END IF;
                END $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP POLICY IF EXISTS tenant_branch_isolation_policy ON public.approval_requests;
                DROP POLICY IF EXISTS tenant_isolation_policy ON public.location_types;
                DROP INDEX IF EXISTS public.ux_location_types_tenant_lower_code;
                DROP INDEX IF EXISTS public.ux_roles_tenant_lower_name;

                CREATE OR REPLACE FUNCTION public.delete_tenant_data_for_restore(p_tenant_id uuid)
                RETURNS void
                LANGUAGE plpgsql
                SECURITY DEFINER
                AS $$
                BEGIN
                    IF session_user = 'storeos_app'
                       AND NULLIF(current_setting('app.tenant_id', true), '')::uuid IS DISTINCT FROM p_tenant_id THEN
                        RAISE EXCEPTION 'Tenant mismatch for delete_tenant_data_for_restore' USING ERRCODE = '42501';
                    END IF;
                    DELETE FROM public.customer_payments WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.sale_items WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.customer_ledger_entries WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.sales WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.customers WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.supplier_return_items WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.supplier_returns WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.supplier_ledger_entries WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.supplier_transactions WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.suppliers WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.liability_payments WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.liabilities WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.expenses WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.inventory_movements WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.inventory_imeis WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.purchases WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.branch_inventory WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.products WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.refresh_tokens WHERE user_id IN (SELECT id FROM public.users WHERE tenant_id = p_tenant_id);
                    DELETE FROM public.user_role_assignments WHERE user_id IN (SELECT id FROM public.users WHERE tenant_id = p_tenant_id);
                    DELETE FROM public.user_branches WHERE user_id IN (SELECT id FROM public.users WHERE tenant_id = p_tenant_id);
                    DELETE FROM public.role_permissions WHERE role_id IN (SELECT id FROM public.roles WHERE tenant_id = p_tenant_id);
                    DELETE FROM public.roles WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.users WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.settings WHERE tenant_id = p_tenant_id;
                    DELETE FROM public.branches WHERE tenant_id = p_tenant_id;
                END;
                $$;

                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'storeos_app') THEN
                        GRANT EXECUTE ON FUNCTION public.delete_tenant_data_for_restore(uuid) TO storeos_app;
                    END IF;
                END $$;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_branches_location_types_location_type_id",
                schema: "public",
                table: "branches");

            migrationBuilder.DropTable(
                name: "approval_requests",
                schema: "public");

            migrationBuilder.DropTable(
                name: "location_types",
                schema: "public");

            migrationBuilder.DropIndex(
                name: "IX_branches_location_type_id",
                schema: "public",
                table: "branches");

            migrationBuilder.DropCheckConstraint(
                name: "ck_branches_location_type",
                schema: "public",
                table: "branches");

            migrationBuilder.DropColumn(
                name: "is_owner",
                schema: "public",
                table: "roles");

            migrationBuilder.DropColumn(
                name: "holds_inventory",
                schema: "public",
                table: "branches");

            migrationBuilder.DropColumn(
                name: "location_type",
                schema: "public",
                table: "branches");

            migrationBuilder.DropColumn(
                name: "location_type_id",
                schema: "public",
                table: "branches");

            migrationBuilder.DropColumn(
                name: "maintains_cash_balance",
                schema: "public",
                table: "branches");
        }
    }
}
