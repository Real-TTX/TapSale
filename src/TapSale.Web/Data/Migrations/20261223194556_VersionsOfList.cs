using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TapSale.Data.Migrations
{
    /// <summary>A version belongs to its list and no longer goes with its product: a till without a network may have sold that already.</summary>
    public partial class VersionsOfList : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ListId",
                schema: "tapsale",
                table: "ProductVersion",
                type: "uuid",
                nullable: true);

            // the foreign key that goes below had every version keep its product, so each one finds its list
            migrationBuilder.Sql("""
                UPDATE tapsale."ProductVersion" AS v
                SET "ListId" = p."ListId"
                FROM tapsale."Product" AS p
                WHERE p."Id" = v."ProductId";
                """);

            migrationBuilder.AlterColumn<Guid>(
                name: "ListId",
                schema: "tapsale",
                table: "ProductVersion",
                type: "uuid",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.DropForeignKey(
                name: "FK_ProductVersion_Product_ProductId",
                schema: "tapsale",
                table: "ProductVersion");

            migrationBuilder.CreateIndex(
                name: "IX_ProductVersion_ListId",
                schema: "tapsale",
                table: "ProductVersion",
                column: "ListId");

            migrationBuilder.AddForeignKey(
                name: "FK_ProductVersion_SaleList_ListId",
                schema: "tapsale",
                table: "ProductVersion",
                column: "ListId",
                principalSchema: "tapsale",
                principalTable: "SaleList",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // before, a version could not be without its product
            migrationBuilder.Sql("""
                DELETE FROM tapsale."ProductVersion" AS v
                WHERE NOT EXISTS (SELECT 1 FROM tapsale."Product" AS p WHERE p."Id" = v."ProductId");
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_ProductVersion_SaleList_ListId",
                schema: "tapsale",
                table: "ProductVersion");

            migrationBuilder.DropIndex(
                name: "IX_ProductVersion_ListId",
                schema: "tapsale",
                table: "ProductVersion");

            migrationBuilder.DropColumn(
                name: "ListId",
                schema: "tapsale",
                table: "ProductVersion");

            migrationBuilder.AddForeignKey(
                name: "FK_ProductVersion_Product_ProductId",
                schema: "tapsale",
                table: "ProductVersion",
                column: "ProductId",
                principalSchema: "tapsale",
                principalTable: "Product",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
