using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nebula.Postgres.Context.Migrations
{
    /// <inheritdoc />
    public partial class add_nebula_autonomy : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ApprovedAt",
                table: "nebula_objectives",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ApprovedBy",
                table: "nebula_objectives",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AttemptCount",
                table: "nebula_objectives",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<Guid>(
                name: "ConversationId",
                table: "nebula_objectives",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DependsOnJson",
                table: "nebula_objectives",
                type: "jsonb",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<int>(
                name: "EstimatedCost",
                table: "nebula_objectives",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "InitiativeLevel",
                table: "nebula_objectives",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<Guid>(
                name: "LastRunId",
                table: "nebula_objectives",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "MaxAttempts",
                table: "nebula_objectives",
                type: "integer",
                nullable: false,
                defaultValue: 3);

            migrationBuilder.AddColumn<int>(
                name: "Priority",
                table: "nebula_objectives",
                type: "integer",
                nullable: false,
                defaultValue: 50);

            migrationBuilder.AddColumn<string>(
                name: "RiskClass",
                table: "nebula_objectives",
                type: "character varying(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "local");

            migrationBuilder.AddColumn<string>(
                name: "UserId",
                table: "nebula_objectives",
                type: "character varying(128)",
                maxLength: 128,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<Guid>(
                name: "Version",
                table: "nebula_objectives",
                type: "uuid",
                nullable: false,
                defaultValueSql: "gen_random_uuid()");

            migrationBuilder.AddColumn<string>(
                name: "WorkspaceRoot",
                table: "nebula_objectives",
                type: "character varying(2048)",
                maxLength: 2048,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "nebula_autonomy_jobs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ObjectiveId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Workspace = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    Priority = table.Column<int>(type: "integer", nullable: false),
                    Attempt = table.Column<int>(type: "integer", nullable: false),
                    LeaseOwner = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    LeaseExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    HeartbeatAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    AvailableAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    DeduplicationKey = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    RunId = table.Column<Guid>(type: "uuid", nullable: true),
                    LastError = table.Column<string>(type: "text", nullable: true),
                    MaxDurationSeconds = table.Column<int>(type: "integer", nullable: false),
                    MaxSteps = table.Column<int>(type: "integer", nullable: false),
                    MaxToolCalls = table.Column<int>(type: "integer", nullable: false),
                    MaxTokens = table.Column<long>(type: "bigint", nullable: false),
                    MaxCpuPercent = table.Column<double>(type: "double precision", nullable: false),
                    MaxMemoryMb = table.Column<long>(type: "bigint", nullable: false),
                    MaxNetworkBytes = table.Column<long>(type: "bigint", nullable: false),
                    MaxConcurrentJobs = table.Column<int>(type: "integer", nullable: false),
                    PromptTokens = table.Column<long>(type: "bigint", nullable: false),
                    CompletionTokens = table.Column<long>(type: "bigint", nullable: false),
                    NetworkBytes = table.Column<long>(type: "bigint", nullable: false),
                    ToolCalls = table.Column<int>(type: "integer", nullable: false),
                    Steps = table.Column<int>(type: "integer", nullable: false),
                    ElapsedMilliseconds = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    FinishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_nebula_autonomy_jobs", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "nebula_autonomy_notifications",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Workspace = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    Severity = table.Column<int>(type: "integer", nullable: false),
                    Title = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    Message = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    GroupKey = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    ObjectiveId = table.Column<Guid>(type: "uuid", nullable: true),
                    JobId = table.Column<Guid>(type: "uuid", nullable: true),
                    RunId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ReadAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_nebula_autonomy_notifications", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "nebula_autonomy_settings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Workspace = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                    Enabled = table.Column<bool>(type: "boolean", nullable: false),
                    Paused = table.Column<bool>(type: "boolean", nullable: false),
                    InitiativeLevel = table.Column<int>(type: "integer", nullable: false),
                    DailyMaxJobs = table.Column<int>(type: "integer", nullable: false),
                    MaxConcurrentJobs = table.Column<int>(type: "integer", nullable: false),
                    CooldownSeconds = table.Column<int>(type: "integer", nullable: false),
                    RetryBackoffSeconds = table.Column<int>(type: "integer", nullable: false),
                    MaxAttempts = table.Column<int>(type: "integer", nullable: false),
                    QuietHoursStart = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                    QuietHoursEnd = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                    TimeZoneId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false, defaultValue: "UTC"),
                    ActivityWindowsJson = table.Column<string>(type: "jsonb", nullable: false, defaultValue: "[]"),
                    BudgetMaxDurationSeconds = table.Column<int>(type: "integer", nullable: false),
                    BudgetMaxSteps = table.Column<int>(type: "integer", nullable: false),
                    BudgetMaxToolCalls = table.Column<int>(type: "integer", nullable: false),
                    BudgetMaxTokens = table.Column<long>(type: "bigint", nullable: false),
                    BudgetMaxCpuPercent = table.Column<double>(type: "double precision", nullable: false),
                    BudgetMaxMemoryMb = table.Column<long>(type: "bigint", nullable: false),
                    BudgetMaxNetworkBytes = table.Column<long>(type: "bigint", nullable: false),
                    BudgetMaxConcurrentJobs = table.Column<int>(type: "integer", nullable: false),
                    WatchEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_nebula_autonomy_settings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "nebula_watch_subscriptions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Workspace = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    Target = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                    Filter = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    Recursive = table.Column<bool>(type: "boolean", nullable: false),
                    Enabled = table.Column<bool>(type: "boolean", nullable: false),
                    DebounceSeconds = table.Column<int>(type: "integer", nullable: false),
                    PollIntervalSeconds = table.Column<int>(type: "integer", nullable: false),
                    LastFingerprint = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    LastTriggeredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastCheckedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_nebula_watch_subscriptions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "nebula_watch_events",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SubscriptionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    Fingerprint = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    Summary = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    OccurredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_nebula_watch_events", x => x.Id);
                    table.ForeignKey(
                        name: "FK_nebula_watch_events_nebula_watch_subscriptions_Subscription~",
                        column: x => x.SubscriptionId,
                        principalTable: "nebula_watch_subscriptions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_nebula_objectives_Status_Priority_DueAt",
                table: "nebula_objectives",
                columns: new[] { "Status", "Priority", "DueAt" });

            migrationBuilder.CreateIndex(
                name: "IX_nebula_objectives_UserId_Status",
                table: "nebula_objectives",
                columns: new[] { "UserId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_nebula_autonomy_jobs_DeduplicationKey",
                table: "nebula_autonomy_jobs",
                column: "DeduplicationKey",
                unique: true,
                filter: "\"Status\" NOT IN (5, 6, 7, 8)");

            migrationBuilder.CreateIndex(
                name: "IX_nebula_autonomy_jobs_ObjectiveId",
                table: "nebula_autonomy_jobs",
                column: "ObjectiveId");

            migrationBuilder.CreateIndex(
                name: "IX_nebula_autonomy_jobs_Status_AvailableAt_Priority_CreatedAt",
                table: "nebula_autonomy_jobs",
                columns: new[] { "Status", "AvailableAt", "Priority", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_nebula_autonomy_jobs_UserId_Status",
                table: "nebula_autonomy_jobs",
                columns: new[] { "UserId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_nebula_autonomy_notifications_UserId_CreatedAt",
                table: "nebula_autonomy_notifications",
                columns: new[] { "UserId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_nebula_autonomy_notifications_UserId_ReadAt",
                table: "nebula_autonomy_notifications",
                columns: new[] { "UserId", "ReadAt" });

            migrationBuilder.CreateIndex(
                name: "IX_nebula_autonomy_settings_UserId_Workspace",
                table: "nebula_autonomy_settings",
                columns: new[] { "UserId", "Workspace" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_nebula_watch_events_SubscriptionId_OccurredAt",
                table: "nebula_watch_events",
                columns: new[] { "SubscriptionId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_nebula_watch_subscriptions_UserId_Enabled",
                table: "nebula_watch_subscriptions",
                columns: new[] { "UserId", "Enabled" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "nebula_autonomy_jobs");

            migrationBuilder.DropTable(
                name: "nebula_autonomy_notifications");

            migrationBuilder.DropTable(
                name: "nebula_autonomy_settings");

            migrationBuilder.DropTable(
                name: "nebula_watch_events");

            migrationBuilder.DropTable(
                name: "nebula_watch_subscriptions");

            migrationBuilder.DropIndex(
                name: "IX_nebula_objectives_Status_Priority_DueAt",
                table: "nebula_objectives");

            migrationBuilder.DropIndex(
                name: "IX_nebula_objectives_UserId_Status",
                table: "nebula_objectives");

            migrationBuilder.DropColumn(
                name: "ApprovedAt",
                table: "nebula_objectives");

            migrationBuilder.DropColumn(
                name: "ApprovedBy",
                table: "nebula_objectives");

            migrationBuilder.DropColumn(
                name: "AttemptCount",
                table: "nebula_objectives");

            migrationBuilder.DropColumn(
                name: "ConversationId",
                table: "nebula_objectives");

            migrationBuilder.DropColumn(
                name: "DependsOnJson",
                table: "nebula_objectives");

            migrationBuilder.DropColumn(
                name: "EstimatedCost",
                table: "nebula_objectives");

            migrationBuilder.DropColumn(
                name: "InitiativeLevel",
                table: "nebula_objectives");

            migrationBuilder.DropColumn(
                name: "LastRunId",
                table: "nebula_objectives");

            migrationBuilder.DropColumn(
                name: "MaxAttempts",
                table: "nebula_objectives");

            migrationBuilder.DropColumn(
                name: "Priority",
                table: "nebula_objectives");

            migrationBuilder.DropColumn(
                name: "RiskClass",
                table: "nebula_objectives");

            migrationBuilder.DropColumn(
                name: "UserId",
                table: "nebula_objectives");

            migrationBuilder.DropColumn(
                name: "Version",
                table: "nebula_objectives");

            migrationBuilder.DropColumn(
                name: "WorkspaceRoot",
                table: "nebula_objectives");
        }
    }
}
