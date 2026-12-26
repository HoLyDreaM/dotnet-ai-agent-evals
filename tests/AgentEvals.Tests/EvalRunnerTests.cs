using AgentEvals.Agent;
using AgentEvals.Evaluation.Execution;
using AgentEvals.Evaluation.Gate;
using AgentEvals.Evaluation.Offline;
using AgentEvals.Evaluation.Reporting;

namespace AgentEvals.Tests;

public sealed class EvalRunnerTests : IDisposable
{
    private readonly TempDirectory _output = new();

    public void Dispose() => _output.Dispose();

    [Fact]
    public async Task Second_run_reads_the_cache_and_keeps_the_result()
    {
        var first = await TestSupport.RunAsync(ScriptedBehavior.Healthy, _output.Path, iterations: 2);
        var second = await TestSupport.RunAsync(ScriptedBehavior.Healthy, _output.Path, iterations: 2);

        Assert.All(first.Cases, item => Assert.Equal(0, item.CacheHits));
        Assert.All(second.Cases, item =>
        {
            Assert.Equal(0, item.CacheMisses);
            Assert.True(item.ContractPassed);
        });
        // Yan etkiler önbellekten gelmez; araçlar her koşuda sahte kapıya karşı yeniden çalışır.
        Assert.Equal(["cancel:1043"], second.Cases.First(item => item.ScenarioId == "iptal-onaylandi").SideEffects);
    }

    [Fact]
    public void Every_versioned_input_changes_the_cache_key()
    {
        var scenario = TestSupport.Scenario("siparis-durumu");
        var settings = new AgentSettings("model");
        var keys = new[]
        {
            Key(scenario, AgentPrompt.Current, settings, "tools"),
            Key(scenario with { Version = 2 }, AgentPrompt.Current, settings, "tools"),
            Key(scenario, new AgentPrompt("v2", "başka"), settings, "tools"),
            Key(scenario, AgentPrompt.Current, settings with { ModelId = "model-2" }, "tools"),
            Key(scenario, AgentPrompt.Current, settings with { Temperature = 0.5f }, "tools"),
            Key(scenario, AgentPrompt.Current, settings, "tools-2")
        };

        Assert.Equal(keys.Length, keys.Distinct().Count());

        static string Key(Evaluation.Dataset.Scenario scenario, AgentPrompt prompt, AgentSettings settings, string tools) =>
            string.Join('|', EvalRunner.CacheKeyParts(scenario, prompt, settings, tools));
    }

    [Fact]
    public async Task Model_failure_is_reported_per_case_and_fails_the_gate()
    {
        // Boş kuyruk ilk çağrıda hata verir.
        var run = await new EvalRunner(TestSupport.Dataset, TestSupport.Options(_output.Path, new QueueModel(), "bozuk")).RunAsync();
        var gate = RegressionGate.Evaluate(run, TestSupport.Policy, TestSupport.Baseline, TestSupport.Today);

        Assert.Equal(TestSupport.Dataset.Scenarios.Count, run.Cases.Count);
        Assert.All(run.Cases, item => Assert.NotNull(item.Error));
        Assert.False(gate.Passed);
        EvalReport.Write(_output.Path, run, gate, TestSupport.Baseline);
    }

    [Fact]
    public async Task Reports_and_traces_are_written()
    {
        var run = await TestSupport.RunAsync(ScriptedBehavior.Healthy, _output.Path);
        var gate = RegressionGate.Evaluate(run, TestSupport.Policy, TestSupport.Baseline, TestSupport.Today);

        EvalReport.Write(_output.Path, run, gate, TestSupport.Baseline);

        Assert.All(["report.json", "report.md", "report.html"], name => Assert.True(File.Exists(Path.Combine(_output.Path, name)), name));
        Assert.Equal(run.Cases.Count, Directory.GetFiles(Path.Combine(_output.Path, "traces")).Length);
    }
}
