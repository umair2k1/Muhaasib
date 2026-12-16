using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Muhaasib.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class _039_PaymentIdempotencyKey : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "idempotency_key",
                schema: "public",
                table: "customer_payments",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_custpay_sale_idem",
                schema: "public",
                table: "customer_payments",
                columns: new[] { "tenant_id", "sale_id", "received_by", "idempotency_key" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_custpay_sale_idem",
                schema: "public",
                table: "customer_payments");

            migrationBuilder.DropColumn(
                name: "idempotency_key",
                schema: "public",
                table: "customer_payments");
        }
    }
}
