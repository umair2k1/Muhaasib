using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Muhaasib.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class _055_CreditPurchasesAndExpenseCategories : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "payment_account_id",
                schema: "public",
                table: "supplier_transactions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "amount_paid",
                schema: "public",
                table: "purchases",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "outstanding_amount",
                schema: "public",
                table: "purchases",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<Guid>(
                name: "payment_account_id",
                schema: "public",
                table: "purchases",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "payment_mode",
                schema: "public",
                table: "purchases",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "Credit");

            migrationBuilder.AddColumn<decimal>(
                name: "total_amount",
                schema: "public",
                table: "purchases",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<Guid>(
                name: "category_id",
                schema: "public",
                table: "expenses",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "payment_account_id",
                schema: "public",
                table: "expenses",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "payment_mode",
                schema: "public",
                table: "expenses",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "Cash");

            migrationBuilder.CreateTable(
                name: "expense_categories",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_expense_categories", x => x.id);
                    table.CheckConstraint("ck_expense_categories_name", "char_length(btrim(name)) > 0");
                    table.ForeignKey(
                        name: "FK_expense_categories_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "public",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.Sql(@"
                UPDATE public.purchases
                SET total_amount = GREATEST(0, total_landed_cost),
                    amount_paid = 0,
                    outstanding_amount = GREATEST(0, total_landed_cost),
                    payment_mode = 'Credit';
            ");

            migrationBuilder.AddCheckConstraint(
                name: "ck_purchases_payment_amounts",
                schema: "public",
                table: "purchases",
                sql: "total_amount >= 0 AND amount_paid >= 0 AND outstanding_amount >= 0 AND amount_paid <= total_amount AND outstanding_amount = total_amount - amount_paid");

            migrationBuilder.AddCheckConstraint(
                name: "ck_purchases_payment_mode",
                schema: "public",
                table: "purchases",
                sql: "payment_mode IN ('Cash', 'UPI', 'BankTransfer', 'Cheque', 'Credit')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_purchases_payment_mode_consistency",
                schema: "public",
                table: "purchases",
                sql: "(amount_paid = 0 AND payment_mode = 'Credit') OR (amount_paid > 0 AND payment_mode <> 'Credit')");

            migrationBuilder.CreateIndex(
                name: "IX_expenses_category_id",
                schema: "public",
                table: "expenses",
                column: "category_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_expenses_payment_mode",
                schema: "public",
                table: "expenses",
                sql: "payment_mode IN ('Cash', 'UPI', 'BankTransfer', 'Cheque')");

            migrationBuilder.CreateIndex(
                name: "ix_expense_categories_tenant_name",
                schema: "public",
                table: "expense_categories",
                columns: new[] { "tenant_id", "name" });

            migrationBuilder.AddForeignKey(
                name: "FK_expenses_expense_categories_category_id",
                schema: "public",
                table: "expenses",
                column: "category_id",
                principalSchema: "public",
                principalTable: "expense_categories",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.Sql(@"
                CREATE UNIQUE INDEX IF NOT EXISTS ux_expense_categories_tenant_name
                    ON public.expense_categories (tenant_id, lower(btrim(name)));

                -- Seed default owner-configurable categories for all existing tenants.
                INSERT INTO public.expense_categories (id, tenant_id, name, is_active, created_at, updated_at)
                SELECT
                    gen_random_uuid(),
                    t.id,
                    d.name,
                    true,
                    now(),
                    now()
                FROM public.tenants t
                CROSS JOIN (VALUES ('Rent'), ('Utilities'), ('Salaries'), ('Miscellaneous')) AS d(name)
                WHERE NOT EXISTS (
                    SELECT 1 FROM public.expense_categories ec
                    WHERE ec.tenant_id = t.id
                      AND lower(btrim(ec.name)) = lower(btrim(d.name))
                );

                -- Backfill any distinct custom categories already used in historical expenses,
                -- truncating by UTF-16 code units (4-byte UTF-8 chars count as 2) to match MaxNameLength=100.
                DO $$
                DECLARE
                    rec record;
                    v_clean text;
                    v_units int;
                    v_pos int;
                    v_ch text;
                    v_code int;
                    v_add int;
                    v_out text;
                BEGIN
                    FOR rec IN
                        SELECT DISTINCT tenant_id, btrim(category) AS raw_name
                        FROM public.expenses
                        WHERE btrim(category) <> ''
                    LOOP
                        v_clean := regexp_replace(rec.raw_name, '[[:cntrl:]]', '', 'g');
                        v_clean := btrim(v_clean);
                        IF v_clean = '' THEN
                            CONTINUE;
                        END IF;

                        v_units := 0;
                        v_out := '';
                        FOR v_pos IN 1..char_length(v_clean) LOOP
                            v_ch := substr(v_clean, v_pos, 1);
                            v_code := ascii(v_ch);
                            v_add := CASE WHEN v_code > 65535 THEN 2 ELSE 1 END;
                            EXIT WHEN v_units + v_add > 100;
                            v_out := v_out || v_ch;
                            v_units := v_units + v_add;
                        END LOOP;
                        v_out := btrim(v_out);
                        IF v_out = '' THEN
                            CONTINUE;
                        END IF;

                        INSERT INTO public.expense_categories (id, tenant_id, name, is_active, created_at, updated_at)
                        VALUES (gen_random_uuid(), rec.tenant_id, v_out, true, now(), now())
                        ON CONFLICT (tenant_id, lower(btrim(name))) DO NOTHING;
                    END LOOP;
                END $$;

                -- Link existing expenses to their matching category row (matching the same UTF-16-safe key).
                DO $$
                DECLARE
                    rec record;
                    v_clean text;
                    v_units int;
                    v_pos int;
                    v_ch text;
                    v_add int;
                    v_out text;
                BEGIN
                    FOR rec IN
                        SELECT id, tenant_id, btrim(category) AS raw_name
                        FROM public.expenses
                        WHERE category_id IS NULL AND btrim(category) <> ''
                    LOOP
                        v_clean := btrim(regexp_replace(rec.raw_name, '[[:cntrl:]]', '', 'g'));
                        IF v_clean = '' THEN
                            CONTINUE;
                        END IF;

                        v_units := 0;
                        v_out := '';
                        FOR v_pos IN 1..char_length(v_clean) LOOP
                            v_ch := substr(v_clean, v_pos, 1);
                            v_add := CASE WHEN ascii(v_ch) > 65535 THEN 2 ELSE 1 END;
                            EXIT WHEN v_units + v_add > 100;
                            v_out := v_out || v_ch;
                            v_units := v_units + v_add;
                        END LOOP;
                        v_out := btrim(v_out);

                        UPDATE public.expenses e
                        SET category_id = ec.id
                        FROM public.expense_categories ec
                        WHERE e.id = rec.id
                          AND ec.tenant_id = rec.tenant_id
                          AND lower(btrim(ec.name)) = lower(v_out);
                    END LOOP;
                END $$;

                ALTER TABLE public.expense_categories ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.expense_categories FORCE ROW LEVEL SECURITY;

                CREATE POLICY tenant_isolation_policy ON public.expense_categories
                    USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'storeos_app') THEN
                        GRANT SELECT, INSERT, UPDATE, DELETE ON public.expense_categories TO storeos_app;
                    END IF;
                END $$;
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_expenses_expense_categories_category_id",
                schema: "public",
                table: "expenses");

            migrationBuilder.Sql(@"
                DROP POLICY IF EXISTS tenant_isolation_policy ON public.expense_categories;
                DROP INDEX IF EXISTS public.ux_expense_categories_tenant_name;
            ");

            migrationBuilder.DropTable(
                name: "expense_categories",
                schema: "public");

            migrationBuilder.DropCheckConstraint(
                name: "ck_purchases_payment_amounts",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropCheckConstraint(
                name: "ck_purchases_payment_mode",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropCheckConstraint(
                name: "ck_purchases_payment_mode_consistency",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropIndex(
                name: "IX_expenses_category_id",
                schema: "public",
                table: "expenses");

            migrationBuilder.DropCheckConstraint(
                name: "ck_expenses_payment_mode",
                schema: "public",
                table: "expenses");

            migrationBuilder.DropColumn(
                name: "payment_account_id",
                schema: "public",
                table: "supplier_transactions");

            migrationBuilder.DropColumn(
                name: "amount_paid",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropColumn(
                name: "outstanding_amount",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropColumn(
                name: "payment_account_id",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropColumn(
                name: "payment_mode",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropColumn(
                name: "total_amount",
                schema: "public",
                table: "purchases");

            migrationBuilder.DropColumn(
                name: "category_id",
                schema: "public",
                table: "expenses");

            migrationBuilder.DropColumn(
                name: "payment_account_id",
                schema: "public",
                table: "expenses");

            migrationBuilder.DropColumn(
                name: "payment_mode",
                schema: "public",
                table: "expenses");
        }
    }
}
