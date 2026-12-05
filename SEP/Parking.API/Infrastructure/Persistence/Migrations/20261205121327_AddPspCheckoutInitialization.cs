using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Parking.API.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPspCheckoutInitialization : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PspInitializationState",
                schema: "parking",
                table: "ParkingOrders",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<Guid>(
                name: "PspMerchantId",
                schema: "parking",
                table: "ParkingOrders",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "PspMerchantTimestampUtc",
                schema: "parking",
                table: "ParkingOrders",
                type: "datetimeoffset(7)",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PspTransactionId",
                schema: "parking",
                table: "ParkingOrders",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "RowVersion",
                schema: "parking",
                table: "ParkingOrders",
                type: "rowversion",
                rowVersion: true,
                nullable: false,
                defaultValue: new byte[0]);

            migrationBuilder.CreateIndex(
                name: "UX_ParkingOrders_PspTransactionId",
                schema: "parking",
                table: "ParkingOrders",
                column: "PspTransactionId",
                unique: true,
                filter: "[PspTransactionId] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ParkingOrders_PspInitializationData",
                schema: "parking",
                table: "ParkingOrders",
                sql: "([PspInitializationState] = 0 AND [PspMerchantId] IS NULL AND [PspMerchantTimestampUtc] IS NULL AND [PspTransactionId] IS NULL) OR ([PspInitializationState] <> 0 AND [PspMerchantId] IS NOT NULL AND [PspMerchantTimestampUtc] IS NOT NULL AND (([PspInitializationState] = 4 AND [PspTransactionId] IS NOT NULL) OR ([PspInitializationState] <> 4 AND [PspTransactionId] IS NULL)))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ParkingOrders_PspInitializationStatus",
                schema: "parking",
                table: "ParkingOrders",
                sql: "[PspInitializationState] IN (0, 1, 2, 3, 4, 5)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UX_ParkingOrders_PspTransactionId",
                schema: "parking",
                table: "ParkingOrders");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ParkingOrders_PspInitializationData",
                schema: "parking",
                table: "ParkingOrders");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ParkingOrders_PspInitializationStatus",
                schema: "parking",
                table: "ParkingOrders");

            migrationBuilder.DropColumn(
                name: "PspInitializationState",
                schema: "parking",
                table: "ParkingOrders");

            migrationBuilder.DropColumn(
                name: "PspMerchantId",
                schema: "parking",
                table: "ParkingOrders");

            migrationBuilder.DropColumn(
                name: "PspMerchantTimestampUtc",
                schema: "parking",
                table: "ParkingOrders");

            migrationBuilder.DropColumn(
                name: "PspTransactionId",
                schema: "parking",
                table: "ParkingOrders");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                schema: "parking",
                table: "ParkingOrders");
        }
    }
}
