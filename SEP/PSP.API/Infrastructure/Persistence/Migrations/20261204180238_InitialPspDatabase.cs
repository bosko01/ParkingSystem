using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PSP.API.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialPspDatabase : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "psp");

            migrationBuilder.CreateTable(
                name: "Merchants",
                schema: "psp",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DisplayName = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Merchants", x => x.Id);
                    table.CheckConstraint("CK_Merchants_DisplayName_NotBlank", "LEN(LTRIM(RTRIM([DisplayName]))) > 0");
                });

            migrationBuilder.CreateTable(
                name: "PspPayments",
                schema: "psp",
                columns: table => new
                {
                    PspTransactionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MerchantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MerchantOrderId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    AmountMinor = table.Column<long>(type: "bigint", nullable: false),
                    Currency = table.Column<string>(type: "varchar(3)", maxLength: 3, nullable: false, collation: "Latin1_General_100_BIN2"),
                    MerchantTimestampUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    PaymentExpiresAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    RequestFingerprint = table.Column<string>(type: "char(64)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    CheckoutTokenHash = table.Column<string>(type: "char(64)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    SuccessUrl = table.Column<string>(type: "nvarchar(2048)", maxLength: 2048, nullable: false),
                    FailedUrl = table.Column<string>(type: "nvarchar(2048)", maxLength: 2048, nullable: false),
                    ErrorUrl = table.Column<string>(type: "nvarchar(2048)", maxLength: 2048, nullable: false),
                    BankPaymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    BankPaymentUrl = table.Column<string>(type: "nvarchar(2048)", maxLength: 2048, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PspPayments", x => x.PspTransactionId);
                    table.CheckConstraint("CK_PspPayments_Amount_Positive", "[AmountMinor] > 0");
                    table.CheckConstraint("CK_PspPayments_Currency_Uppercase", "LEN([Currency]) = 3 AND [Currency] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^A-Z]%' ");
                    table.CheckConstraint("CK_PspPayments_Expiry_AfterCreated", "[PaymentExpiresAtUtc] > [CreatedAtUtc]");
                    table.CheckConstraint("CK_PspPayments_HashFormats", "LEN([RequestFingerprint]) = 64 AND LEN([CheckoutTokenHash]) = 64");
                    table.CheckConstraint("CK_PspPayments_Status", "[Status] IN (1, 2)");
                    table.ForeignKey(
                        name: "FK_PspPayments_Merchants_MerchantId",
                        column: x => x.MerchantId,
                        principalSchema: "psp",
                        principalTable: "Merchants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                schema: "psp",
                table: "Merchants",
                columns: new[] { "Id", "DisplayName", "IsActive" },
                values: new object[] { new Guid("a1000000-0000-4000-8000-000000000001"), "ParkingSystem Development", true });

            migrationBuilder.CreateIndex(
                name: "IX_PspPayments_MerchantId",
                schema: "psp",
                table: "PspPayments",
                column: "MerchantId");

            migrationBuilder.CreateIndex(
                name: "UX_PspPayments_CheckoutTokenHash",
                schema: "psp",
                table: "PspPayments",
                column: "CheckoutTokenHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_PspPayments_MerchantId_MerchantOrderId",
                schema: "psp",
                table: "PspPayments",
                columns: new[] { "MerchantId", "MerchantOrderId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PspPayments",
                schema: "psp");

            migrationBuilder.DropTable(
                name: "Merchants",
                schema: "psp");
        }
    }
}
