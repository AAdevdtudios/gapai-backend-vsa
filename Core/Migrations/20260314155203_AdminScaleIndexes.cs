using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Core.Migrations
{
    /// <inheritdoc />
    public partial class AdminScaleIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_UserSubscriptions_CurrentPeriodEndUtc",
                table: "UserSubscriptions",
                column: "CurrentPeriodEndUtc");

            migrationBuilder.CreateIndex(
                name: "IX_UserSubscriptions_PlanCode",
                table: "UserSubscriptions",
                column: "PlanCode");

            migrationBuilder.CreateIndex(
                name: "IX_UserSubscriptions_Status",
                table: "UserSubscriptions",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_Users_CreatedAtUtc",
                table: "Users",
                column: "CreatedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_Users_DisplayName",
                table: "Users",
                column: "DisplayName");

            migrationBuilder.CreateIndex(
                name: "IX_Users_IsLocked",
                table: "Users",
                column: "IsLocked");

            migrationBuilder.CreateIndex(
                name: "IX_Users_IsSuspended",
                table: "Users",
                column: "IsSuspended");

            migrationBuilder.CreateIndex(
                name: "IX_Users_Name",
                table: "Users",
                column: "Name");

            migrationBuilder.CreateIndex(
                name: "IX_Users_Role",
                table: "Users",
                column: "Role");

            migrationBuilder.CreateIndex(
                name: "IX_SupportTickets_CreatedAtUtc",
                table: "SupportTickets",
                column: "CreatedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_SupportTickets_Module",
                table: "SupportTickets",
                column: "Module");

            migrationBuilder.CreateIndex(
                name: "IX_LibraryItems_CreatedAtUtc",
                table: "LibraryItems",
                column: "CreatedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_LibraryItems_IsDeleted",
                table: "LibraryItems",
                column: "IsDeleted");

            migrationBuilder.CreateIndex(
                name: "IX_LibraryItems_LibraryItemType",
                table: "LibraryItems",
                column: "LibraryItemType");

            migrationBuilder.CreateIndex(
                name: "IX_LibraryItems_UpdatedAtUtc",
                table: "LibraryItems",
                column: "UpdatedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_AdminAuditLogs_TargetId",
                table: "AdminAuditLogs",
                column: "TargetId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_UserSubscriptions_CurrentPeriodEndUtc",
                table: "UserSubscriptions");

            migrationBuilder.DropIndex(
                name: "IX_UserSubscriptions_PlanCode",
                table: "UserSubscriptions");

            migrationBuilder.DropIndex(
                name: "IX_UserSubscriptions_Status",
                table: "UserSubscriptions");

            migrationBuilder.DropIndex(
                name: "IX_Users_CreatedAtUtc",
                table: "Users");

            migrationBuilder.DropIndex(
                name: "IX_Users_DisplayName",
                table: "Users");

            migrationBuilder.DropIndex(
                name: "IX_Users_IsLocked",
                table: "Users");

            migrationBuilder.DropIndex(
                name: "IX_Users_IsSuspended",
                table: "Users");

            migrationBuilder.DropIndex(
                name: "IX_Users_Name",
                table: "Users");

            migrationBuilder.DropIndex(
                name: "IX_Users_Role",
                table: "Users");

            migrationBuilder.DropIndex(
                name: "IX_SupportTickets_CreatedAtUtc",
                table: "SupportTickets");

            migrationBuilder.DropIndex(
                name: "IX_SupportTickets_Module",
                table: "SupportTickets");

            migrationBuilder.DropIndex(
                name: "IX_LibraryItems_CreatedAtUtc",
                table: "LibraryItems");

            migrationBuilder.DropIndex(
                name: "IX_LibraryItems_IsDeleted",
                table: "LibraryItems");

            migrationBuilder.DropIndex(
                name: "IX_LibraryItems_LibraryItemType",
                table: "LibraryItems");

            migrationBuilder.DropIndex(
                name: "IX_LibraryItems_UpdatedAtUtc",
                table: "LibraryItems");

            migrationBuilder.DropIndex(
                name: "IX_AdminAuditLogs_TargetId",
                table: "AdminAuditLogs");
        }
    }
}
