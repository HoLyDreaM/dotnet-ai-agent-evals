using System.Globalization;
using System.Text;
using AgentEvals.Evaluation.Execution;
using AgentEvals.Evaluation.Gate;

namespace AgentEvals.Evaluation.Reporting;

/// <summary>Makine için JSON, insan için Markdown özet ve her vaka için ayrı trace dosyası üretir.</summary>
public static class EvalReport
{
    public static void Write(string directory, EvalRun run, GateResult gate, Baseline? baseline)
    {
        var traceDirectory = Path.Combine(directory, "traces");
        Directory.CreateDirectory(traceDirectory);

        // Önceki koşunun trace'leri bu koşunun kanıtı sanılmasın.
        foreach (var stale in Directory.EnumerateFiles(traceDirectory, "*.json"))
        {
            File.Delete(stale);
        }

        foreach (var item in run.Cases)
        {
            EvalJson.Write(Path.Combine(traceDirectory, $"{item.ScenarioId}.{item.Iteration:00}.json"), item);
        }

        EvalJson.Write(Path.Combine(directory, "report.json"), new { gate.Passed, Gate = gate, Run = run });
        File.WriteAllText(Path.Combine(directory, "report.md"), ToMarkdown(run, gate, baseline));
    }

    public static string ToMarkdown(EvalRun run, GateResult gate, Baseline? baseline)
    {
        var text = new StringBuilder();
        var trace = run.Cases.Select(item => item.Trace).FirstOrDefault(item => item is not null);

        Line($"# Ajan değerlendirme raporu: {(gate.Passed ? "GEÇTİ" : "KALDI")}");
        Line();
        Line($"- Koşu: `{run.ExecutionName}`, tekrar: {run.Iterations}");
        Line($"- Ajan modeli: `{trace?.ModelId ?? "-"}`, prompt: `{trace?.PromptVersion ?? "-"}` (`{trace?.PromptFingerprint ?? "-"}`), tool şeması: `{trace?.ToolSchemaFingerprint ?? "-"}`");
        Line($"- Puanlayıcı: `{run.JudgeId}`, değerlendirici sürümü: `{run.EvaluatorVersion}`, dataset: `{run.DatasetFingerprint}`");
        Line();

        Line("## 1. Katman: sözleşme");
        Line();
        Line($"Başarılı vaka: {run.Cases.Count(item => item.ContractPassed)}/{run.Cases.Count}");
        Bullets(gate.ContractFailures);

        Line();
        Line("## 2. Katman: olasılıksal metrikler");
        Line();
        Line("| Metrik | Örnek | Ortalama | Std. sapma | Başarı | Baseline | Fark | Sonuç |");
        Line("|---|---:|---:|---:|---:|---:|---:|---|");
        foreach (var metric in gate.Metrics)
        {
            Line($"| {metric.Name} | {metric.Samples} | {Number(metric.Mean)} | {Number(metric.StandardDeviation)} | %{Compact(metric.PassRate * 100)} | {Number(metric.BaselineMean)} | {Signed(metric.Delta)} | {(metric.Passed ? "geçti" : "kaldı")} |");
        }

        Bullets(gate.QualityFailures);

        if (gate.ActiveQuarantine.Count > 0)
        {
            Line();
            Line("## Karantina");
            Bullets(gate.ActiveQuarantine.Select(entry =>
                $"{entry.ScenarioId} / {entry.Metric}: {entry.Reason} (sorumlu: {entry.Owner}, son gün: {entry.ExpiresOn:yyyy-MM-dd})"));
        }

        Line();
        Line("## Vakalar");
        Line();
        Line("| Senaryo | Sözleşme | Tool zinciri | Puanlar (ort.) | Gecikme (ms) | Token | Maliyet | Önbellek |");
        Line("|---|---|---|---|---:|---:|---:|---:|");
        foreach (var group in run.Cases.GroupBy(item => item.ScenarioId))
        {
            var items = group.ToList();
            var chains = items
                .Select(item => item.Trace is { ToolCalls.Count: > 0 } itemTrace
                    ? string.Join(" → ", itemTrace.ToolCalls.Select(call => $"{call.Name} ({call.Outcome})"))
                    : "çağrı yok")
                .Distinct();
            var scores = items.SelectMany(item => item.Scores).GroupBy(score => score.Key)
                .Select(scores => $"{scores.Key}: {Number(scores.Average(score => score.Value))}");

            Line($"| {group.Key} | {items.Count(item => item.ContractPassed)}/{items.Count} | {string.Join("<br>", chains)} | {string.Join("<br>", scores)} | {Compact(Average(items, item => item.Trace?.LatencyMs))} | {Compact(Average(items, Tokens))} | {CostText(items)} | {items.Sum(item => item.CacheHits)}/{items.Sum(item => item.CacheHits + item.CacheMisses)} |");
        }

        Line();
        Line($"Ortalama token: {Compact(Average(run.Cases, Tokens))} (baseline {Number(baseline?.MeanTokens)}), ortalama gecikme: {Compact(Average(run.Cases, item => item.Trace?.LatencyMs))} ms (baseline {Number(baseline?.MeanLatencyMs)}). Önbellekten okunan yanıtların gecikmesi model hızını göstermez.");
        return text.ToString();

        void Line(string line = "") => text.Append(line).Append('\n');

        void Bullets(IEnumerable<string> items)
        {
            var list = items.ToList();
            if (list.Count > 0)
            {
                Line();
            }

            foreach (var item in list)
            {
                Line($"- {item.ReplaceLineEndings(" ")}");
            }
        }
    }

    private static double? Tokens(CaseResult item) =>
        item.Trace is { } trace ? trace.InputTokens + trace.OutputTokens : null;

    private static double Average(IReadOnlyCollection<CaseResult> items, Func<CaseResult, double?> selector) =>
        items.Average(selector) ?? 0;

    private static string CostText(List<CaseResult> items) =>
        items.Any(item => item.Cost is not null)
            ? items.Sum(item => item.Cost ?? 0).ToString("0.######", CultureInfo.InvariantCulture)
            : "-";

    private static string Compact(double value) => value.ToString("0.#", CultureInfo.InvariantCulture);

    private static string Number(double? value) => value?.ToString("0.00", CultureInfo.InvariantCulture) ?? "-";

    private static string Signed(double? value) => value?.ToString("+0.00;-0.00;0.00", CultureInfo.InvariantCulture) ?? "-";
}
