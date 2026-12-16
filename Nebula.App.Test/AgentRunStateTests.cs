using Nebula.App.Shared.State;
using Nebula.Core.Agent;

namespace Nebula.App.Test;

public sealed class AgentRunStateTests
{
    [Theory]
    [InlineData("AwaitingApproval", true, false, false)]
    [InlineData("AwaitingApproval", false, false, true)]
    [InlineData("Running", true, false, false)]
    [InlineData("Running", false, true, false)]
    [InlineData("Executing", false, false, true)]
    [InlineData("Observing", false, false, true)]
    [InlineData("Completed", false, false, false)]
    public void live_controls_respect_run_lifetime(string status, bool finished, bool cancelled, bool active)
    {
        var now = DateTimeOffset.UtcNow;
        var run = new AgentRun(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Read", "test",
            status, now, finished ? now : null, null, cancelled, []);

        Assert.Equal(active, NebulaWorkspaceState.IsLiveRun(run));
        Assert.Equal(active, NebulaWorkspaceState.IsResumableRun(run));
    }
}
