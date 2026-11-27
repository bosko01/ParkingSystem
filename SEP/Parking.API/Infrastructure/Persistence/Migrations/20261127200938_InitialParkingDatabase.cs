using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Parking.API.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialParkingDatabase : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "parking");

            migrationBuilder.CreateTable(
                name: "ParkingOrders",
                schema: "parking",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    VehicleId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ZoneId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LocationId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    TariffId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    TargetSessionId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DurationMinutes = table.Column<int>(type: "int", nullable: false),
                    AmountMinor = table.Column<long>(type: "bigint", nullable: false),
                    Currency = table.Column<string>(type: "varchar(3)", unicode: false, maxLength: 3, nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    IdempotencyKey = table.Column<string>(type: "varchar(128)", unicode: false, maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    PaymentExpiresAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    SourceSessionExpiresAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: true),
                    AppliedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ParkingOrders", x => x.Id);
                    table.CheckConstraint("CK_ParkingOrders_AmountMinor_Positive", "[AmountMinor] > 0");
                    table.CheckConstraint("CK_ParkingOrders_AppliedAt_MatchesStatus", "([Status] = 3 AND [AppliedAtUtc] IS NOT NULL) OR ([Status] <> 3 AND [AppliedAtUtc] IS NULL)");
                    table.CheckConstraint("CK_ParkingOrders_Currency_Uppercase", "LEN([Currency]) = 3 AND [Currency] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^A-Z]%'");
                    table.CheckConstraint("CK_ParkingOrders_DurationMinutes_Positive", "[DurationMinutes] > 0");
                    table.CheckConstraint("CK_ParkingOrders_IdempotencyKey_NotBlank", "LEN(LTRIM(RTRIM([IdempotencyKey]))) > 0");
                    table.CheckConstraint("CK_ParkingOrders_InitialOrExtension", "([Kind] = 1 AND [TargetSessionId] IS NULL AND [SourceSessionExpiresAtUtc] IS NULL) OR ([Kind] = 2 AND [TargetSessionId] IS NOT NULL AND [SourceSessionExpiresAtUtc] IS NOT NULL)");
                    table.CheckConstraint("CK_ParkingOrders_Kind", "[Kind] IN (1, 2)");
                    table.CheckConstraint("CK_ParkingOrders_PaymentExpiry_AfterCreated", "[PaymentExpiresAtUtc] > [CreatedAtUtc]");
                    table.CheckConstraint("CK_ParkingOrders_Status", "[Status] BETWEEN 1 AND 7");
                });

            migrationBuilder.CreateTable(
                name: "ParkingSessions",
                schema: "parking",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InitialOrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    VehicleId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ZoneId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LocationId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    StartsAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    ExpiresAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    ExtensionCount = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ParkingSessions", x => x.Id);
                    table.CheckConstraint("CK_ParkingSessions_Expiry_AfterStart", "[ExpiresAtUtc] > [StartsAtUtc]");
                    table.CheckConstraint("CK_ParkingSessions_ExtensionCount_NonNegative", "[ExtensionCount] >= 0");
                    table.CheckConstraint("CK_ParkingSessions_Status", "[Status] IN (1, 2)");
                    table.ForeignKey(
                        name: "FK_ParkingSessions_ParkingOrders_InitialOrderId",
                        column: x => x.InitialOrderId,
                        principalSchema: "parking",
                        principalTable: "ParkingOrders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ParkingOrders_TargetSessionId",
                schema: "parking",
                table: "ParkingOrders",
                column: "TargetSessionId");

            migrationBuilder.CreateIndex(
                name: "UX_ParkingOrders_UserId_IdempotencyKey",
                schema: "parking",
                table: "ParkingOrders",
                columns: new[] { "UserId", "IdempotencyKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_ParkingSessions_InitialOrderId",
                schema: "parking",
                table: "ParkingSessions",
                column: "InitialOrderId",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_ParkingOrders_ParkingSessions_TargetSessionId",
                schema: "parking",
                table: "ParkingOrders",
                column: "TargetSessionId",
                principalSchema: "parking",
                principalTable: "ParkingSessions",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ParkingOrders_ParkingSessions_TargetSessionId",
                schema: "parking",
                table: "ParkingOrders");

            migrationBuilder.DropTable(
                name: "ParkingSessions",
                schema: "parking");

            migrationBuilder.DropTable(
                name: "ParkingOrders",
                schema: "parking");
        }
    }
}
