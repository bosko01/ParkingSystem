using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bank.API.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialBankDatabase : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "bank");

            migrationBuilder.CreateTable(
                name: "BankAccounts",
                schema: "bank",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AvailableBalanceMinor = table.Column<long>(type: "bigint", nullable: false),
                    ReservedBalanceMinor = table.Column<long>(type: "bigint", nullable: false),
                    Currency = table.Column<string>(type: "varchar(3)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BankAccounts", x => x.Id);
                    table.CheckConstraint("CK_BankAccounts_AvailableBalance_NonNegative", "[AvailableBalanceMinor] >= 0");
                    table.CheckConstraint("CK_BankAccounts_Currency", "[Currency] LIKE '[A-Z][A-Z][A-Z]'");
                    table.CheckConstraint("CK_BankAccounts_ReservedBalance_NonNegative", "[ReservedBalanceMinor] >= 0");
                });

            migrationBuilder.CreateTable(
                name: "BankCards",
                schema: "bank",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BankAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CardToken = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    ExpiryMonth = table.Column<int>(type: "int", nullable: false),
                    ExpiryYear = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BankCards", x => x.Id);
                    table.CheckConstraint("CK_BankCards_ExpiryMonth", "[ExpiryMonth] BETWEEN 1 AND 12");
                    table.CheckConstraint("CK_BankCards_ExpiryYear", "[ExpiryYear] >= 2000");
                    table.CheckConstraint("CK_BankCards_Status", "[Status] IN (1, 2, 3)");
                    table.ForeignKey(
                        name: "FK_BankCards_BankAccounts_BankAccountId",
                        column: x => x.BankAccountId,
                        principalSchema: "bank",
                        principalTable: "BankAccounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "BankPayments",
                schema: "bank",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PspTransactionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BankAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    BankCardId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    AmountMinor = table.Column<long>(type: "bigint", nullable: false),
                    Currency = table.Column<string>(type: "varchar(3)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    Status = table.Column<int>(type: "int", nullable: false),
                    DeclineReason = table.Column<int>(type: "int", nullable: true),
                    RequestFingerprint = table.Column<string>(type: "char(64)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    ProcessedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BankPayments", x => x.Id);
                    table.CheckConstraint("CK_BankPayments_AccountCardPair", "([BankAccountId] IS NULL AND [BankCardId] IS NULL) OR ([BankAccountId] IS NOT NULL AND [BankCardId] IS NOT NULL)");
                    table.CheckConstraint("CK_BankPayments_Amount_Positive", "[AmountMinor] > 0");
                    table.CheckConstraint("CK_BankPayments_Currency", "[Currency] LIKE '[A-Z][A-Z][A-Z]'");
                    table.CheckConstraint("CK_BankPayments_DeclineReason", "[DeclineReason] IS NULL OR [DeclineReason] IN (1, 2, 3, 4, 5)");
                    table.CheckConstraint("CK_BankPayments_ProcessedAfterCreated", "[ProcessedAtUtc] >= [CreatedAtUtc]");
                    table.CheckConstraint("CK_BankPayments_Status", "[Status] IN (1, 2)");
                    table.CheckConstraint("CK_BankPayments_Status_DeclineReason", "([Status] = 1 AND [DeclineReason] IS NULL) OR ([Status] = 2 AND [DeclineReason] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_BankPayments_BankAccounts_BankAccountId",
                        column: x => x.BankAccountId,
                        principalSchema: "bank",
                        principalTable: "BankAccounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BankPayments_BankCards_BankCardId",
                        column: x => x.BankCardId,
                        principalSchema: "bank",
                        principalTable: "BankCards",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                schema: "bank",
                table: "BankAccounts",
                columns: new[] { "Id", "AvailableBalanceMinor", "Currency", "ReservedBalanceMinor" },
                values: new object[] { new Guid("a1000000-0000-4000-8000-000000000001"), 250000L, "RSD", 0L });

            migrationBuilder.InsertData(
                schema: "bank",
                table: "BankCards",
                columns: new[] { "Id", "BankAccountId", "CardToken", "ExpiryMonth", "ExpiryYear", "Status" },
                values: new object[] { new Guid("a1000000-0000-4000-8000-000000000002"), new Guid("a1000000-0000-4000-8000-000000000001"), new Guid("a1000000-0000-4000-8000-000000000003"), 12, 2099, 1 });

            migrationBuilder.CreateIndex(
                name: "IX_BankCards_BankAccountId",
                schema: "bank",
                table: "BankCards",
                column: "BankAccountId");

            migrationBuilder.CreateIndex(
                name: "UX_BankCards_CardToken",
                schema: "bank",
                table: "BankCards",
                column: "CardToken",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BankPayments_BankAccountId",
                schema: "bank",
                table: "BankPayments",
                column: "BankAccountId");

            migrationBuilder.CreateIndex(
                name: "IX_BankPayments_BankCardId",
                schema: "bank",
                table: "BankPayments",
                column: "BankCardId");

            migrationBuilder.CreateIndex(
                name: "UX_BankPayments_PspTransactionId",
                schema: "bank",
                table: "BankPayments",
                column: "PspTransactionId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BankPayments",
                schema: "bank");

            migrationBuilder.DropTable(
                name: "BankCards",
                schema: "bank");

            migrationBuilder.DropTable(
                name: "BankAccounts",
                schema: "bank");
        }
    }
}
