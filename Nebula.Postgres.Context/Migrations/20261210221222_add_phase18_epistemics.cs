using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nebula.Postgres.Context.Migrations
{
    /// <inheritdoc />
    public partial class add_phase18_epistemics : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ClaimKind",
                table: "knowledge_facts",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "Conclusion",
                table: "knowledge_experiments",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Environment",
                table: "knowledge_experiments",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Hypothesis",
                table: "knowledge_experiments",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Isolated",
                table: "knowledge_experiments",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "Procedure",
                table: "knowledge_experiments",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Reproducibility",
                table: "knowledge_experiments",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Result",
                table: "knowledge_experiments",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Variables",
                table: "knowledge_experiments",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "nebula_feedback",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    TargetKind = table.Column<int>(type: "integer", nullable: false),
                    TargetId = table.Column<Guid>(type: "uuid", nullable: false),
                    Action = table.Column<int>(type: "integer", nullable: false),
                    Comment = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Correction = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    AppliedEffect = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_nebula_feedback", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_nebula_feedback_UserId_CreatedAt",
                table: "nebula_feedback",
                columns: new[] { "UserId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_nebula_feedback_UserId_TargetKind_TargetId",
                table: "nebula_feedback",
                columns: new[] { "UserId", "TargetKind", "TargetId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "nebula_feedback");

            migrationBuilder.DropColumn(
                name: "ClaimKind",
                table: "knowledge_facts");

            migrationBuilder.DropColumn(
                name: "Conclusion",
                table: "knowledge_experiments");

            migrationBuilder.DropColumn(
                name: "Environment",
                table: "knowledge_experiments");

            migrationBuilder.DropColumn(
                name: "Hypothesis",
                table: "knowledge_experiments");

            migrationBuilder.DropColumn(
                name: "Isolated",
                table: "knowledge_experiments");

            migrationBuilder.DropColumn(
                name: "Procedure",
                table: "knowledge_experiments");

            migrationBuilder.DropColumn(
                name: "Reproducibility",
                table: "knowledge_experiments");

            migrationBuilder.DropColumn(
                name: "Result",
                table: "knowledge_experiments");

            migrationBuilder.DropColumn(
                name: "Variables",
                table: "knowledge_experiments");
        }
    }
}
