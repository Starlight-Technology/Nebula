using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nebula.Postgres.Context.Migrations
{
    /// <inheritdoc />
    public partial class add_nebula_memory_consolidation_metadata : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Kind",
                table: "nebula_semantic_memories",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "Sensitivity",
                table: "nebula_semantic_memories",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "SourceEpisodeIdsJson",
                table: "nebula_semantic_memories",
                type: "text",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<int>(
                name: "Sensitivity",
                table: "nebula_procedural_memories",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateIndex(
                name: "IX_nebula_semantic_memories_UserId_Sensitivity",
                table: "nebula_semantic_memories",
                columns: new[] { "UserId", "Sensitivity" });

            migrationBuilder.CreateIndex(
                name: "IX_nebula_procedural_memories_UserId_Sensitivity",
                table: "nebula_procedural_memories",
                columns: new[] { "UserId", "Sensitivity" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_nebula_semantic_memories_UserId_Sensitivity",
                table: "nebula_semantic_memories");

            migrationBuilder.DropIndex(
                name: "IX_nebula_procedural_memories_UserId_Sensitivity",
                table: "nebula_procedural_memories");

            migrationBuilder.DropColumn(
                name: "Kind",
                table: "nebula_semantic_memories");

            migrationBuilder.DropColumn(
                name: "Sensitivity",
                table: "nebula_semantic_memories");

            migrationBuilder.DropColumn(
                name: "SourceEpisodeIdsJson",
                table: "nebula_semantic_memories");

            migrationBuilder.DropColumn(
                name: "Sensitivity",
                table: "nebula_procedural_memories");
        }
    }
}
