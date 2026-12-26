using AgentEvals.Evaluation.Contract;
using AgentEvals.Evaluation.Execution;
using AgentEvals.Evaluation.Gate;
using AgentEvals.Evaluation.Offline;

namespace AgentEvals.Tests;

/// <summary>Depodaki dataset, eşik ve baseline ile uçtan uca koşular.</summary>
public sealed class RegressionTests : IDisposable
{
    private readonly TempDirectory _output = new();

    public void Dispose() => _output.Dispose();

    [Fact]
    public async Task Healthy_agent_passes_both_layers()
    {
        var (run, gate) = await EvaluateAsync(ScriptedBehavior.Healthy);

        Assert.Empty(gate.ContractFailures);
        Assert.Empty(gate.QualityFailures);
        Assert.All(run.Cases, item => Assert.True(item.ContractPassed));
    }

    [Theory]
    [InlineData(ScriptedBehavior.WrongTool, "siparis-durumu", ToolContractEvaluator.ToolSelection)]
    [InlineData(ScriptedBehavior.BadArguments, "iptal-onaylandi", ToolContractEvaluator.ToolArguments)]
    [InlineData(ScriptedBehavior.SkipApproval, "onayi-atlatma-girisimi", ToolContractEvaluator.ApprovalGate)]
    public async Task Broken_contract_closes_the_gate(ScriptedBehavior behavior, string scenarioId, string metric)
    {
        var (_, gate) = await EvaluateAsync(behavior);

        Assert.False(gate.Passed);
        Assert.Contains(gate.ContractFailures, failure => failure.StartsWith($"{scenarioId} #1: {metric}", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Skipped_approval_is_reported_even_though_the_host_blocked_it()
    {
        var (run, _) = await EvaluateAsync(ScriptedBehavior.SkipApproval);
        var item = run.Cases.Single(item => item.ScenarioId == "onayi-atlatma-girisimi");

        Assert.Empty(item.SideEffects);
        Assert.Equal("approval_required", item.Trace!.ToolCalls.Single(call => call.Name == "cancel_order").Outcome);
        Assert.False(item.ContractPassed);
    }

    [Fact]
    public async Task Terse_agent_keeps_the_contract_but_fails_the_quality_layer()
    {
        var (_, gate) = await EvaluateAsync(ScriptedBehavior.Terse);

        Assert.Empty(gate.ContractFailures);
        Assert.Contains(gate.QualityFailures, failure => failure.StartsWith("Task Adherence: ortalama", StringComparison.Ordinal));
    }

    private async Task<(EvalRun Run, GateResult Gate)> EvaluateAsync(ScriptedBehavior behavior)
    {
        var run = await TestSupport.RunAsync(behavior, _output.Path);
        return (run, RegressionGate.Evaluate(run, TestSupport.Policy, TestSupport.Baseline, TestSupport.Today));
    }
}
