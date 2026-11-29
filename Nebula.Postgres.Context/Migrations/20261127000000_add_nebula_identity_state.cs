using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nebula.Postgres.Context.Migrations;

public partial class AddNebulaIdentityState : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "nebula_state",
            columns: table => new
            {
                StateKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Version = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                IdentityJson = table.Column<string>(type: "jsonb", nullable: true),
                PresenceJson = table.Column<string>(type: "jsonb", nullable: true),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
            },
            constraints: table => table.PrimaryKey("PK_nebula_state", x => x.StateKey));

        migrationBuilder.CreateTable(
            name: "nebula_state_audit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Kind = table.Column<int>(type: "integer", nullable: false),
                OccurredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                Source = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                ContextId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true)
            },
            constraints: table => table.PrimaryKey("PK_nebula_state_audit", x => x.Id));

        migrationBuilder.CreateTable(
            name: "nebula_objectives",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Title = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                Origin = table.Column<int>(type: "integer", nullable: false),
                Status = table.Column<int>(type: "integer", nullable: false),
                SuccessCriteria = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                DueAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table => table.PrimaryKey("PK_nebula_objectives", x => x.Id));

        migrationBuilder.Sql("INSERT INTO nebula_state (\"StateKey\") VALUES ('default') ON CONFLICT (\"StateKey\") DO NOTHING;");

        migrationBuilder.CreateIndex(
            name: "IX_nebula_state_audit_OccurredAt",
            table: "nebula_state_audit",
            column: "OccurredAt");

        migrationBuilder.CreateIndex(
            name: "IX_nebula_objectives_CreatedAt",
            table: "nebula_objectives",
            column: "CreatedAt");

        migrationBuilder.CreateIndex(
            name: "IX_nebula_objectives_Origin_Status",
            table: "nebula_objectives",
            columns: new[] { "Origin", "Status" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "nebula_state_audit");
        migrationBuilder.DropTable(name: "nebula_objectives");
        migrationBuilder.DropTable(name: "nebula_state");
    }
}
