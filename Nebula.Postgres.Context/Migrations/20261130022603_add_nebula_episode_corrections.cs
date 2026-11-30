using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nebula.Postgres.Context.Migrations
{
    /// <inheritdoc />
    public partial class add_nebula_episode_corrections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "nebula_episode_corrections",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    EpisodeId = table.Column<Guid>(type: "uuid", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    PreviousAction = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    PreviousOutcome = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    PreviousProvenance = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    CorrectedAction = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    CorrectedOutcome = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    CorrectedProvenance = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    CorrectedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Source = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    InvalidatedMemoriesJson = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_nebula_episode_corrections", x => x.Id);
                    table.ForeignKey(
                        name: "FK_nebula_episode_corrections_nebula_episodes_EpisodeId",
                        column: x => x.EpisodeId,
                        principalTable: "nebula_episodes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_nebula_episode_corrections_EpisodeId",
                table: "nebula_episode_corrections",
                column: "EpisodeId");

            migrationBuilder.CreateIndex(
                name: "IX_nebula_episode_corrections_UserId_EpisodeId_CorrectedAt",
                table: "nebula_episode_corrections",
                columns: new[] { "UserId", "EpisodeId", "CorrectedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_nebula_episode_corrections_UserId_EpisodeId_Version",
                table: "nebula_episode_corrections",
                columns: new[] { "UserId", "EpisodeId", "Version" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "nebula_episode_corrections");
        }
    }
}
