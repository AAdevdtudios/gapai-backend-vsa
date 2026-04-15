using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Core.Migrations
{
    /// <inheritdoc />
    public partial class SystemErrorTags : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Location",
                table: "SystemErrorLogs",
                type: "character varying(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "api");

            migrationBuilder.AddColumn<string>(
                name: "Tag",
                table: "SystemErrorLogs",
                type: "character varying(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "system");

            migrationBuilder.Sql("UPDATE \"SystemErrorLogs\" SET \"Tag\" = 'system' WHERE \"Tag\" = '';");
            migrationBuilder.Sql("UPDATE \"SystemErrorLogs\" SET \"Location\" = 'api' WHERE \"Location\" = '';");

            migrationBuilder.CreateIndex(
                name: "IX_SystemErrorLogs_Location",
                table: "SystemErrorLogs",
                column: "Location");

            migrationBuilder.CreateIndex(
                name: "IX_SystemErrorLogs_Tag",
                table: "SystemErrorLogs",
                column: "Tag");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_SystemErrorLogs_Location",
                table: "SystemErrorLogs");

            migrationBuilder.DropIndex(
                name: "IX_SystemErrorLogs_Tag",
                table: "SystemErrorLogs");

            migrationBuilder.DropColumn(
                name: "Location",
                table: "SystemErrorLogs");

            migrationBuilder.DropColumn(
                name: "Tag",
                table: "SystemErrorLogs");
        }
    }
}
