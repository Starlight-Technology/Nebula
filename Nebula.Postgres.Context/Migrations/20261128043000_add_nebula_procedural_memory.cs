using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nebula.Postgres.Context.Migrations;

public partial class AddNebulaProceduralMemory : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "nebula_procedural_memories",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                Workspace = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                Key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                Name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                PreconditionsJson = table.Column<string>(type: "jsonb", nullable: false),
                StepsJson = table.Column<string>(type: "jsonb", nullable: false),
                Risk = table.Column<int>(type: "integer", nullable: false),
                RiskNotesJson = table.Column<string>(type: "jsonb", nullable: false),
                Version = table.Column<int>(type: "integer", nullable: false),
                SourceEpisodeIdsJson = table.Column<string>(type: "jsonb", nullable: false),
                EvidenceJson = table.Column<string>(type: "jsonb", nullable: false),
                Confidence = table.Column<double>(type: "double precision", nullable: false),
                Status = table.Column<int>(type: "integer", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                LastValidatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table => table.PrimaryKey("PK_nebula_procedural_memories", x => x.Id));

        migrationBuilder.CreateIndex("IX_nebula_procedural_memories_UserId_Workspace_Key", "nebula_procedural_memories", new[] { "UserId", "Workspace", "Key" }, unique: true);
        migrationBuilder.CreateIndex("IX_nebula_procedural_memories_UserId_Status_CreatedAt", "nebula_procedural_memories", new[] { "UserId", "Status", "CreatedAt" });
        migrationBuilder.CreateIndex("IX_nebula_procedural_memories_LastValidatedAt", "nebula_procedural_memories", "LastValidatedAt");
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropTable(name: "nebula_procedural_memories");
}
