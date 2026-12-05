using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bank.API.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddBankPaymentForm : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_BankPayments_DeclineReason",
                schema: "bank",
                table: "BankPayments");
            migrationBuilder.DropCheckConstraint(
                name: "CK_BankPayments_ProcessedAfterCreated",
                schema: "bank",
                table: "BankPayments");
            migrationBuilder.DropCheckConstraint(
                name: "CK_BankPayments_Status",
                schema: "bank",
                table: "BankPayments");
            migrationBuilder.DropCheckConstraint(
                name: "CK_BankPayments_Status_DeclineReason",
                schema: "bank",
                table: "BankPayments");

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "ProcessedAtUtc",
                schema: "bank",
                table: "BankPayments",
                type: "datetimeoffset(7)",
                nullable: true,
                oldClrType: typeof(DateTimeOffset),
                oldType: "datetimeoffset(7)");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "AcquirerTimestampUtc", schema: "bank", table: "BankPayments",
                type: "datetimeoffset(7)", nullable: true);
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "FormExpiresAtUtc", schema: "bank", table: "BankPayments",
                type: "datetimeoffset(7)", nullable: true);
            migrationBuilder.AddColumn<string>(
                name: "FormTokenHash", schema: "bank", table: "BankPayments",
                type: "char(64)", nullable: true, collation: "Latin1_General_100_BIN2");
            migrationBuilder.AddColumn<Guid>(
                name: "GlobalTransactionId", schema: "bank", table: "BankPayments",
                type: "uniqueidentifier", nullable: true);
            migrationBuilder.AddColumn<string>(
                name: "MerchantId", schema: "bank", table: "BankPayments",
                type: "nvarchar(64)", maxLength: 64, nullable: true);
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "PaymentExpiresAtUtc", schema: "bank", table: "BankPayments",
                type: "datetimeoffset(7)", nullable: true);
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "PspTimestampUtc", schema: "bank", table: "BankPayments",
                type: "datetimeoffset(7)", nullable: true);
            migrationBuilder.AddColumn<byte[]>(
                name: "RowVersion", schema: "bank", table: "BankPayments",
                type: "rowversion", rowVersion: true, nullable: false);
            migrationBuilder.AddColumn<string>(
                name: "Stan", schema: "bank", table: "BankPayments",
                type: "varchar(12)", nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CardholderNameFingerprint", schema: "bank", table: "BankCards",
                type: "char(64)", nullable: true, collation: "Latin1_General_100_BIN2");
            migrationBuilder.AddColumn<string>(
                name: "PanFingerprint", schema: "bank", table: "BankCards",
                type: "char(64)", nullable: true, collation: "Latin1_General_100_BIN2");

            // Preserve historic final payments. The placeholder fields make their new schema valid;
            // old records remain final and their original amount, currency, status and timestamps are unchanged.
            migrationBuilder.Sql(
                "UPDATE [bank].[BankPayments] SET " +
                "[MerchantId] = N'!LEGACY!', " +
                "[Stan] = '000000', " +
                "[PspTimestampUtc] = [CreatedAtUtc], " +
                "[PaymentExpiresAtUtc] = DATEADD(MINUTE, 10, [CreatedAtUtc]), " +
                "[FormExpiresAtUtc] = DATEADD(MINUTE, 10, [CreatedAtUtc]), " +
                "[FormTokenHash] = REPLICATE('0', 64), " +
                "[GlobalTransactionId] = NULL, " +
                "[AcquirerTimestampUtc] = CASE WHEN [Status] = 1 THEN [ProcessedAtUtc] ELSE NULL END");

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "FormExpiresAtUtc", schema: "bank", table: "BankPayments",
                type: "datetimeoffset(7)", nullable: false,
                oldClrType: typeof(DateTimeOffset), oldType: "datetimeoffset(7)", oldNullable: true);
            migrationBuilder.AlterColumn<string>(
                name: "FormTokenHash", schema: "bank", table: "BankPayments",
                type: "char(64)", nullable: false, collation: "Latin1_General_100_BIN2",
                oldClrType: typeof(string), oldType: "char(64)", oldNullable: true,
                oldCollation: "Latin1_General_100_BIN2");
            migrationBuilder.AlterColumn<string>(
                name: "MerchantId", schema: "bank", table: "BankPayments",
                type: "nvarchar(64)", maxLength: 64, nullable: false,
                oldClrType: typeof(string), oldType: "nvarchar(64)", oldMaxLength: 64, oldNullable: true);
            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "PaymentExpiresAtUtc", schema: "bank", table: "BankPayments",
                type: "datetimeoffset(7)", nullable: false,
                oldClrType: typeof(DateTimeOffset), oldType: "datetimeoffset(7)", oldNullable: true);
            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "PspTimestampUtc", schema: "bank", table: "BankPayments",
                type: "datetimeoffset(7)", nullable: false,
                oldClrType: typeof(DateTimeOffset), oldType: "datetimeoffset(7)", oldNullable: true);
            migrationBuilder.AlterColumn<string>(
                name: "Stan", schema: "bank", table: "BankPayments",
                type: "varchar(12)", nullable: false,
                oldClrType: typeof(string), oldType: "varchar(12)", oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "UX_BankPayments_GlobalTransactionId", schema: "bank", table: "BankPayments",
                column: "GlobalTransactionId", unique: true, filter: "[GlobalTransactionId] IS NOT NULL");
            migrationBuilder.CreateIndex(
                name: "UX_BankCards_PanFingerprint", schema: "bank", table: "BankCards",
                column: "PanFingerprint", unique: true, filter: "[PanFingerprint] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_BankCards_FingerprintPair", schema: "bank", table: "BankCards",
                sql: "([PanFingerprint] IS NULL AND [CardholderNameFingerprint] IS NULL) OR " +
                    "([PanFingerprint] IS NOT NULL AND [CardholderNameFingerprint] IS NOT NULL)");
            migrationBuilder.AddCheckConstraint(
                name: "CK_BankCards_NameFingerprint", schema: "bank", table: "BankCards",
                sql: "[CardholderNameFingerprint] IS NULL OR LEN([CardholderNameFingerprint]) = 64");
            migrationBuilder.AddCheckConstraint(
                name: "CK_BankCards_PanFingerprint", schema: "bank", table: "BankCards",
                sql: "[PanFingerprint] IS NULL OR LEN([PanFingerprint]) = 64");

            migrationBuilder.AddCheckConstraint(
                name: "CK_BankPayments_DeclineReason", schema: "bank", table: "BankPayments",
                sql: "[DeclineReason] IS NULL OR [DeclineReason] IN (1, 2, 3, 4, 5, 6, 7)");
            migrationBuilder.AddCheckConstraint(
                name: "CK_BankPayments_FormExpiry", schema: "bank", table: "BankPayments",
                sql: "[FormExpiresAtUtc] <= [PaymentExpiresAtUtc]");
            migrationBuilder.AddCheckConstraint(
                name: "CK_BankPayments_IndependentIds", schema: "bank", table: "BankPayments",
                sql: "[Id] <> [PspTransactionId] AND ([GlobalTransactionId] IS NULL OR " +
                    "([GlobalTransactionId] <> [Id] AND [GlobalTransactionId] <> [PspTransactionId]))");
            migrationBuilder.AddCheckConstraint(
                name: "CK_BankPayments_FormTokenHash", schema: "bank", table: "BankPayments",
                sql: "LEN([FormTokenHash]) = 64");
            migrationBuilder.AddCheckConstraint(
                name: "CK_BankPayments_ProcessedAfterCreated", schema: "bank", table: "BankPayments",
                sql: "[ProcessedAtUtc] IS NULL OR [ProcessedAtUtc] >= [CreatedAtUtc]");
            migrationBuilder.AddCheckConstraint(
                name: "CK_BankPayments_RequestFingerprint", schema: "bank", table: "BankPayments",
                sql: "LEN([RequestFingerprint]) = 64");
            migrationBuilder.AddCheckConstraint(
                name: "CK_BankPayments_Status", schema: "bank", table: "BankPayments",
                sql: "[Status] IN (1, 2, 3)");
            migrationBuilder.AddCheckConstraint(
                name: "CK_BankPayments_Status_Outcome", schema: "bank", table: "BankPayments",
                sql: "([Status] = 3 AND [DeclineReason] IS NULL AND [BankAccountId] IS NULL AND " +
                    "[BankCardId] IS NULL AND [GlobalTransactionId] IS NULL AND " +
                    "[AcquirerTimestampUtc] IS NULL AND [ProcessedAtUtc] IS NULL) OR " +
                    "([Status] = 1 AND [DeclineReason] IS NULL AND [BankAccountId] IS NOT NULL AND " +
                    "[BankCardId] IS NOT NULL AND " +
                    "(([MerchantId] = '!LEGACY!' AND [GlobalTransactionId] IS NULL) OR " +
                    "([MerchantId] <> '!LEGACY!' AND [GlobalTransactionId] IS NOT NULL)) AND " +
                    "[AcquirerTimestampUtc] IS NOT NULL AND [ProcessedAtUtc] IS NOT NULL) OR " +
                    "([Status] = 2 AND [DeclineReason] IS NOT NULL AND [AcquirerTimestampUtc] IS NULL AND " +
                    "[ProcessedAtUtc] IS NOT NULL AND " +
                    "(([MerchantId] = '!LEGACY!' AND [GlobalTransactionId] IS NULL) OR " +
                    "([MerchantId] <> '!LEGACY!' AND [GlobalTransactionId] IS NOT NULL)) AND " +
                    "(([BankAccountId] IS NULL AND [BankCardId] IS NULL) OR " +
                    "([BankAccountId] IS NOT NULL AND [BankCardId] IS NOT NULL)))");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "IF EXISTS (SELECT 1 FROM [bank].[BankPayments]) " +
                "THROW 51000, 'Cannot roll back BankPayment form metadata while payment rows exist.', 1;");

            migrationBuilder.DropIndex(name: "UX_BankPayments_GlobalTransactionId", schema: "bank", table: "BankPayments");
            migrationBuilder.DropIndex(name: "UX_BankCards_PanFingerprint", schema: "bank", table: "BankCards");
            migrationBuilder.DropCheckConstraint(name: "CK_BankPayments_DeclineReason", schema: "bank", table: "BankPayments");
            migrationBuilder.DropCheckConstraint(name: "CK_BankCards_FingerprintPair", schema: "bank", table: "BankCards");
            migrationBuilder.DropCheckConstraint(name: "CK_BankCards_NameFingerprint", schema: "bank", table: "BankCards");
            migrationBuilder.DropCheckConstraint(name: "CK_BankCards_PanFingerprint", schema: "bank", table: "BankCards");
            migrationBuilder.DropCheckConstraint(name: "CK_BankPayments_FormExpiry", schema: "bank", table: "BankPayments");
            migrationBuilder.DropCheckConstraint(name: "CK_BankPayments_IndependentIds", schema: "bank", table: "BankPayments");
            migrationBuilder.DropCheckConstraint(name: "CK_BankPayments_FormTokenHash", schema: "bank", table: "BankPayments");
            migrationBuilder.DropCheckConstraint(name: "CK_BankPayments_ProcessedAfterCreated", schema: "bank", table: "BankPayments");
            migrationBuilder.DropCheckConstraint(name: "CK_BankPayments_RequestFingerprint", schema: "bank", table: "BankPayments");
            migrationBuilder.DropCheckConstraint(name: "CK_BankPayments_Status", schema: "bank", table: "BankPayments");
            migrationBuilder.DropCheckConstraint(name: "CK_BankPayments_Status_Outcome", schema: "bank", table: "BankPayments");

            migrationBuilder.DropColumn(name: "AcquirerTimestampUtc", schema: "bank", table: "BankPayments");
            migrationBuilder.DropColumn(name: "FormExpiresAtUtc", schema: "bank", table: "BankPayments");
            migrationBuilder.DropColumn(name: "FormTokenHash", schema: "bank", table: "BankPayments");
            migrationBuilder.DropColumn(name: "GlobalTransactionId", schema: "bank", table: "BankPayments");
            migrationBuilder.DropColumn(name: "MerchantId", schema: "bank", table: "BankPayments");
            migrationBuilder.DropColumn(name: "PaymentExpiresAtUtc", schema: "bank", table: "BankPayments");
            migrationBuilder.DropColumn(name: "PspTimestampUtc", schema: "bank", table: "BankPayments");
            migrationBuilder.DropColumn(name: "RowVersion", schema: "bank", table: "BankPayments");
            migrationBuilder.DropColumn(name: "Stan", schema: "bank", table: "BankPayments");
            migrationBuilder.DropColumn(name: "CardholderNameFingerprint", schema: "bank", table: "BankCards");
            migrationBuilder.DropColumn(name: "PanFingerprint", schema: "bank", table: "BankCards");

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "ProcessedAtUtc", schema: "bank", table: "BankPayments",
                type: "datetimeoffset(7)", nullable: false,
                oldClrType: typeof(DateTimeOffset), oldType: "datetimeoffset(7)", oldNullable: true);
            migrationBuilder.AddCheckConstraint(
                name: "CK_BankPayments_DeclineReason", schema: "bank", table: "BankPayments",
                sql: "[DeclineReason] IS NULL OR [DeclineReason] IN (1, 2, 3, 4, 5)");
            migrationBuilder.AddCheckConstraint(
                name: "CK_BankPayments_ProcessedAfterCreated", schema: "bank", table: "BankPayments",
                sql: "[ProcessedAtUtc] >= [CreatedAtUtc]");
            migrationBuilder.AddCheckConstraint(
                name: "CK_BankPayments_Status", schema: "bank", table: "BankPayments",
                sql: "[Status] IN (1, 2)");
            migrationBuilder.AddCheckConstraint(
                name: "CK_BankPayments_Status_DeclineReason", schema: "bank", table: "BankPayments",
                sql: "([Status] = 1 AND [DeclineReason] IS NULL) OR ([Status] = 2 AND [DeclineReason] IS NOT NULL)");
        }
    }
}
