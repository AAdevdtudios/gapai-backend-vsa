using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Core.Migrations
{
    /// <inheritdoc />
    public partial class LibraryIngestionStatus : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "IngestionError",
                table: "LibraryItems",
                type: "character varying(400)",
                maxLength: 400,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "IngestionStatus",
                table: "LibraryItems",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "pending");

            migrationBuilder.Sql("UPDATE \"LibraryItems\" SET \"IngestionStatus\" = 'pending' WHERE \"IngestionStatus\" = '';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IngestionError",
                table: "LibraryItems");

            migrationBuilder.DropColumn(
                name: "IngestionStatus",
                table: "LibraryItems");
        }
    }
}
