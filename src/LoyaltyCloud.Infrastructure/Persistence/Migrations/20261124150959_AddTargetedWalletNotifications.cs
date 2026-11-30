using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LoyaltyCloud.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTargetedWalletNotifications : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "RetryAfterUtc",
                table: "NotificationDeliveries",
                type: "datetime2(3)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AudienceSummaryJson",
                table: "CustomNotificationCampaigns",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CreatedByOperatorId",
                table: "CustomNotificationCampaigns",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RequestId",
                table: "CustomNotificationCampaigns",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TargetingJson",
                table: "CustomNotificationCampaigns",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CustomerMarketingConsentEvents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CustomerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    IsOptedIn = table.Column<bool>(type: "bit", nullable: false),
                    OccurredAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Source = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    PolicyVersion = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerMarketingConsentEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CustomerMarketingConsentEvents_Customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "Customers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CustomerMarketingConsents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CustomerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    IsOptedIn = table.Column<bool>(type: "bit", nullable: false),
                    ChangedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Source = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    PolicyVersion = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerMarketingConsents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CustomerMarketingConsents_Customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "Customers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CustomNotificationCampaigns_TenantId_RequestId",
                table: "CustomNotificationCampaigns",
                columns: new[] { "TenantId", "RequestId" },
                unique: true,
                filter: "[RequestId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerMarketingConsentEvents_CustomerId",
                table: "CustomerMarketingConsentEvents",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerMarketingConsentEvents_TenantId_CustomerId_OccurredAtUtc",
                table: "CustomerMarketingConsentEvents",
                columns: new[] { "TenantId", "CustomerId", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_CustomerMarketingConsents_CustomerId",
                table: "CustomerMarketingConsents",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerMarketingConsents_TenantId_CustomerId",
                table: "CustomerMarketingConsents",
                columns: new[] { "TenantId", "CustomerId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CustomerMarketingConsentEvents");

            migrationBuilder.DropTable(
                name: "CustomerMarketingConsents");

            migrationBuilder.DropIndex(
                name: "IX_CustomNotificationCampaigns_TenantId_RequestId",
                table: "CustomNotificationCampaigns");

            migrationBuilder.DropColumn(
                name: "RetryAfterUtc",
                table: "NotificationDeliveries");

            migrationBuilder.DropColumn(
                name: "AudienceSummaryJson",
                table: "CustomNotificationCampaigns");

            migrationBuilder.DropColumn(
                name: "CreatedByOperatorId",
                table: "CustomNotificationCampaigns");

            migrationBuilder.DropColumn(
                name: "RequestId",
                table: "CustomNotificationCampaigns");

            migrationBuilder.DropColumn(
                name: "TargetingJson",
                table: "CustomNotificationCampaigns");
        }
    }
}
