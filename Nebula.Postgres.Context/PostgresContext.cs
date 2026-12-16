using Microsoft.EntityFrameworkCore;
using Nebula.Postgres.Context.Entities;

namespace Nebula.Postgres.Context;

public class PostgresContext : DbContext
{
    public PostgresContext(DbContextOptions<PostgresContext> options) : base(options)
    {
    }

    public DbSet<Request> Requests { get; set; } = null!;
    public DbSet<StoredCommand> Commands { get; set; } = null!;
    public DbSet<CommandVerification> CommandVerifications { get; set; } = null!;
    public DbSet<ConversationMessage> ConversationMessages { get; set; } = null!;
    public DbSet<ConversationState> ConversationStates { get; set; } = null!;
    public DbSet<KnowledgeItem> KnowledgeItems { get; set; } = null!;
    public DbSet<KnowledgeExperiment> KnowledgeExperiments { get; set; } = null!;
    public DbSet<KnowledgeSource> KnowledgeSources { get; set; } = null!;
    public DbSet<KnowledgeFact> KnowledgeFacts { get; set; } = null!;
    public DbSet<FetchedPageCache> FetchedPageCaches { get; set; } = null!;
    public DbSet<MlModelArtifact> MlModelArtifacts { get; set; } = null!;
    public DbSet<AgentRunEntity> AgentRuns { get; set; } = null!;
    public DbSet<AgentStepRecordEntity> AgentStepRecords { get; set; } = null!;
    public DbSet<AgentArtifactEntity> AgentArtifacts { get; set; } = null!;
    public DbSet<AgentApprovalEntity> AgentApprovals { get; set; } = null!;
    public DbSet<WorkspaceMemoryEntry> WorkspaceMemoryEntries { get; set; } = null!;
    public DbSet<UserMemoryEntry> UserMemoryEntries { get; set; } = null!;
    public DbSet<SandboxSettingsEntity> SandboxSettings { get; set; } = null!;
    public DbSet<NebulaCredentialEntity> NebulaCredentials { get; set; } = null!;
    public DbSet<NebulaStateEntity> NebulaStates { get; set; } = null!;
    public DbSet<NebulaStateAuditEntity> NebulaStateAudit { get; set; } = null!;
    public DbSet<NebulaObjectiveEntity> NebulaObjectives { get; set; } = null!;
    public DbSet<NebulaEpisodeEntity> NebulaEpisodes { get; set; } = null!;
    public DbSet<NebulaEpisodeCorrectionEntity> NebulaEpisodeCorrections { get; set; } = null!;
    public DbSet<NebulaSemanticMemoryEntity> NebulaSemanticMemories { get; set; } = null!;
    public DbSet<NebulaProceduralMemoryEntity> NebulaProceduralMemories { get; set; } = null!;
    public DbSet<NebulaAutonomyJobEntity> NebulaAutonomyJobs { get; set; } = null!;
    public DbSet<NebulaAutonomySettingsEntity> NebulaAutonomySettings { get; set; } = null!;
    public DbSet<NebulaAutonomyNotificationEntity> NebulaAutonomyNotifications { get; set; } = null!;
    public DbSet<NebulaWatchSubscriptionEntity> NebulaWatchSubscriptions { get; set; } = null!;
    public DbSet<NebulaWatchEventEntity> NebulaWatchEvents { get; set; } = null!;
    public DbSet<NebulaOpenQuestionEntity> NebulaOpenQuestions { get; set; } = null!;
    public DbSet<NebulaFeedbackEntity> NebulaFeedback { get; set; } = null!;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<Request>(b =>
        {
            b.ToTable("requests");
            b.HasKey(x => x.Id);
            b.Property(x => x.Prompt).IsRequired();
            b.Property(x => x.Classification).IsRequired();
            b.Property(x => x.Response);
            b.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
            b.Property(x => x.UpdatedAt).HasDefaultValueSql("now()");
        });

        modelBuilder.Entity<StoredCommand>(b =>
        {
            b.ToTable("commands");
            b.HasKey(x => x.Id);
            b.Property(x => x.Objective).IsRequired();
            b.Property(x => x.Command).IsRequired();
            b.Property(x => x.OsType).IsRequired();
            b.Property(x => x.Executed).HasDefaultValue(false);
            b.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
            b.Property(x => x.UpdatedAt).HasDefaultValueSql("now()");

            b.HasOne(x => x.Request)
                .WithMany(r => r.Commands)
                .HasForeignKey(x => x.RequestId)
                .OnDelete(DeleteBehavior.Cascade);

            b.HasIndex(x => x.RequestId);
            b.HasIndex(x => x.OsType);
            b.HasIndex(x => x.Executed);
            b.HasIndex(x => x.CreatedAt);
        });

        modelBuilder.Entity<CommandVerification>(b =>
        {
            b.ToTable("command_verifications");
            b.HasKey(x => x.Id);
            b.Property(x => x.IsCorrect).IsRequired();
            b.Property(x => x.IsSafe).IsRequired();
            b.Property(x => x.CreatedAt).HasDefaultValueSql("now()");

            b.HasOne(x => x.Command)
                .WithMany()
                .HasForeignKey(x => x.CommandId)
                .OnDelete(DeleteBehavior.Cascade);

            b.HasIndex(x => x.CommandId);
            b.HasIndex(x => x.CreatedAt);
        });

        modelBuilder.Entity<ConversationMessage>(b =>
        {
            b.ToTable("conversation_messages");
            b.HasKey(x => x.Id);
            b.Property(x => x.Role).IsRequired();
            b.Property(x => x.Content).IsRequired();
            b.Property(x => x.CreatedAt).HasDefaultValueSql("now()");

            b.HasIndex(x => x.ConversationId);
            b.HasIndex(x => x.CreatedAt);
            b.HasIndex(x => new { x.ConversationId, x.CreatedAt });
        });

        modelBuilder.Entity<ConversationState>(b =>
        {
            b.ToTable("conversation_states");
            b.HasKey(x => x.ConversationId);
            b.Property(x => x.Summary);
            b.Property(x => x.CurrentGoal);
            b.Property(x => x.CurrentPlan);
            b.Property(x => x.UpdatedAt).HasDefaultValueSql("now()");

            b.HasIndex(x => x.UpdatedAt);
        });

        modelBuilder.Entity<KnowledgeItem>(b =>
        {
            b.ToTable("knowledge_items");
            b.HasKey(x => x.Id);
            b.Property(x => x.Domain).HasConversion<string>().IsRequired();
            b.Property(x => x.Kind).HasConversion<string>().IsRequired();
            b.Property(x => x.Topic).IsRequired();
            b.Property(x => x.Title).IsRequired();
            b.Property(x => x.Content).IsRequired();
            b.Property(x => x.Summary).IsRequired();
            b.Property(x => x.Examples).IsRequired();
            b.Property(x => x.Warnings).IsRequired();
            b.Property(x => x.Tags).IsRequired();
            b.Property(x => x.SourceUrl).IsRequired();
            b.Property(x => x.SourceType).HasConversion<string>().IsRequired();
            b.Property(x => x.SourceName).IsRequired();
            b.Property(x => x.RiskLevel).HasConversion<string>().IsRequired();
            b.Property(x => x.Hash).IsRequired();
            b.Property(x => x.ValidationNotes).IsRequired();
            b.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
            b.Property(x => x.UpdatedAt).HasDefaultValueSql("now()");
            b.Property(x => x.LastSeenAt).HasDefaultValueSql("now()");

            b.HasIndex(x => x.Domain);
            b.HasIndex(x => x.Topic);
            b.HasIndex(x => x.FinalScore);
            b.HasIndex(x => x.Hash);
        });

        modelBuilder.Entity<KnowledgeExperiment>(b =>
        {
            b.ToTable("knowledge_experiments");
            b.HasKey(x => x.Id);
            b.Property(x => x.VerificationKind)
                .HasConversion<string>()
                .IsRequired();
            b.Property(x => x.EvidenceHash).IsRequired();
            b.Property(x => x.FailureReason);
            b.Property(x => x.ErrorCategory);
            b.Property(x => x.ResolvedCommand);
            b.Property(x => x.EnvironmentFingerprint);
            b.Property(x => x.RetryCount).HasDefaultValue(0);
            b.Property(x => x.OriginalExperimentId);
            b.Property(x => x.CreatedAt).HasDefaultValueSql("now()");

            b.HasOne(x => x.KnowledgeItem)
                .WithMany(x => x.Experiments)
                .HasForeignKey(x => x.KnowledgeItemId)
                .OnDelete(DeleteBehavior.Cascade);

            b.HasIndex(x => x.KnowledgeItemId);
        });

        modelBuilder.Entity<KnowledgeSource>(b =>
        {
            b.ToTable("knowledge_sources");
            b.HasKey(x => x.Id);
            b.Property(x => x.Url).IsRequired();
            b.Property(x => x.Title).IsRequired();
            b.Property(x => x.Publisher).IsRequired();
            b.Property(x => x.ProviderName).IsRequired();
            b.Property(x => x.SourceType).HasConversion<string>().IsRequired();
            b.Property(x => x.ExtractedContent).IsRequired();
            b.Property(x => x.RetrievedAt).HasDefaultValueSql("now()");

            b.HasOne(x => x.KnowledgeItem)
                .WithMany(x => x.Sources)
                .HasForeignKey(x => x.KnowledgeItemId)
                .OnDelete(DeleteBehavior.Cascade);

            b.HasIndex(x => x.KnowledgeItemId);
            b.HasIndex(x => x.Url);
        });

        modelBuilder.Entity<KnowledgeFact>(b =>
        {
            b.ToTable("knowledge_facts");
            b.HasKey(x => x.Id);
            b.Property(x => x.Fact).IsRequired();
            b.Property(x => x.SourceUrl).IsRequired();

            b.HasOne(x => x.KnowledgeItem)
                .WithMany(x => x.Facts)
                .HasForeignKey(x => x.KnowledgeItemId)
                .OnDelete(DeleteBehavior.Cascade);

            b.HasIndex(x => x.KnowledgeItemId);
            b.HasIndex(x => x.SourceUrl);
        });

        modelBuilder.Entity<FetchedPageCache>(b =>
        {
            b.ToTable("fetched_page_cache");
            b.HasKey(x => x.Url);
            b.Property(x => x.Url).IsRequired();
            b.Property(x => x.Html).IsRequired();
            b.Property(x => x.HtmlHash).IsRequired();
            b.HasIndex(x => x.ExpiresAt);
        });

        modelBuilder.Entity<MlModelArtifact>(b =>
        {
            b.ToTable("ml_model_artifacts");
            b.HasKey(x => x.Id);
            b.Property(x => x.Name).HasMaxLength(200).IsRequired();
            b.Property(x => x.ModelData).HasColumnType("bytea").IsRequired();
            b.Property(x => x.SchemaJson).HasColumnType("jsonb");
            b.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
            b.Property(x => x.IsActive).HasDefaultValue(false);

            b.HasIndex(x => new { x.Name, x.Version }).IsUnique();
            b.HasIndex(x => x.Name)
                .IsUnique()
                .HasFilter("\"IsActive\" = TRUE");
        });

        modelBuilder.Entity<AgentRunEntity>(b =>
        {
            b.ToTable("agent_runs");
            b.HasKey(x => x.Id);
            b.Property(x => x.ConversationId).IsRequired();
            b.Property(x => x.RequestId).IsRequired();
            b.Property(x => x.Prompt).IsRequired();
            b.Property(x => x.ModelName).IsRequired();
            b.Property(x => x.Status).IsRequired();
            b.Property(x => x.Response);
            b.Property(x => x.CurrentPlan);
            b.Property(x => x.WorkspaceRoot);
            b.Property(x => x.ParentRunId);
            b.Property(x => x.LastHeartbeatAt).HasDefaultValueSql("now()");
            b.Property(x => x.InterruptedAt).IsConcurrencyToken();
            b.HasIndex(x => x.LastHeartbeatAt).HasFilter("\"FinishedAt\" IS NULL");
            b.Property(x => x.IsCancelled).HasDefaultValue(false);
            b.Property(x => x.StartedAt).HasDefaultValueSql("now()");

            b.HasIndex(x => x.ConversationId);
            b.HasIndex(x => x.StartedAt);
            b.HasIndex(x => x.ParentRunId);
        });

        modelBuilder.Entity<AgentStepRecordEntity>(b =>
        {
            b.ToTable("agent_step_records");
            b.HasKey(x => x.Id);
            b.Property(x => x.RunId).IsRequired();
            b.Property(x => x.Step).IsRequired();
            b.Property(x => x.Attempt).IsRequired();
            b.Property(x => x.OperationKind).IsRequired();
            b.Property(x => x.Objective).IsRequired();
            b.Property(x => x.Command);
            b.Property(x => x.WorkingDirectory);
            b.Property(x => x.TargetPath);
            b.Property(x => x.ExitCode);
            b.Property(x => x.Success).IsRequired();
            b.Property(x => x.StandardOutput);
            b.Property(x => x.StandardError);
            b.Property(x => x.Shell);
            b.Property(x => x.SafetyDecision);
            b.Property(x => x.ApprovedByUser).HasDefaultValue(false);
            b.Property(x => x.AutoApproved).HasDefaultValue(false);

            b.HasOne(x => x.Run)
                .WithMany(r => r.Steps)
                .HasForeignKey(x => x.RunId)
                .OnDelete(DeleteBehavior.Cascade);

            b.HasIndex(x => x.RunId);
        });

        modelBuilder.Entity<AgentArtifactEntity>(b =>
        {
            b.ToTable("agent_artifacts");
            b.HasKey(x => x.Id);
            b.Property(x => x.RunId).IsRequired();
            b.Property(x => x.Name).IsRequired();
            b.Property(x => x.Path);
            b.Property(x => x.ContentHash);
            b.Property(x => x.CreatedAt).HasDefaultValueSql("now()");

            b.HasOne(x => x.Run)
                .WithMany(r => r.Artifacts)
                .HasForeignKey(x => x.RunId)
                .OnDelete(DeleteBehavior.Cascade);

            b.HasIndex(x => x.RunId);
        });

        modelBuilder.Entity<AgentApprovalEntity>(b =>
        {
            b.ToTable("agent_approvals");
            b.HasKey(x => x.Id);
            b.Property(x => x.RunId).IsRequired();
            b.Property(x => x.StepId).IsRequired();
            b.Property(x => x.Objective).IsRequired();
            b.Property(x => x.Command);
            b.Property(x => x.Decision);
            b.Property(x => x.ApprovedByUser).HasDefaultValue(false);
            b.Property(x => x.AutoApproved).HasDefaultValue(false);
            b.Property(x => x.CreatedAt).HasDefaultValueSql("now()");

            b.HasOne(x => x.Run)
                .WithMany(r => r.Approvals)
                .HasForeignKey(x => x.RunId)
                .OnDelete(DeleteBehavior.Cascade);

            b.HasIndex(x => x.RunId);
        });

        modelBuilder.Entity<WorkspaceMemoryEntry>(b =>
        {
            b.ToTable("workspace_memory");
            b.HasKey(x => x.Id);
            b.Property(x => x.Workspace).IsRequired().HasMaxLength(1024);
            b.Property(x => x.Kind).IsRequired();
            b.Property(x => x.Key).IsRequired().HasMaxLength(512);
            b.Property(x => x.Value).IsRequired().HasMaxLength(2048);
            b.Property(x => x.Evidence);
            b.Property(x => x.CreatedAt).HasDefaultValueSql("now()");

            b.HasIndex(x => new { x.Workspace, x.Kind, x.Key })
                .IsUnique();
            b.HasIndex(x => new { x.Workspace, x.CreatedAt });
        });

        modelBuilder.Entity<UserMemoryEntry>(b =>
        {
            b.ToTable("user_memory");
            b.HasKey(x => x.Id);
            b.Property(x => x.UserId).IsRequired().HasMaxLength(256);
            b.Property(x => x.Kind).IsRequired();
            b.Property(x => x.Key).IsRequired().HasMaxLength(256);
            b.Property(x => x.Value).IsRequired().HasMaxLength(4000);
            b.Property(x => x.UpdatedAt).HasDefaultValueSql("now()");

            b.HasIndex(x => new { x.UserId, x.Kind, x.Key })
                .IsUnique();
            b.HasIndex(x => new { x.UserId, x.UpdatedAt });
        });

        modelBuilder.Entity<SandboxSettingsEntity>(b =>
        {
            b.ToTable("sandbox_settings");
            b.HasKey(x => x.Id);
            b.Property(x => x.UserId).IsRequired().HasMaxLength(256);
            b.Property(x => x.Workspace).IsRequired().HasMaxLength(1024);
            b.Property(x => x.Mode).IsRequired();
            b.Property(x => x.Image).IsRequired().HasMaxLength(512);
            b.Property(x => x.MemoryLimitMb).IsRequired();
            b.Property(x => x.CpuLimit).IsRequired();
            b.Property(x => x.UpdatedAt).HasDefaultValueSql("now()");

            b.HasIndex(x => new { x.UserId, x.Workspace })
                .IsUnique();
        });

        modelBuilder.Entity<NebulaCredentialEntity>(b =>
        {
            b.ToTable("nebula_credentials");
            b.HasKey(x => x.Id);
            b.Property(x => x.UserId).IsRequired().HasMaxLength(128);
            b.Property(x => x.Name).IsRequired().HasMaxLength(128);
            b.Property(x => x.Kind).IsRequired();
            b.Property(x => x.Reference).IsRequired().HasMaxLength(64);
            b.Property(x => x.ScopesJson).IsRequired().HasColumnType("jsonb");
            b.Property(x => x.Nonce).IsRequired().HasColumnType("bytea");
            b.Property(x => x.Ciphertext).IsRequired().HasColumnType("bytea");
            b.Property(x => x.Tag).IsRequired().HasColumnType("bytea");
            b.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
            b.Property(x => x.UpdatedAt).HasDefaultValueSql("now()");

            b.HasIndex(x => new { x.UserId, x.Reference }).IsUnique();
            b.HasIndex(x => new { x.UserId, x.Name }).IsUnique();
        });

        modelBuilder.Entity<NebulaStateEntity>(b =>
        {
            b.ToTable("nebula_state");
            b.HasKey(x => x.StateKey);
            b.Property(x => x.StateKey).HasMaxLength(64);
            b.Property(x => x.Version).IsConcurrencyToken().HasDefaultValueSql("gen_random_uuid()");
            b.Property(x => x.IdentityJson).HasColumnType("jsonb");
            b.Property(x => x.PresenceJson).HasColumnType("jsonb");
            b.Property(x => x.UpdatedAt).HasDefaultValueSql("now()");
        });

        modelBuilder.Entity<NebulaStateAuditEntity>(b =>
        {
            b.ToTable("nebula_state_audit");
            b.HasKey(x => x.Id);
            b.Property(x => x.Kind).IsRequired();
            b.Property(x => x.OccurredAt).IsRequired();
            b.Property(x => x.Source).IsRequired().HasMaxLength(128);
            b.Property(x => x.ContextId).HasMaxLength(128);
            b.HasIndex(x => x.OccurredAt);
        });

        modelBuilder.Entity<NebulaObjectiveEntity>(b =>
        {
            b.ToTable("nebula_objectives");
            b.HasKey(x => x.Id);
            b.Property(x => x.Title).IsRequired().HasMaxLength(256);
            b.Property(x => x.Origin).IsRequired();
            b.Property(x => x.Status).IsRequired();
            b.Property(x => x.SuccessCriteria).IsRequired().HasMaxLength(2000);
            b.Property(x => x.CreatedAt).IsRequired();
            b.Property(x => x.Priority).IsRequired().HasDefaultValue(50);
            b.Property(x => x.DependsOnJson).IsRequired().HasColumnType("jsonb").HasDefaultValue("[]");
            b.Property(x => x.EstimatedCost).IsRequired().HasDefaultValue(0);
            b.Property(x => x.WorkspaceRoot).HasMaxLength(2048);
            b.Property(x => x.InitiativeLevel).IsRequired().HasDefaultValue(0);
            b.Property(x => x.RiskClass).IsRequired().HasMaxLength(64).HasDefaultValue("local");
            b.Property(x => x.MaxAttempts).IsRequired().HasDefaultValue(3);
            b.Property(x => x.AttemptCount).IsRequired().HasDefaultValue(0);
            b.Property(x => x.ApprovedBy).HasMaxLength(128);
            b.Property(x => x.Version).IsConcurrencyToken().HasDefaultValueSql("gen_random_uuid()");
            b.Property(x => x.UserId).IsRequired().HasMaxLength(128).HasDefaultValue("");
            b.HasIndex(x => x.CreatedAt);
            b.HasIndex(x => new { x.UserId, x.Status });
            b.HasIndex(x => new { x.Origin, x.Status });
            b.HasIndex(x => new { x.Status, x.Priority, x.DueAt });
        });

        modelBuilder.Entity<NebulaAutonomyJobEntity>(b =>
        {
            b.ToTable("nebula_autonomy_jobs");
            b.HasKey(x => x.Id);
            b.Property(x => x.UserId).IsRequired().HasMaxLength(128);
            b.Property(x => x.Workspace).IsRequired().HasMaxLength(2048);
            b.Property(x => x.Status).IsRequired();
            b.Property(x => x.Priority).IsRequired();
            b.Property(x => x.Attempt).IsRequired();
            b.Property(x => x.LeaseOwner).HasMaxLength(128);
            b.Property(x => x.DeduplicationKey).IsRequired().HasMaxLength(256);
            b.Property(x => x.LastError).HasColumnType("text");
            b.Property(x => x.CreatedAt).IsRequired();
            b.HasIndex(x => new { x.Status, x.AvailableAt, x.Priority, x.CreatedAt });
            b.HasIndex(x => new { x.UserId, x.Status });
            b.HasIndex(x => x.ObjectiveId);
            b.HasIndex(x => x.DeduplicationKey)
                .IsUnique()
                .HasFilter("\"Status\" NOT IN (5, 6, 7, 8)");
        });

        modelBuilder.Entity<NebulaAutonomySettingsEntity>(b =>
        {
            b.ToTable("nebula_autonomy_settings");
            b.HasKey(x => x.Id);
            b.Property(x => x.UserId).IsRequired().HasMaxLength(128);
            b.Property(x => x.Workspace).IsRequired().HasMaxLength(2048);
            b.Property(x => x.TimeZoneId).IsRequired().HasMaxLength(128).HasDefaultValue("UTC");
            b.Property(x => x.ActivityWindowsJson).IsRequired().HasColumnType("jsonb").HasDefaultValue("[]");
            b.Property(x => x.MutedNotificationKindsJson).IsRequired().HasColumnType("jsonb").HasDefaultValue("[]");
            b.Property(x => x.UpdatedAt).IsRequired().HasDefaultValueSql("now()");
            b.HasIndex(x => new { x.UserId, x.Workspace }).IsUnique();
        });

        modelBuilder.Entity<NebulaAutonomyNotificationEntity>(b =>
        {
            b.ToTable("nebula_autonomy_notifications");
            b.HasKey(x => x.Id);
            b.Property(x => x.UserId).IsRequired().HasMaxLength(128);
            b.Property(x => x.Workspace).IsRequired().HasMaxLength(2048);
            b.Property(x => x.Kind).IsRequired();
            b.Property(x => x.Severity).IsRequired();
            b.Property(x => x.Title).IsRequired().HasMaxLength(256);
            b.Property(x => x.Message).IsRequired().HasMaxLength(4000);
            b.Property(x => x.GroupKey).HasMaxLength(256);
            b.Property(x => x.CreatedAt).IsRequired();
            b.HasIndex(x => new { x.UserId, x.CreatedAt });
            b.HasIndex(x => new { x.UserId, x.ReadAt });
        });

        modelBuilder.Entity<NebulaWatchSubscriptionEntity>(b =>
        {
            b.ToTable("nebula_watch_subscriptions");
            b.HasKey(x => x.Id);
            b.Property(x => x.UserId).IsRequired().HasMaxLength(128);
            b.Property(x => x.Workspace).IsRequired().HasMaxLength(2048);
            b.Property(x => x.Kind).IsRequired();
            b.Property(x => x.Target).IsRequired().HasMaxLength(2048);
            b.Property(x => x.Filter).HasMaxLength(512);
            b.Property(x => x.LastFingerprint).HasMaxLength(256);
            b.Property(x => x.CreatedAt).IsRequired();
            b.HasIndex(x => new { x.UserId, x.Enabled });
        });

        modelBuilder.Entity<NebulaWatchEventEntity>(b =>
        {
            b.ToTable("nebula_watch_events");
            b.HasKey(x => x.Id);
            b.Property(x => x.SubscriptionId).IsRequired();
            b.Property(x => x.Kind).IsRequired();
            b.Property(x => x.Fingerprint).IsRequired().HasMaxLength(256);
            b.Property(x => x.Summary).IsRequired().HasMaxLength(2000);
            b.Property(x => x.OccurredAt).IsRequired();
            b.HasIndex(x => new { x.SubscriptionId, x.OccurredAt });
            b.HasOne<NebulaWatchSubscriptionEntity>()
                .WithMany()
                .HasForeignKey(x => x.SubscriptionId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<NebulaEpisodeEntity>(b =>
        {
            b.ToTable("nebula_episodes");
            b.HasKey(x => x.Id);
            b.Property(x => x.UserId).IsRequired().HasMaxLength(128);
            b.Property(x => x.ConversationId).IsRequired();
            b.Property(x => x.RunId).IsRequired();
            b.Property(x => x.OccurredAt).IsRequired();
            b.Property(x => x.Workspace).IsRequired().HasMaxLength(2048);
            b.Property(x => x.Objective).IsRequired().HasMaxLength(2000);
            b.Property(x => x.Action).IsRequired().HasMaxLength(4000);
            b.Property(x => x.Observation).IsRequired().HasMaxLength(4000);
            b.Property(x => x.Outcome).IsRequired().HasMaxLength(2000);
            b.Property(x => x.ParticipantsJson).IsRequired().HasColumnType("jsonb");
            b.Property(x => x.EvidenceJson).IsRequired().HasColumnType("jsonb");
            b.Property(x => x.Confidence).IsRequired();
            b.Property(x => x.Provenance).IsRequired().HasMaxLength(256);
            b.HasIndex(x => new { x.UserId, x.OccurredAt });
            b.HasIndex(x => new { x.UserId, x.ConversationId, x.OccurredAt });
            b.HasIndex(x => new { x.UserId, x.Workspace, x.OccurredAt });
            b.HasIndex(x => x.ExpiresAt);
        });

        modelBuilder.Entity<NebulaEpisodeCorrectionEntity>(b =>
        {
            b.ToTable("nebula_episode_corrections");
            b.HasKey(x => x.Id);
            b.Property(x => x.UserId).IsRequired().HasMaxLength(128);
            b.Property(x => x.EpisodeId).IsRequired();
            b.Property(x => x.Version).IsRequired();
            b.Property(x => x.PreviousAction).IsRequired().HasMaxLength(4000);
            b.Property(x => x.PreviousOutcome).IsRequired().HasMaxLength(2000);
            b.Property(x => x.PreviousProvenance).IsRequired().HasMaxLength(256);
            b.Property(x => x.CorrectedAction).IsRequired().HasMaxLength(4000);
            b.Property(x => x.CorrectedOutcome).IsRequired().HasMaxLength(2000);
            b.Property(x => x.CorrectedProvenance).IsRequired().HasMaxLength(256);
            b.Property(x => x.CorrectedAt).IsRequired();
            b.Property(x => x.Source).IsRequired().HasMaxLength(128);
            b.Property(x => x.InvalidatedMemoriesJson).IsRequired().HasColumnType("jsonb");
            b.HasOne<NebulaEpisodeEntity>()
                .WithMany()
                .HasForeignKey(x => x.EpisodeId)
                .OnDelete(DeleteBehavior.Cascade);
            b.HasIndex(x => new { x.UserId, x.EpisodeId, x.CorrectedAt });
            b.HasIndex(x => new { x.UserId, x.EpisodeId, x.Version }).IsUnique();
        });

        modelBuilder.Entity<NebulaSemanticMemoryEntity>(b =>
        {
            b.ToTable("nebula_semantic_memories");
            b.HasKey(x => x.Id);
            b.Property(x => x.UserId).IsRequired().HasMaxLength(128);
            b.Property(x => x.Scope).IsRequired().HasMaxLength(2048);
            b.Property(x => x.Key).IsRequired().HasMaxLength(128);
            b.Property(x => x.Statement).IsRequired().HasMaxLength(2000);
            b.Property(x => x.SourceEpisodeId).IsRequired();
            b.Property(x => x.Provenance).IsRequired().HasMaxLength(256);
            b.Property(x => x.Confidence).IsRequired();
            b.Property(x => x.Status).IsRequired();
            b.Property(x => x.Kind).IsRequired().HasDefaultValue(0);
            b.Property(x => x.Sensitivity).IsRequired().HasDefaultValue(0);
            b.Property(x => x.SourceEpisodeIdsJson).IsRequired().HasDefaultValue("[]");
            b.Property(x => x.CreatedAt).IsRequired();
            b.HasIndex(x => new { x.UserId, x.Scope, x.Key }).IsUnique();
            b.HasIndex(x => new { x.UserId, x.Status, x.CreatedAt });
            b.HasIndex(x => new { x.UserId, x.Sensitivity });
            b.HasIndex(x => x.SourceEpisodeId);
            b.HasIndex(x => x.LastValidatedAt);
        });

        modelBuilder.Entity<NebulaOpenQuestionEntity>(b =>
        {
            b.ToTable("nebula_open_questions");
            b.HasKey(x => x.Id);
            b.Property(x => x.UserId).IsRequired().HasMaxLength(128);
            b.Property(x => x.Workspace).IsRequired().HasMaxLength(2048).HasDefaultValue("");
            b.Property(x => x.Question).IsRequired().HasColumnType("text");
            b.Property(x => x.Motivation).IsRequired().HasColumnType("text");
            b.Property(x => x.ClosingCriterion).IsRequired().HasColumnType("text");
            b.Property(x => x.Origin).IsRequired();
            b.Property(x => x.Status).IsRequired();
            b.Property(x => x.Priority).IsRequired().HasDefaultValue(50);
            b.Property(x => x.EstimatedCost).IsRequired().HasDefaultValue(0);
            b.Property(x => x.ResearchAuthorized).IsRequired().HasDefaultValue(false);
            b.Property(x => x.AuthorizedBy).HasMaxLength(128);
            b.Property(x => x.AnswerSummary).HasColumnType("text");
            b.Property(x => x.QuestionHash).IsRequired().HasMaxLength(64);
            b.Property(x => x.CreatedAt).IsRequired();
            b.Property(x => x.UpdatedAt).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken().HasDefaultValueSql("gen_random_uuid()");
            b.HasIndex(x => new { x.UserId, x.QuestionHash }).IsUnique();
            b.HasIndex(x => new { x.UserId, x.Workspace, x.Status, x.Priority });
            b.HasIndex(x => new { x.UserId, x.Status, x.UpdatedAt });
            b.HasIndex(x => x.RelatedObjectiveId);
        });

        modelBuilder.Entity<NebulaFeedbackEntity>(b =>
        {
            b.ToTable("nebula_feedback");
            b.HasKey(x => x.Id);
            b.Property(x => x.UserId).IsRequired().HasMaxLength(128);
            b.Property(x => x.TargetKind).IsRequired();
            b.Property(x => x.TargetId).IsRequired();
            b.Property(x => x.Action).IsRequired();
            b.Property(x => x.Comment).HasMaxLength(1000);
            b.Property(x => x.Correction).HasMaxLength(4000);
            b.Property(x => x.CreatedAt).IsRequired();
            b.Property(x => x.AppliedEffect).HasMaxLength(512);
            b.HasIndex(x => new { x.UserId, x.CreatedAt });
            b.HasIndex(x => new { x.UserId, x.TargetKind, x.TargetId });
        });

        modelBuilder.Entity<NebulaProceduralMemoryEntity>(b =>
        {
            b.ToTable("nebula_procedural_memories");
            b.HasKey(x => x.Id);
            b.Property(x => x.UserId).IsRequired().HasMaxLength(128);
            b.Property(x => x.Workspace).IsRequired().HasMaxLength(2048);
            b.Property(x => x.Key).IsRequired().HasMaxLength(128);
            b.Property(x => x.Name).IsRequired().HasMaxLength(256);
            b.Property(x => x.PreconditionsJson).IsRequired().HasColumnType("jsonb");
            b.Property(x => x.StepsJson).IsRequired().HasColumnType("jsonb");
            b.Property(x => x.Risk).IsRequired();
            b.Property(x => x.RiskNotesJson).IsRequired().HasColumnType("jsonb");
            b.Property(x => x.Version).IsRequired();
            b.Property(x => x.SourceEpisodeIdsJson).IsRequired().HasColumnType("jsonb");
            b.Property(x => x.EvidenceJson).IsRequired().HasColumnType("jsonb");
            b.Property(x => x.Confidence).IsRequired();
            b.Property(x => x.Status).IsRequired();
            b.Property(x => x.Sensitivity).IsRequired().HasDefaultValue(0);
            b.Property(x => x.CreatedAt).IsRequired();
            b.HasIndex(x => new { x.UserId, x.Workspace, x.Key }).IsUnique();
            b.HasIndex(x => new { x.UserId, x.Status, x.CreatedAt });
            b.HasIndex(x => new { x.UserId, x.Sensitivity });
            b.HasIndex(x => x.LastValidatedAt);
        });
    }
}
