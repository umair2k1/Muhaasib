using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Muhaasib.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class _053_SaleDueDateAndPaymentReminders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "due_date",
                schema: "public",
                table: "sales",
                type: "date",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "payment_reminders",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: true),
                    sale_id = table.Column<Guid>(type: "uuid", nullable: true),
                    channel = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    amount_due_snapshot = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    due_date_snapshot = table.Column<DateOnly>(type: "date", nullable: true),
                    notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    sent_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    sent_date = table.Column<DateOnly>(type: "date", nullable: false),
                    device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    operation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    idempotency_key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payment_reminders", x => x.id);
                    table.CheckConstraint("ck_payment_reminders_amount_due", "amount_due_snapshot >= 0");
                    table.CheckConstraint("ck_payment_reminders_channel", "channel IN ('WHATSAPP', 'SMS')");
                    table.ForeignKey(
                        name: "FK_payment_reminders_branches_branch_id",
                        column: x => x.branch_id,
                        principalSchema: "public",
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_payment_reminders_customers_customer_id",
                        column: x => x.customer_id,
                        principalSchema: "public",
                        principalTable: "customers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_payment_reminders_sales_sale_id",
                        column: x => x.sale_id,
                        principalSchema: "public",
                        principalTable: "sales",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_payment_reminders_users_sent_by_user_id",
                        column: x => x.sent_by_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_sales_tenant_due_date",
                schema: "public",
                table: "sales",
                columns: new[] { "tenant_id", "due_date" },
                filter: "due_date IS NOT NULL AND status = 'Active' AND invoice_type = 'TaxInvoice'");

            migrationBuilder.CreateIndex(
                name: "IX_payment_reminders_branch_id",
                schema: "public",
                table: "payment_reminders",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "IX_payment_reminders_customer_id",
                schema: "public",
                table: "payment_reminders",
                column: "customer_id");

            migrationBuilder.CreateIndex(
                name: "IX_payment_reminders_sale_id",
                schema: "public",
                table: "payment_reminders",
                column: "sale_id");

            migrationBuilder.CreateIndex(
                name: "IX_payment_reminders_sent_by_user_id",
                schema: "public",
                table: "payment_reminders",
                column: "sent_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_payrem_customer_idem",
                schema: "public",
                table: "payment_reminders",
                columns: new[] { "tenant_id", "customer_id", "sent_by_user_id", "idempotency_key" },
                unique: true,
                filter: "idempotency_key IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_payrem_tenant_customer_sent_at",
                schema: "public",
                table: "payment_reminders",
                columns: new[] { "tenant_id", "customer_id", "sent_at" });

            migrationBuilder.CreateIndex(
                name: "ix_payrem_tenant_sale_sent_at",
                schema: "public",
                table: "payment_reminders",
                columns: new[] { "tenant_id", "sale_id", "sent_at" },
                filter: "sale_id IS NOT NULL");

            migrationBuilder.Sql(@"
                ALTER TABLE public.payment_reminders ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.payment_reminders FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation_policy ON public.payment_reminders USING (
                    tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid
                );

                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'storeos_app') THEN
                        GRANT SELECT, INSERT ON public.payment_reminders TO storeos_app;
                        REVOKE UPDATE, DELETE, TRUNCATE ON public.payment_reminders FROM storeos_app;
                    END IF;
                END $$;
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP POLICY IF EXISTS tenant_isolation_policy ON public.payment_reminders;");

            migrationBuilder.DropTable(
                name: "payment_reminders",
                schema: "public");

            migrationBuilder.DropIndex(
                name: "ix_sales_tenant_due_date",
                schema: "public",
                table: "sales");

            migrationBuilder.DropColumn(
                name: "due_date",
                schema: "public",
                table: "sales");
        }
    }
}
