using Nebula.Agent.Tools;
using Nebula.Core.Operations;

namespace Nebula.Agent.Test;

public sealed class AgentToolRegistryTest
{
    private readonly AgentToolRegistry registry = new();

    [Fact]
    public void every_tool_has_a_typed_contract_and_provenance()
    {
        Assert.NotEmpty(registry.Definitions);
        Assert.Equal(
            registry.Definitions.Count,
            registry.Definitions.Select(tool => tool.Name).Distinct().Count());

        foreach (var tool in registry.Definitions)
        {
            Assert.False(string.IsNullOrWhiteSpace(tool.Description));
            Assert.False(string.IsNullOrWhiteSpace(tool.Provenance));
            Assert.All(tool.Parameters, parameter =>
            {
                Assert.False(string.IsNullOrWhiteSpace(parameter.Name));
                Assert.False(string.IsNullOrWhiteSpace(parameter.Description));
            });
        }
    }

    [Fact]
    public void read_only_tools_are_low_risk_and_idempotent()
    {
        foreach (var tool in registry.Definitions.Where(tool => tool.ReadOnly))
        {
            Assert.Equal(AgentToolRisk.Low, tool.Risk);
            Assert.True(tool.IsIdempotent);
        }
    }

    [Fact]
    public void shell_and_migration_are_high_risk_and_not_idempotent()
    {
        var shell = registry.Find("shell");
        var migration = registry.Find("migration");

        Assert.NotNull(shell);
        Assert.Equal(AgentToolRisk.High, shell.Risk);
        Assert.False(shell.IsIdempotent);
        Assert.True(shell.SupportsCancellation);
        Assert.NotEmpty(shell.EffectivePreconditions);

        Assert.NotNull(migration);
        Assert.Equal(AgentToolRisk.Critical, migration.Risk);
        Assert.False(migration.IsIdempotent);
        Assert.NotEmpty(migration.EffectivePreconditions);
    }

    [Fact]
    public void browser_and_calendar_expose_approval_contracts()
    {
        var browser = registry.Find("browser");
        var calendar = registry.Find("calendar");

        Assert.NotNull(browser);
        Assert.Equal(OperationKind.WebRequest, browser.OperationKind);
        Assert.Equal(AgentToolRisk.High, browser.Risk);
        Assert.False(browser.ReadOnly);
        Assert.Equal(
            ["Post", "Put", "Patch", "Delete"],
            Assert.Single(browser.Parameters, parameter => parameter.Name == "method").AllowedValues);

        Assert.NotNull(calendar);
        Assert.Equal(OperationKind.Calendar, calendar.OperationKind);
        Assert.Equal(AgentToolRisk.Medium, calendar.Risk);
        Assert.Contains(
            calendar.EffectivePreconditions,
            item => item.Contains("explicit manual approval", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void phase18_tools_expose_read_only_and_isolated_contracts()
    {
        var explore = registry.Find("explore");
        var experiment = registry.Find("experiment");
        var feedback = registry.Find("feedback");
        var evaluate = registry.Find("knowledge_evaluate");
        var selfImprove = registry.Find("self_improve");

        Assert.NotNull(explore);
        Assert.True(explore.ReadOnly);
        Assert.Equal(AgentToolExecutionKind.ExploratoryResearch, explore.ExecutionKind);

        Assert.NotNull(experiment);
        Assert.False(experiment.ReadOnly);
        Assert.Equal(AgentToolExecutionKind.ExperimentLab, experiment.ExecutionKind);

        Assert.NotNull(feedback);
        Assert.Equal(AgentToolExecutionKind.Feedback, feedback.ExecutionKind);
        Assert.NotEmpty(feedback.EffectivePreconditions);

        Assert.NotNull(evaluate);
        Assert.True(evaluate.ReadOnly);
        Assert.Equal(
            AgentToolExecutionKind.KnowledgeEvaluation,
            evaluate.ExecutionKind);

        Assert.NotNull(selfImprove);
        Assert.True(selfImprove.ReadOnly);
        Assert.Equal(
            AgentToolExecutionKind.SelfImprovementProposal,
            selfImprove.ExecutionKind);
    }

    [Fact]
    public void perceive_is_a_read_only_local_tool()
    {
        var perceive = registry.Find("perceive");

        Assert.NotNull(perceive);
        Assert.True(perceive.ReadOnly);
        Assert.Equal(OperationKind.FileRead, perceive.OperationKind);
        Assert.Equal(AgentToolExecutionKind.Perception, perceive.ExecutionKind);
        Assert.Equal(AgentToolRisk.Low, perceive.Risk);
        Assert.True(perceive.IsIdempotent);
        Assert.NotNull(perceive.TimeoutSeconds > 0 ? perceive : null);
        Assert.Contains(
            perceive.Parameters,
            parameter => parameter.Name == "targetPath" && parameter.Required);
    }

    [Fact]
    public void parameters_expose_types_and_enum_values()
    {
        var grep = registry.Find("grep");
        var migration = registry.Find("migration");
        var patch = registry.Find("patch");

        Assert.NotNull(grep);
        Assert.Equal(
            AgentToolParameterType.Integer,
            Assert.Single(grep.Parameters, parameter => parameter.Name == "maxResults").Type);
        Assert.Equal(
            AgentToolParameterType.Path,
            Assert.Single(grep.Parameters, parameter => parameter.Name == "targetPath").Type);

        Assert.NotNull(migration);
        var action = Assert.Single(migration.Parameters, parameter => parameter.Name == "migrationAction");
        Assert.Equal(AgentToolParameterType.Enum, action.Type);
        Assert.Equal(["Create", "Apply", "List"], action.AllowedValues);

        Assert.NotNull(patch);
        Assert.Equal(
            AgentToolParameterType.Array,
            Assert.Single(patch.Parameters, parameter => parameter.Name == "plannedFiles").Type);
    }

    [Fact]
    public void find_is_case_insensitive_and_unknown_tools_return_null()
    {
        Assert.Equal("shell", registry.Find(" SHELL ")?.Name);
        Assert.Null(registry.Find("does-not-exist"));
        Assert.Null(registry.Find(null));
    }
}
