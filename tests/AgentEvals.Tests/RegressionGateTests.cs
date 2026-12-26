using AgentEvals.Agent.Tracing;
using AgentEvals.Evaluation.Execution;
using AgentEvals.Evaluation.Gate;

namespace AgentEvals.Tests;

public sealed class RegressionGateTests
{
    private const string Metric = "Task Adherence";

    [Fact]
    public void Small_drop_within_tolerance_passes()
    {
        var gate = Evaluate(Run(("a", 5), ("a", 4), ("b", 5), ("b", 5)), Baseline(5, 5));

        Assert.True(gate.Passed);
        var metric = Assert.Single(gate.Metrics);
        Assert.Equal(-0.25, metric.Delta!.Value, 6);
        Assert.True(metric.StandardDeviation > 0);
    }

    [Fact]
    public void Mean_drop_beyond_tolerance_fails() =>
        Assert.Contains(Evaluate(Run(("a", 4), ("b", 4)), Baseline(5, 5)).QualityFailures, failure => failure.Contains("ortalama"));

    [Fact]
    public void Low_pass_rate_fails_even_when_baseline_was_equally_low() =>
        Assert.Contains(Evaluate(Run(("a", 3), ("b", 5)), Baseline(3, 5)).QualityFailures, failure => failure.Contains("başarı oranı"));

    [Fact]
    public void Active_quarantine_excludes_the_scenario_from_both_sides()
    {
        var gate = Evaluate(Run(("a", 1), ("b", 5)), Baseline(5, 5), Quarantine("a", TestSupport.Today));

        Assert.True(gate.Passed);
        Assert.Equal(5, gate.Metrics[0].BaselineMean);
        Assert.Single(gate.ActiveQuarantine);
    }

    [Fact]
    public void Expired_quarantine_fails() =>
        Assert.Contains(
            Evaluate(Run(("a", 5), ("b", 5)), Baseline(5, 5), Quarantine("a", TestSupport.Today.AddDays(-1))).QualityFailures,
            failure => failure.StartsWith("Karantina süresi doldu", StringComparison.Ordinal));

    [Fact]
    public void Quarantine_never_hides_a_contract_failure()
    {
        var run = Run(("a", 5), ("b", 5));
        var broken = run with
        {
            Cases = [run.Cases[0] with { Contract = [new ContractCheck("Contract: Approval Gate", false, "onay yok")] }, run.Cases[1]]
        };

        Assert.Single(Evaluate(broken, Baseline(5, 5), Quarantine("a", TestSupport.Today)).ContractFailures);
    }

    [Fact]
    public void Unmeasured_case_fails()
    {
        var run = Run(("a", 5), ("b", 5));

        Assert.False(Evaluate(run with { Cases = [run.Cases[0], run.Cases[1] with { Error = "zaman aşımı" }] }, Baseline(5, 5)).Passed);
    }

    [Fact]
    public void Missing_or_incompatible_baseline_fails()
    {
        var run = Run(("a", 5), ("b", 5));

        Assert.False(Evaluate(run, null).Passed);
        Assert.Contains(Evaluate(run, Baseline(5, 5) with { JudgeId = "başka" }).QualityFailures, failure => failure.Contains("puanlayıcı"));
        Assert.Contains(Evaluate(run, Baseline(5, 5) with { EvaluatorVersion = "0" }).QualityFailures, failure => failure.Contains("değerlendirici"));
        Assert.Contains(Evaluate(run, Baseline(5, 5) with { DatasetFingerprint = "eski" }).QualityFailures, failure => failure.Contains("dataset"));
    }

    [Fact]
    public void Contract_failure_cannot_become_a_baseline()
    {
        var run = Run(("a", 5));

        Assert.Throws<InvalidOperationException>(() =>
            RegressionGate.CreateBaseline(run with { Cases = [run.Cases[0] with { Error = "hata" }] }, TestSupport.Today));
    }

    private static GateResult Evaluate(EvalRun run, Baseline? baseline, params QuarantineEntry[] quarantine) =>
        RegressionGate.Evaluate(
            run,
            new GatePolicy
            {
                Metrics = new Dictionary<string, MetricThreshold> { [Metric] = new(PassScore: 4, MinPassRate: 0.9, MaxMeanDrop: 0.3) },
                Quarantine = quarantine
            },
            baseline,
            TestSupport.Today);

    private static QuarantineEntry Quarantine(string scenario, DateOnly expiresOn) => new(scenario, Metric, "kararsız", "ekip", expiresOn);

    private static EvalRun Run(params (string Scenario, double Score)[] samples) => new(
        "test", DateTimeOffset.UnixEpoch, "dataset", "judge", "1", 1,
        samples.Select((sample, index) => new CaseResult(
            sample.Scenario, index + 1, new AgentTrace("model", "v1", "p", "t", [], "yanıt", 1, 1, 1), [],
            [new ContractCheck("Contract: Tool Selection", true, "")],
            new Dictionary<string, double> { [Metric] = sample.Score }, 0, 0, null, null)).ToList());

    private static Baseline Baseline(double a, double b) => new(
        "dataset", "judge", "1", "model", "v1", TestSupport.Today, 2, 1,
        new Dictionary<string, IReadOnlyDictionary<string, double>>
        {
            ["a"] = new Dictionary<string, double> { [Metric] = a },
            ["b"] = new Dictionary<string, double> { [Metric] = b }
        });
}
