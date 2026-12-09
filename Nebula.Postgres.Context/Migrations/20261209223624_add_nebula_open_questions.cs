using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nebula.Postgres.Context.Migrations
{
    /// <inheritdoc />
    public partial class add_nebula_open_questions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "nebula_open_questions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Workspace = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false, defaultValue: ""),
                    Question = table.Column<string>(type: "text", nullable: false),
                    Motivation = table.Column<string>(type: "text", nullable: false),
                    ClosingCriterion = table.Column<string>(type: "text", nullable: false),
                    Origin = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    Priority = table.Column<int>(type: "integer", nullable: false, defaultValue: 50),
                    EstimatedCost = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    RelatedObjectiveId = table.Column<Guid>(type: "uuid", nullable: true),
                    ResearchAuthorized = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    AuthorizedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    AuthorizedBy = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    AnswerSummary = table.Column<string>(type: "text", nullable: true),
                    QuestionHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ClosedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Version = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_nebula_open_questions", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_nebula_open_questions_RelatedObjectiveId",
                table: "nebula_open_questions",
                column: "RelatedObjectiveId");

            migrationBuilder.CreateIndex(
                name: "IX_nebula_open_questions_UserId_QuestionHash",
                table: "nebula_open_questions",
                columns: new[] { "UserId", "QuestionHash" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_nebula_open_questions_UserId_Status_UpdatedAt",
                table: "nebula_open_questions",
                columns: new[] { "UserId", "Status", "UpdatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_nebula_open_questions_UserId_Workspace_Status_Priority",
                table: "nebula_open_questions",
                columns: new[] { "UserId", "Workspace", "Status", "Priority" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "nebula_open_questions");
        }
    }
}
