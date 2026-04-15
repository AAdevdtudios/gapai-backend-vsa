using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Core.Migrations
{
    /// <inheritdoc />
    public partial class AddLibraryInsightSegmentsAndAdaptiveSourceMode : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AiInsightVersion",
                table: "LibraryItems",
                type: "character varying(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "AiLastAnalyzedAtUtc",
                table: "LibraryItems",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AiSummary",
                table: "LibraryItems",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateTable(
                name: "LibraryInsightSegments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    LibraryItemId = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    SegmentIndex = table.Column<int>(type: "integer", nullable: false),
                    Heading = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Summary = table.Column<string>(type: "text", nullable: false),
                    KeywordsJson = table.Column<string>(type: "text", nullable: false),
                    DifficultyScore = table.Column<double>(type: "double precision", nullable: false),
                    QuestionabilityScore = table.Column<double>(type: "double precision", nullable: false),
                    CharStart = table.Column<int>(type: "integer", nullable: false),
                    CharEnd = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LibraryInsightSegments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LibraryInsightSegments_LibraryItems_LibraryItemId",
                        column: x => x.LibraryItemId,
                        principalTable: "LibraryItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LibraryInsightSegments_CreatedAtUtc",
                table: "LibraryInsightSegments",
                column: "CreatedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_LibraryInsightSegments_LibraryItemId",
                table: "LibraryInsightSegments",
                column: "LibraryItemId");

            migrationBuilder.CreateIndex(
                name: "IX_LibraryInsightSegments_OwnerUserId",
                table: "LibraryInsightSegments",
                column: "OwnerUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LibraryInsightSegments");

            migrationBuilder.DropColumn(
                name: "AiInsightVersion",
                table: "LibraryItems");

            migrationBuilder.DropColumn(
                name: "AiLastAnalyzedAtUtc",
                table: "LibraryItems");

            migrationBuilder.DropColumn(
                name: "AiSummary",
                table: "LibraryItems");
        }
    }
}
