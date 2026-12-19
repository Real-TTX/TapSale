using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace TapSale.Data.Migrations
{
    /// <inheritdoc />
    public partial class SecurityDevice : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsFiscal",
                schema: "tapsale",
                table: "SaleList",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "Stamp",
                schema: "tapsale",
                table: "Sale",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "FiscalBusiness",
                schema: "tapsale",
                columns: table => new
                {
                    OwnerId = table.Column<long>(type: "bigint", nullable: false),
                    Name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    Street = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    PostalCode = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    City = table.Column<string>(type: "character varying(62)", maxLength: 62, nullable: false),
                    TaxNumber = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    VatId = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: true),
                    ExemptNote = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    ApiKey = table.Column<string>(type: "text", nullable: true),
                    ApiSecret = table.Column<string>(type: "text", nullable: true),
                    IsTest = table.Column<bool>(type: "boolean", nullable: false),
                    DeviceId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FiscalBusiness", x => x.OwnerId);
                    table.ForeignKey(
                        name: "FK_FiscalBusiness_Person_OwnerId",
                        column: x => x.OwnerId,
                        principalSchema: "tapsale",
                        principalTable: "Person",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "FiscalDevice",
                schema: "tapsale",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerId = table.Column<long>(type: "bigint", nullable: false),
                    State = table.Column<int>(type: "integer", nullable: false),
                    IsTest = table.Column<bool>(type: "boolean", nullable: false),
                    Serial = table.Column<string>(type: "text", nullable: false),
                    PublicKey = table.Column<string>(type: "text", nullable: false),
                    Certificate = table.Column<string>(type: "text", nullable: false),
                    Algorithm = table.Column<string>(type: "text", nullable: false),
                    TimeFormat = table.Column<string>(type: "text", nullable: false),
                    Encoding = table.Column<string>(type: "text", nullable: false),
                    CertificationId = table.Column<string>(type: "text", nullable: true),
                    AdminPuk = table.Column<string>(type: "text", nullable: true),
                    AdminPin = table.Column<string>(type: "text", nullable: true),
                    ReadyAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    RetiredAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FiscalDevice", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FiscalDevice_FiscalBusiness_OwnerId",
                        column: x => x.OwnerId,
                        principalSchema: "tapsale",
                        principalTable: "FiscalBusiness",
                        principalColumn: "OwnerId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "FiscalOutage",
                schema: "tapsale",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    DeviceId = table.Column<Guid>(type: "uuid", nullable: false),
                    From = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    To = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Reason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FiscalOutage", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FiscalOutage_FiscalDevice_DeviceId",
                        column: x => x.DeviceId,
                        principalSchema: "tapsale",
                        principalTable: "FiscalDevice",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "FiscalTill",
                schema: "tapsale",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    DeviceId = table.Column<Guid>(type: "uuid", nullable: false),
                    AppId = table.Column<Guid>(type: "uuid", nullable: false),
                    Serial = table.Column<string>(type: "character varying(70)", maxLength: 70, nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    RegisteredAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastReceipt = table.Column<long>(type: "bigint", nullable: false),
                    LastClosing = table.Column<int>(type: "integer", nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FiscalTill", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FiscalTill_FiscalDevice_DeviceId",
                        column: x => x.DeviceId,
                        principalSchema: "tapsale",
                        principalTable: "FiscalDevice",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "FiscalClosing",
                schema: "tapsale",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TillId = table.Column<Guid>(type: "uuid", nullable: false),
                    Number = table.Column<int>(type: "integer", nullable: false),
                    ClosedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Master = table.Column<string>(type: "text", nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FiscalClosing", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FiscalClosing_FiscalTill_TillId",
                        column: x => x.TillId,
                        principalSchema: "tapsale",
                        principalTable: "FiscalTill",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "FiscalRecord",
                schema: "tapsale",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TillId = table.Column<Guid>(type: "uuid", nullable: false),
                    SaleId = table.Column<Guid>(type: "uuid", nullable: true),
                    ListId = table.Column<Guid>(type: "uuid", nullable: true),
                    ListName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    State = table.Column<int>(type: "integer", nullable: false),
                    Number = table.Column<long>(type: "bigint", nullable: true),
                    StartedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    EndedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    SellerId = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    SellerName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    TotalCents = table.Column<long>(type: "bigint", nullable: false),
                    Lines = table.Column<string>(type: "text", nullable: false),
                    OriginalSaleId = table.Column<Guid>(type: "uuid", nullable: true),
                    IsPending = table.Column<bool>(type: "boolean", nullable: false),
                    ProcessData = table.Column<string>(type: "text", nullable: true),
                    Transaction = table.Column<long>(type: "bigint", nullable: true),
                    Counter = table.Column<long>(type: "bigint", nullable: true),
                    Start = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    End = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Signature = table.Column<string>(type: "text", nullable: true),
                    Code = table.Column<string>(type: "text", nullable: true),
                    Error = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ClosingId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FiscalRecord", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FiscalRecord_FiscalClosing_ClosingId",
                        column: x => x.ClosingId,
                        principalSchema: "tapsale",
                        principalTable: "FiscalClosing",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_FiscalRecord_FiscalTill_TillId",
                        column: x => x.TillId,
                        principalSchema: "tapsale",
                        principalTable: "FiscalTill",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_FiscalClosing_TillId_Number",
                schema: "tapsale",
                table: "FiscalClosing",
                columns: new[] { "TillId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FiscalDevice_OwnerId",
                schema: "tapsale",
                table: "FiscalDevice",
                column: "OwnerId");

            migrationBuilder.CreateIndex(
                name: "IX_FiscalOutage_DeviceId_From",
                schema: "tapsale",
                table: "FiscalOutage",
                columns: new[] { "DeviceId", "From" });

            migrationBuilder.CreateIndex(
                name: "IX_FiscalRecord_ClosingId",
                schema: "tapsale",
                table: "FiscalRecord",
                column: "ClosingId");

            migrationBuilder.CreateIndex(
                name: "IX_FiscalRecord_SaleId",
                schema: "tapsale",
                table: "FiscalRecord",
                column: "SaleId");

            migrationBuilder.CreateIndex(
                name: "IX_FiscalRecord_State",
                schema: "tapsale",
                table: "FiscalRecord",
                column: "State",
                filter: "\"State\" <> 1");

            migrationBuilder.CreateIndex(
                name: "IX_FiscalRecord_TillId_Number",
                schema: "tapsale",
                table: "FiscalRecord",
                columns: new[] { "TillId", "Number" },
                unique: true,
                filter: "\"Number\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_FiscalTill_DeviceId_AppId",
                schema: "tapsale",
                table: "FiscalTill",
                columns: new[] { "DeviceId", "AppId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FiscalTill_Serial",
                schema: "tapsale",
                table: "FiscalTill",
                column: "Serial",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "FiscalOutage",
                schema: "tapsale");

            migrationBuilder.DropTable(
                name: "FiscalRecord",
                schema: "tapsale");

            migrationBuilder.DropTable(
                name: "FiscalClosing",
                schema: "tapsale");

            migrationBuilder.DropTable(
                name: "FiscalTill",
                schema: "tapsale");

            migrationBuilder.DropTable(
                name: "FiscalDevice",
                schema: "tapsale");

            migrationBuilder.DropTable(
                name: "FiscalBusiness",
                schema: "tapsale");

            migrationBuilder.DropColumn(
                name: "IsFiscal",
                schema: "tapsale",
                table: "SaleList");

            migrationBuilder.DropColumn(
                name: "Stamp",
                schema: "tapsale",
                table: "Sale");
        }
    }
}
