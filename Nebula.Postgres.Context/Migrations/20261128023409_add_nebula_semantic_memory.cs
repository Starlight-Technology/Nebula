using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nebula.Postgres.Context.Migrations;

public partial class AddNebulaSemanticMemory : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "nebula_semantic_memories",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                Scope = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                Key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                Statement = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                SourceEpisodeId = table.Column<Guid>(type: "uuid", nullable: false),
                Provenance = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                Confidence = table.Column<double>(type: "double precision", nullable: false),
                Status = table.Column<int>(type: "integer", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                LastValidatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table => table.PrimaryKey("PK_nebula_semantic_memories", x => x.Id));

        migrationBuilder.CreateIndex("IX_nebula_semantic_memories_UserId_Scope_Key", "nebula_semantic_memories", new[] { "UserId", "Scope", "Key" }, unique: true);
        migrationBuilder.CreateIndex("IX_nebula_semantic_memories_UserId_Status_CreatedAt", "nebula_semantic_memories", new[] { "UserId", "Status", "CreatedAt" });
        migrationBuilder.CreateIndex("IX_nebula_semantic_memories_SourceEpisodeId", "nebula_semantic_memories", "SourceEpisodeId");
        migrationBuilder.CreateIndex("IX_nebula_semantic_memories_LastValidatedAt", "nebula_semantic_memories", "LastValidatedAt");
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropTable(name: "nebula_semantic_memories");
}
