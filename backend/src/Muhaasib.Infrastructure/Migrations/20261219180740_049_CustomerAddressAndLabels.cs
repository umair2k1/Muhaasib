using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Muhaasib.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class _049_CustomerAddressAndLabels : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "address",
                schema: "public",
                table: "customers",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "labels",
                schema: "public",
                table: "customers",
                type: "jsonb",
                nullable: false,
                defaultValueSql: "'[]'::jsonb");

            migrationBuilder.AddCheckConstraint(
                name: "ck_customers_labels_is_array",
                schema: "public",
                table: "customers",
                sql: "jsonb_typeof(labels) = 'array'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_customers_labels_is_array",
                schema: "public",
                table: "customers");

            migrationBuilder.DropColumn(
                name: "address",
                schema: "public",
                table: "customers");

            migrationBuilder.DropColumn(
                name: "labels",
                schema: "public",
                table: "customers");
        }
    }
}
