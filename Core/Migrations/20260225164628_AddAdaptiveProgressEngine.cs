using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Core.Migrations
{
    /// <inheritdoc />
    public partial class AddAdaptiveProgressEngine : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AdaptiveProgressSignals",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: true),
                    LibraryItemId = table.Column<Guid>(type: "uuid", nullable: true),
                    Source = table.Column<int>(type: "integer", nullable: false),
                    IsMasterySignal = table.Column<bool>(type: "boolean", nullable: false),
                    AccuracyScore = table.Column<double>(type: "double precision", nullable: false),
                    DifficultyToleranceScore = table.Column<double>(type: "double precision", nullable: false),
                    EngagementScore = table.Column<double>(type: "double precision", nullable: false),
                    ConsistencyScore = table.Column<double>(type: "double precision", nullable: false),
                    MetadataJson = table.Column<string>(type: "text", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AdaptiveProgressSignals", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AdaptiveProgressSnapshots",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: true),
                    ModelVersion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ProgressScore = table.Column<double>(type: "double precision", nullable: false),
                    ActivityComponent = table.Column<double>(type: "double precision", nullable: false),
                    MasteryComponent = table.Column<double>(type: "double precision", nullable: false),
                    WeightsJson = table.Column<string>(type: "text", nullable: false),
                    SignalWindowDays = table.Column<int>(type: "integer", nullable: false),
                    DecayLambdaPerDay = table.Column<double>(type: "double precision", nullable: false),
                    ContributingSignalsCount = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AdaptiveProgressSnapshots", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AdaptiveProgressSignals_CreatedAtUtc",
                table: "AdaptiveProgressSignals",
                column: "CreatedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_AdaptiveProgressSignals_OwnerUserId",
                table: "AdaptiveProgressSignals",
                column: "OwnerUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AdaptiveProgressSignals_ProjectId",
                table: "AdaptiveProgressSignals",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_AdaptiveProgressSnapshots_CreatedAtUtc",
                table: "AdaptiveProgressSnapshots",
                column: "CreatedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_AdaptiveProgressSnapshots_OwnerUserId",
                table: "AdaptiveProgressSnapshots",
                column: "OwnerUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AdaptiveProgressSnapshots_ProjectId",
                table: "AdaptiveProgressSnapshots",
                column: "ProjectId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AdaptiveProgressSignals");

            migrationBuilder.DropTable(
                name: "AdaptiveProgressSnapshots");
        }
    }
}
