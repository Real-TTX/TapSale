using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TapSale.Data.Migrations
{
    /// <inheritdoc />
    public partial class TaxBarcodeReceipt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ReceiptFooter",
                schema: "tapsale",
                table: "SaleList",
                type: "character varying(400)",
                maxLength: 400,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReceiptHeader",
                schema: "tapsale",
                table: "SaleList",
                type: "character varying(400)",
                maxLength: 400,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TaxRate",
                schema: "tapsale",
                table: "SaleLine",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TaxRate",
                schema: "tapsale",
                table: "ProductVersion",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Barcode",
                schema: "tapsale",
                table: "Product",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TaxRate",
                schema: "tapsale",
                table: "Product",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ReceiptFooter",
                schema: "tapsale",
                table: "SaleList");

            migrationBuilder.DropColumn(
                name: "ReceiptHeader",
                schema: "tapsale",
                table: "SaleList");

            migrationBuilder.DropColumn(
                name: "TaxRate",
                schema: "tapsale",
                table: "SaleLine");

            migrationBuilder.DropColumn(
                name: "TaxRate",
                schema: "tapsale",
                table: "ProductVersion");

            migrationBuilder.DropColumn(
                name: "Barcode",
                schema: "tapsale",
                table: "Product");

            migrationBuilder.DropColumn(
                name: "TaxRate",
                schema: "tapsale",
                table: "Product");
        }
    }
}
