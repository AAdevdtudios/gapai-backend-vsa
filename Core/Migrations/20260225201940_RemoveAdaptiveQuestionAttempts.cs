using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Core.Migrations
{
    /// <inheritdoc />
    public partial class RemoveAdaptiveQuestionAttempts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AdaptiveQuestionAttempts");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AdaptiveQuestionAttempts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Difficulty = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    IsCorrect = table.Column<bool>(type: "boolean", nullable: false),
                    LibraryItemId = table.Column<Guid>(type: "uuid", nullable: true),
                    OwnerUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    QuestionId = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    QuestionType = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Score = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AdaptiveQuestionAttempts", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AdaptiveQuestionAttempts_CreatedAtUtc",
                table: "AdaptiveQuestionAttempts",
                column: "CreatedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_AdaptiveQuestionAttempts_LibraryItemId",
                table: "AdaptiveQuestionAttempts",
                column: "LibraryItemId");

            migrationBuilder.CreateIndex(
                name: "IX_AdaptiveQuestionAttempts_OwnerUserId",
                table: "AdaptiveQuestionAttempts",
                column: "OwnerUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AdaptiveQuestionAttempts_ProjectId",
                table: "AdaptiveQuestionAttempts",
                column: "ProjectId");
        }
    }
}
