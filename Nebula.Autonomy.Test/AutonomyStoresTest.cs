using Nebula.Core.Autonomy;
using Nebula.Services.Autonomy;

namespace Nebula.Autonomy.Test;

public sealed class AutonomyStoresTest
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Worker_ids_are_stable_per_instance_and_distinct_on_the_same_host()
    {
        var options = new AutonomyOptions { WorkerId = " " };
        var id = options.WorkerId;
        Assert.False(string.IsNullOrWhiteSpace(id));
        Assert.Equal(id, options.WorkerId);
        Assert.NotEqual(id, new AutonomyOptions().WorkerId);
        options.WorkerId = " worker-1 ";
        Assert.Equal("worker-1", options.WorkerId);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.WorkerId = new string('a', 129));
    }

    [Fact]
    public async Task Expired_lease_cannot_be_renewed_or_restore_an_abandoned_job()
    {
        var store = new InMemoryAutonomyJobStore();
        var job = await store.EnqueueAsync(CreateJob("expired"));
        var duration = TimeSpan.FromMinutes(1);
        var claimed = await store.ClaimNextAsync(job.UserId, "worker", Now, duration);
        Assert.NotNull(claimed);
        Assert.False(await store.HeartbeatAsync(job.Id, "worker", Now + duration, duration));
        Assert.Single(await store.RecoverExpiredLeasesAsync(job.UserId, Now + duration));
        Assert.Null(await store.UpdateAsync(claimed, "worker"));
        Assert.Null(await store.UpdateAsync(claimed));
    }

    [Fact]
    public async Task Enqueue_deduplicates_active_jobs()
    {
        var store = new InMemoryAutonomyJobStore();
        var first = CreateJob("objective:1");
        var second = CreateJob("objective:1");

        var savedFirst = await store.EnqueueAsync(first);
        var savedSecond = await store.EnqueueAsync(second);

        Assert.Equal(first.Id, savedFirst.Id);
        Assert.Equal(first.Id, savedSecond.Id);
        Assert.Single(await store.GetActiveAsync(first.UserId));
    }

    [Fact]
    public async Task Claim_leases_highest_priority_job_and_heartbeat_extends_lease()
    {
        var store = new InMemoryAutonomyJobStore();
        var low = CreateJob("objective:low", priority: 10);
        var high = CreateJob("objective:high", priority: 90);
        await store.EnqueueAsync(low);
        await store.EnqueueAsync(high);

        var claimed = await store.ClaimNextAsync("user", "worker-a", Now, TimeSpan.FromMinutes(2));

        Assert.NotNull(claimed);
        Assert.Equal(high.Id, claimed!.Id);
        Assert.Equal(NebulaAutonomyJobStatus.Leased, claimed.Status);
        Assert.Equal("worker-a", claimed.LeaseOwner);

        var heartbeat = await store.HeartbeatAsync(
            claimed.Id,
            "worker-a",
            Now.AddSeconds(30),
            TimeSpan.FromMinutes(2),
            new NebulaJobUsage(10, 5, 100, 1, 2, 5000));

        Assert.True(heartbeat);
        var updated = await store.GetAsync(claimed.Id);
        Assert.Equal(10, updated!.Usage.PromptTokens);
        Assert.Equal(Now.AddSeconds(150), updated.LeaseExpiresAt);
    }

    [Fact]
    public async Task Expired_leases_are_recovered_as_abandoned()
    {
        var store = new InMemoryAutonomyJobStore();
        await store.EnqueueAsync(CreateJob("objective:expired"));
        var claimed = await store.ClaimNextAsync("user", "worker-a", Now, TimeSpan.FromSeconds(30));
        Assert.NotNull(claimed);

        var recovered = await store.RecoverExpiredLeasesAsync("user", Now.AddMinutes(5));

        var job = Assert.Single(recovered);
        Assert.Equal(NebulaAutonomyJobStatus.Abandoned, job.Status);
        Assert.Contains("lease expired", job.LastError);
    }

    [Fact]
    public async Task Queued_jobs_do_not_count_against_active_concurrency()
    {
        var store = new InMemoryAutonomyJobStore();
        await store.EnqueueAsync(CreateJob("objective:queued"));

        Assert.Equal(0, await store.CountActiveAsync("user"));

        var claimed = await store.ClaimNextAsync(
            "user",
            "worker-a",
            Now,
            TimeSpan.FromMinutes(2));
        Assert.NotNull(claimed);
        Assert.Equal(1, await store.CountActiveAsync("user"));
    }

    [Fact]
    public async Task Claim_is_scoped_to_the_requested_user()
    {
        var store = new InMemoryAutonomyJobStore();
        await store.EnqueueAsync(CreateJob("objective:other", userId: "other"));

        Assert.Null(await store.ClaimNextAsync(
            "user",
            "worker-a",
            Now,
            TimeSpan.FromMinutes(2)));

        var claimed = await store.ClaimNextAsync(
            "other",
            "worker-a",
            Now,
            TimeSpan.FromMinutes(2));
        Assert.NotNull(claimed);
    }

    [Fact]
    public async Task Expired_lease_recovery_is_scoped_to_the_requested_user()
    {
        var store = new InMemoryAutonomyJobStore();
        await store.EnqueueAsync(CreateJob("objective:a", userId: "a"));
        await store.EnqueueAsync(CreateJob("objective:b", userId: "b"));
        await store.ClaimNextAsync("a", "worker-a", Now, TimeSpan.FromSeconds(30));
        var claimedB = await store.ClaimNextAsync("b", "worker-b", Now, TimeSpan.FromSeconds(30));
        Assert.NotNull(claimedB);

        var recovered = await store.RecoverExpiredLeasesAsync("a", Now.AddMinutes(5));

        var job = Assert.Single(recovered);
        Assert.Equal("a", job.UserId);
        Assert.Equal(NebulaAutonomyJobStatus.Leased, (await store.GetAsync(claimedB!.Id))!.Status);
    }

    [Fact]
    public async Task Update_respects_lease_owner_guard()
    {
        var store = new InMemoryAutonomyJobStore();
        await store.EnqueueAsync(CreateJob("objective:guard"));
        var claimed = await store.ClaimNextAsync("user", "worker-a", Now, TimeSpan.FromMinutes(2));
        Assert.NotNull(claimed);

        var rejected = await store.UpdateAsync(
            claimed! with { Status = NebulaAutonomyJobStatus.Running },
            expectedLeaseOwner: "worker-b");
        var accepted = await store.UpdateAsync(
            claimed! with { Status = NebulaAutonomyJobStatus.Running },
            expectedLeaseOwner: "worker-a");

        Assert.Null(rejected);
        Assert.NotNull(accepted);
        Assert.Equal(NebulaAutonomyJobStatus.Running, accepted!.Status);
    }

    [Fact]
    public async Task Settings_fall_back_to_global_workspace()
    {
        var store = new InMemoryAutonomySettingsStore();
        var global = NebulaAutonomySettings.CreateDefault("user", string.Empty, Nebula.Core.Configuration.AutonomyProfile.Standard, Now);
        await store.SaveAsync(global);

        var result = await store.GetAsync("user", "/tmp/workspace");

        Assert.NotNull(result);
        Assert.Equal(global.UserId, result!.UserId);
        Assert.Equal(string.Empty, result.Workspace);
    }

    private static NebulaAutonomyJob CreateJob(
        string key,
        int priority = 50,
        string userId = "user") => new(
        Guid.NewGuid(),
        Guid.NewGuid(),
        userId,
        "/tmp/workspace",
        NebulaAutonomyJobStatus.Queued,
        priority,
        0,
        null,
        null,
        null,
        Now,
        key,
        null,
        null,
        new NebulaBudget(60, 5, 5, 1000, 90, 1024, 10000, 1),
        NebulaJobUsage.Empty,
        Now,
        null,
        null);
}
