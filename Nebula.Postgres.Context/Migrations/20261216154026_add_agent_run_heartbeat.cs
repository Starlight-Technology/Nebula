using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nebula.Postgres.Context.Migrations
{
    /// <inheritdoc />
    public partial class add_agent_run_heartbeat : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "InterruptedAt",
                table: "agent_runs",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LastHeartbeatAt",
                table: "agent_runs",
                type: "timestamp with time zone",
                nullable: false,
                defaultValueSql: "now()");

            migrationBuilder.CreateIndex(
                name: "IX_agent_runs_LastHeartbeatAt",
                table: "agent_runs",
                column: "LastHeartbeatAt",
                filter: "\"FinishedAt\" IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_agent_runs_LastHeartbeatAt",
                table: "agent_runs");

            migrationBuilder.DropColumn(
                name: "InterruptedAt",
                table: "agent_runs");

            migrationBuilder.DropColumn(
                name: "LastHeartbeatAt",
                table: "agent_runs");
        }
    }
}
