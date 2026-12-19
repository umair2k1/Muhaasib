using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Muhaasib.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class _052_CreditLimitBreachModes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "credit_limit_approval_request_id",
                schema: "public",
                table: "sales",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "credit_limit_breach_mode",
                schema: "public",
                table: "customers",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_sales_tenant_credit_limit_approval",
                schema: "public",
                table: "sales",
                columns: new[] { "tenant_id", "credit_limit_approval_request_id" },
                unique: true,
                filter: "credit_limit_approval_request_id IS NOT NULL AND status <> 'Voided'");

            migrationBuilder.AddCheckConstraint(
                name: "ck_customers_credit_limit_breach_mode",
                schema: "public",
                table: "customers",
                sql: "credit_limit_breach_mode IS NULL OR credit_limit_breach_mode IN ('WARN_ONLY', 'REQUIRE_OWNER_APPROVAL', 'HARD_BLOCK')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_sales_tenant_credit_limit_approval",
                schema: "public",
                table: "sales");

            migrationBuilder.DropCheckConstraint(
                name: "ck_customers_credit_limit_breach_mode",
                schema: "public",
                table: "customers");

            migrationBuilder.DropColumn(
                name: "credit_limit_approval_request_id",
                schema: "public",
                table: "sales");

            migrationBuilder.DropColumn(
                name: "credit_limit_breach_mode",
                schema: "public",
                table: "customers");
        }
    }
}
