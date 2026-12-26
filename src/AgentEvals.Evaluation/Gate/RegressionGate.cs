using System.Globalization;
using AgentEvals.Evaluation.Execution;

namespace AgentEvals.Evaluation.Gate;

/// <summary>
/// İki katmanlı kapı. Sözleşme katmanında tek ihlal yeterlidir; olasılıksal katmanda ortalama, başarı oranı ve
/// baseline farkı birlikte değerlendirilir.
/// </summary>
public static class RegressionGate
{
    // Kayan nokta yuvarlaması eşiğe tam oturan bir sonucu başarısız yapmasın.
    private const double Tolerance = 1e-9;

    public static GateResult Evaluate(EvalRun run, GatePolicy policy, Baseline? baseline, DateOnly today)
    {
        var contractFailures = ContractFailures(run).ToList();
        var qualityFailures = new List<string>();

        foreach (var entry in policy.Quarantine.Where(entry => entry.ExpiresOn < today))
        {
            qualityFailures.Add($"Karantina süresi doldu: {entry.ScenarioId} / {entry.Metric} ({entry.ExpiresOn:yyyy-MM-dd}, sorumlu: {entry.Owner})");
        }

        foreach (var entry in policy.Quarantine.Where(entry =>
            !policy.Metrics.ContainsKey(entry.Metric) || run.Cases.All(item => item.ScenarioId != entry.ScenarioId)))
        {
            qualityFailures.Add($"Karantina kaydı eşleşmiyor: {entry.ScenarioId} / {entry.Metric}");
        }

        var incompatibility = Incompatibility(run, baseline);
        if (incompatibility is not null)
        {
            qualityFailures.Add(incompatibility);
        }

        var active = policy.Quarantine.Where(entry => entry.ExpiresOn >= today).ToList();
        var comparable = incompatibility is null ? baseline : null;
        var summaries = policy.Metrics
            .Select(metric => Summarize(run, metric.Key, metric.Value, active, comparable, qualityFailures))
            .ToList();

        return new GateResult(contractFailures, qualityFailures, summaries, active);
    }

    /// <summary>Sözleşmesi bozuk bir koşu yeni referans olamaz.</summary>
    public static Baseline CreateBaseline(EvalRun run, DateOnly today)
    {
        if (ContractFailures(run).Any())
        {
            throw new InvalidOperationException("Sözleşme ihlali olan koşudan baseline üretilemez.");
        }

        var traces = run.Cases.Select(item => item.Trace!).ToList();
        return new Baseline(
            run.DatasetFingerprint,
            run.JudgeId,
            run.EvaluatorVersion,
            traces[0].ModelId,
            traces[0].PromptVersion,
            today,
            Math.Round(traces.Average(trace => trace.InputTokens + trace.OutputTokens), 1),
            Math.Round(traces.Average(trace => trace.LatencyMs), 1),
            run.Cases.GroupBy(item => item.ScenarioId).ToDictionary(
                group => group.Key,
                IReadOnlyDictionary<string, double> (group) => group
                    .SelectMany(item => item.Scores)
                    .GroupBy(score => score.Key)
                    .ToDictionary(scores => scores.Key, scores => Math.Round(scores.Average(score => score.Value), 4))));
    }

    private static IEnumerable<string> ContractFailures(EvalRun run)
    {
        if (run.Cases.Count == 0)
        {
            yield return "Hiçbir vaka çalışmadı.";
        }

        foreach (var item in run.Cases)
        {
            var label = $"{item.ScenarioId} #{item.Iteration}";
            if (item.Error is not null)
            {
                yield return $"{label}: ölçülemedi — {item.Error}";
            }

            foreach (var check in item.Contract.Where(check => !check.Passed))
            {
                yield return $"{label}: {check.Name} — {check.Reason}";
            }
        }
    }

    private static string? Incompatibility(EvalRun run, Baseline? baseline)
    {
        if (baseline is null)
        {
            return "Baseline yok; --update-baseline ile oluşturun.";
        }

        var changes = new List<string>();
        Compare("dataset", baseline.DatasetFingerprint, run.DatasetFingerprint);
        Compare("puanlayıcı", baseline.JudgeId, run.JudgeId);
        Compare("değerlendirici sürümü", baseline.EvaluatorVersion, run.EvaluatorVersion);

        return changes.Count == 0
            ? null
            : $"Baseline karşılaştırılamaz ({string.Join(", ", changes)}). Sonuçları inceleyip --update-baseline ile yenileyin.";

        void Compare(string name, string before, string after)
        {
            if (before != after)
            {
                changes.Add($"{name}: {before} → {after}");
            }
        }
    }

    private static MetricSummary Summarize(
        EvalRun run,
        string name,
        MetricThreshold threshold,
        List<QuarantineEntry> quarantine,
        Baseline? baseline,
        List<string> failures)
    {
        var excluded = quarantine.Where(entry => entry.Metric == name).Select(entry => entry.ScenarioId).ToHashSet();
        var samples = run.Cases
            .Where(item => !excluded.Contains(item.ScenarioId) && item.Scores.ContainsKey(name))
            .Select(item => (item.ScenarioId, Score: item.Scores[name]))
            .ToList();

        if (samples.Count == 0)
        {
            failures.Add($"{name}: ölçüm yok.");
            return new MetricSummary(name, 0, 0, 0, 0, null, false);
        }

        var mean = samples.Average(sample => sample.Score);
        var deviation = Math.Sqrt(samples.Average(sample => Math.Pow(sample.Score - mean, 2)));
        var passRate = samples.Count(sample => sample.Score >= threshold.PassScore) / (double)samples.Count;
        var failureCount = failures.Count;

        if (passRate + Tolerance < threshold.MinPassRate)
        {
            failures.Add($"{name}: başarı oranı {Percent(passRate)}, en az {Percent(threshold.MinPassRate)} olmalı.");
        }

        // Baseline ortalaması bu koşudaki örneklerle aynı senaryolardan hesaplanır; karantina farkı düşüş gibi görünmez.
        double? baselineMean = null;
        if (baseline is not null)
        {
            var before = samples
                .Select(sample => baseline.ScenarioMeans.GetValueOrDefault(sample.ScenarioId)?.GetValueOrDefault(name, double.NaN) ?? double.NaN)
                .ToList();

            if (before.Any(double.IsNaN))
            {
                failures.Add($"{name}: baseline'da eksik senaryo var; --update-baseline gerekli.");
            }
            else
            {
                baselineMean = before.Average();
                if (baselineMean - mean > threshold.MaxMeanDrop + Tolerance)
                {
                    failures.Add($"{name}: ortalama {Number(baselineMean.Value)} → {Number(mean)}, izin verilen düşüş {Number(threshold.MaxMeanDrop)}.");
                }
            }
        }

        return new MetricSummary(name, samples.Count, mean, deviation, passRate, baselineMean, failures.Count == failureCount);
    }

    private static string Percent(double value) => $"%{(value * 100).ToString("0.#", CultureInfo.InvariantCulture)}";

    private static string Number(double value) => value.ToString("0.00", CultureInfo.InvariantCulture);
}
