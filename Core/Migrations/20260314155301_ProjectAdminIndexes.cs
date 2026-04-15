using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Core.Migrations
{
    /// <inheritdoc />
    public partial class ProjectAdminIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_ProjectItems_CreatedAtUtc",
                table: "ProjectItems",
                column: "CreatedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_ProjectItems_IsDeleted",
                table: "ProjectItems",
                column: "IsDeleted");

            migrationBuilder.CreateIndex(
                name: "IX_ProjectItems_UpdatedAtUtc",
                table: "ProjectItems",
                column: "UpdatedAtUtc");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ProjectItems_CreatedAtUtc",
                table: "ProjectItems");

            migrationBuilder.DropIndex(
                name: "IX_ProjectItems_IsDeleted",
                table: "ProjectItems");

            migrationBuilder.DropIndex(
                name: "IX_ProjectItems_UpdatedAtUtc",
                table: "ProjectItems");
        }
    }
}
