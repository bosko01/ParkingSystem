using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PSP.API.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddBankPaymentIntegration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_PspPayments_Status",
                schema: "psp",
                table: "PspPayments");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "AcquirerTimestampUtc",
                schema: "psp",
                table: "PspPayments",
                type: "datetimeoffset(7)",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "BankFormExpiresAtUtc",
                schema: "psp",
                table: "PspPayments",
                type: "datetimeoffset(7)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "BankInitializationStatus",
                schema: "psp",
                table: "PspPayments",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "BankPspTimestampUtc",
                schema: "psp",
                table: "PspPayments",
                type: "datetimeoffset(7)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BankStan",
                schema: "psp",
                table: "PspPayments",
                type: "varchar(12)",
                maxLength: 12,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "GlobalTransactionId",
                schema: "psp",
                table: "PspPayments",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LastBankPaymentStatus",
                schema: "psp",
                table: "PspPayments",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "RowVersion",
                schema: "psp",
                table: "PspPayments",
                type: "rowversion",
                rowVersion: true,
                nullable: false,
                defaultValue: new byte[0]);

            migrationBuilder.AddCheckConstraint(
                name: "CK_PspPayments_BankInitializationData",
                schema: "psp",
                table: "PspPayments",
                sql: "([BankInitializationStatus] = 0 AND [BankStan] IS NULL AND [BankPspTimestampUtc] IS NULL AND [BankPaymentId] IS NULL) OR ([BankInitializationStatus] <> 0 AND [BankStan] IS NOT NULL AND [BankPspTimestampUtc] IS NOT NULL AND (([BankInitializationStatus] = 4 AND [BankPaymentId] IS NOT NULL) OR ([BankInitializationStatus] <> 4 AND [BankPaymentId] IS NULL)))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PspPayments_BankInitializationStatus",
                schema: "psp",
                table: "PspPayments",
                sql: "[BankInitializationStatus] IN (0, 1, 2, 3, 4, 5)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PspPayments_BankPaymentStatus",
                schema: "psp",
                table: "PspPayments",
                sql: "[LastBankPaymentStatus] IS NULL OR [LastBankPaymentStatus] IN (1, 2, 3)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PspPayments_Status",
                schema: "psp",
                table: "PspPayments",
                sql: "[Status] IN (1, 2, 3, 4)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_PspPayments_BankInitializationData",
                schema: "psp",
                table: "PspPayments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PspPayments_BankInitializationStatus",
                schema: "psp",
                table: "PspPayments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PspPayments_BankPaymentStatus",
                schema: "psp",
                table: "PspPayments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PspPayments_Status",
                schema: "psp",
                table: "PspPayments");

            migrationBuilder.DropColumn(
                name: "AcquirerTimestampUtc",
                schema: "psp",
                table: "PspPayments");

            migrationBuilder.DropColumn(
                name: "BankFormExpiresAtUtc",
                schema: "psp",
                table: "PspPayments");

            migrationBuilder.DropColumn(
                name: "BankInitializationStatus",
                schema: "psp",
                table: "PspPayments");

            migrationBuilder.DropColumn(
                name: "BankPspTimestampUtc",
                schema: "psp",
                table: "PspPayments");

            migrationBuilder.DropColumn(
                name: "BankStan",
                schema: "psp",
                table: "PspPayments");

            migrationBuilder.DropColumn(
                name: "GlobalTransactionId",
                schema: "psp",
                table: "PspPayments");

            migrationBuilder.DropColumn(
                name: "LastBankPaymentStatus",
                schema: "psp",
                table: "PspPayments");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                schema: "psp",
                table: "PspPayments");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PspPayments_Status",
                schema: "psp",
                table: "PspPayments",
                sql: "[Status] IN (1, 2)");
        }
    }
}
