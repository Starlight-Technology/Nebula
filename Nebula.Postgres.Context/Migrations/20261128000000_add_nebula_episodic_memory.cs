using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nebula.Postgres.Context.Migrations;

public partial class AddNebulaEpisodicMemory : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "nebula_episodes",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                ConversationId = table.Column<Guid>(type: "uuid", nullable: false),
                RunId = table.Column<Guid>(type: "uuid", nullable: false),
                OccurredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                Workspace = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                Objective = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                Action = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                Observation = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                Outcome = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                ParticipantsJson = table.Column<string>(type: "jsonb", nullable: false),
                EvidenceJson = table.Column<string>(type: "jsonb", nullable: false),
                Confidence = table.Column<double>(type: "double precision", nullable: false),
                Provenance = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table => table.PrimaryKey("PK_nebula_episodes", x => x.Id));

        migrationBuilder.CreateIndex("IX_nebula_episodes_UserId_OccurredAt", "nebula_episodes", new[] { "UserId", "OccurredAt" });
        migrationBuilder.CreateIndex("IX_nebula_episodes_UserId_ConversationId_OccurredAt", "nebula_episodes", new[] { "UserId", "ConversationId", "OccurredAt" });
        migrationBuilder.CreateIndex("IX_nebula_episodes_UserId_Workspace_OccurredAt", "nebula_episodes", new[] { "UserId", "Workspace", "OccurredAt" });
        migrationBuilder.CreateIndex("IX_nebula_episodes_ExpiresAt", "nebula_episodes", "ExpiresAt");
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropTable(name: "nebula_episodes");
}
