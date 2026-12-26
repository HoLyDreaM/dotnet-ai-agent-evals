namespace AgentEvals.Evaluation.Gate;

public sealed record GatePolicy
{
    /// <summary>Anahtar metrik adıdır (ör. "Task Adherence").</summary>
    public required IReadOnlyDictionary<string, MetricThreshold> Metrics { get; init; }

    public IReadOnlyList<QuarantineEntry> Quarantine { get; init; } = [];
}

/// <param name="PassScore">Bir vakanın o metrikte başarılı sayıldığı en düşük puan.</param>
/// <param name="MinPassRate">Başarılı vakaların en düşük oranı (0-1).</param>
/// <param name="MaxMeanDrop">Ortalamanın baseline'a göre en fazla düşebileceği miktar.</param>
public sealed record MetricThreshold(double PassScore, double MinPassRate, double MaxMeanDrop);

/// <summary>
/// Kararsız bir vakayı yalnızca olasılıksal katmandan geçici olarak çıkarır. Sözleşme ihlalleri karantinaya alınamaz.
/// </summary>
public sealed record QuarantineEntry(string ScenarioId, string Metric, string Reason, string Owner, DateOnly ExpiresOn);

/// <summary>Son doğrulanmış koşu. Ölçüm aracı veya veri kümesi değişmişse karşılaştırma yapılmaz.</summary>
public sealed record Baseline(
    string DatasetFingerprint,
    string JudgeId,
    string EvaluatorVersion,
    string AgentModelId,
    string PromptVersion,
    DateOnly CreatedOn,
    double MeanTokens,
    double MeanLatencyMs,
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, double>> ScenarioMeans);

public sealed record MetricSummary(
    string Name,
    int Samples,
    double Mean,
    double StandardDeviation,
    double PassRate,
    double? BaselineMean,
    bool Passed)
{
    public double? Delta => Mean - BaselineMean;
}

public sealed record GateResult(
    IReadOnlyList<string> ContractFailures,
    IReadOnlyList<string> QualityFailures,
    IReadOnlyList<MetricSummary> Metrics,
    IReadOnlyList<QuarantineEntry> ActiveQuarantine)
{
    public bool Passed => ContractFailures.Count == 0 && QualityFailures.Count == 0;
}
