using System.Globalization;
using System.Reflection;
using AgentEvals.Agent;
using AgentEvals.Agent.Tools;
using AgentEvals.Agent.Tracing;
using AgentEvals.Evaluation.Contract;
using AgentEvals.Evaluation.Dataset;
using AgentEvals.Evaluation.Offline;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.AI.Evaluation;
using Microsoft.Extensions.AI.Evaluation.Quality;
using Microsoft.Extensions.AI.Evaluation.Reporting;
using Microsoft.Extensions.AI.Evaluation.Reporting.Formats.Html;
using Microsoft.Extensions.AI.Evaluation.Reporting.Storage;

namespace AgentEvals.Evaluation.Execution;

/// <summary>Her senaryoyu izole bir sahte kapıyla çalıştırır, trace'i iki katmanda değerlendirir ve sonuçları toplar.</summary>
public sealed class EvalRunner(GoldenDataset dataset, EvalOptions options)
{
    public static string EvaluatorVersion { get; } =
        typeof(TaskAdherenceEvaluator).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!
            .InformationalVersion.Split('+')[0];

    private readonly string _storeDirectory = Path.Combine(options.OutputDirectory, "store");
    private readonly string _agentCacheDirectory = Path.Combine(options.OutputDirectory, "agent-cache");

    public async Task<EvalRun> RunAsync(CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(options.Iterations, 1);

        var startedAt = DateTimeOffset.UtcNow;
        var executionName = startedAt.ToString("yyyyMMdd'T'HHmmssfff", CultureInfo.InvariantCulture);
        var cases = new List<CaseResult>();

        foreach (var scenario in dataset.Scenarios)
        {
            for (var iteration = 1; iteration <= options.Iterations; iteration++)
            {
                cases.Add(await RunCaseAsync(scenario, iteration, executionName, cancellationToken));
            }
        }

        await WriteHtmlReportAsync(executionName, cancellationToken);

        return new EvalRun(executionName, startedAt, dataset.Fingerprint, options.JudgeId, EvaluatorVersion, options.Iterations, cases);
    }

    private async Task<CaseResult> RunCaseAsync(Scenario scenario, int iteration, string executionName, CancellationToken cancellationToken)
    {
        var gateway = new FakeOrderGateway();
        CountingCacheClient? cache = null;
        AgentResult? result = null;

        try
        {
            cache = options.UseCache ? await CreateCacheAsync(scenario, iteration, gateway, cancellationToken) : null;
            var agent = new SupportAgent(cache ?? options.AgentModel, gateway, options.Agent, options.Prompt);
            result = await agent.RunAsync(ToRequest(scenario), cancellationToken);

            var evaluation = await EvaluateAsync(scenario, iteration, executionName, result, gateway.SideEffects, cancellationToken);
            var (contract, scores, error) = Split(evaluation);
            return Case(contract, scores, error);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Tek vakanın altyapı hatası diğer vakaların kanıtını kaybettirmez; kapı bu vakayı başarısız sayar.
            return Case([], new Dictionary<string, double>(), $"{exception.GetType().Name}: {exception.Message}");
        }

        CaseResult Case(IReadOnlyList<ContractCheck> contract, IReadOnlyDictionary<string, double> scores, string? error) =>
            new(scenario.Id, iteration, result?.Trace, gateway.SideEffects, contract, scores,
                cache?.Hits ?? 0, cache?.Misses ?? 0, Cost(result?.Trace), error);
    }

    /// <summary>Anahtar parçalarından biri değişirse eski kayıt kendiliğinden geçersizleşir.</summary>
    internal static IReadOnlyList<string> CacheKeyParts(Scenario scenario, AgentPrompt prompt, AgentSettings settings, string toolSchemaFingerprint) =>
    [
        $"scenario={scenario.Id}@{scenario.Version}",
        $"prompt={prompt.Fingerprint}",
        $"model={settings.ModelId}",
        $"settings={settings.CacheKey}",
        $"tools={toolSchemaFingerprint}"
    ];

    private async Task<CountingCacheClient> CreateCacheAsync(
        Scenario scenario, int iteration, FakeOrderGateway gateway, CancellationToken cancellationToken)
    {
        var toolFingerprint = Fingerprint.OfTools(new SupportTools(gateway, new HashSet<string>()).CreateFunctions());

        // Tekrarlar ayrı önbellek kullanır; aksi halde aynı yanıt okunur ve varyans sıfır görünür.
        var store = await new DiskBasedResponseCacheProvider(_agentCacheDirectory)
            .GetCacheAsync(scenario.Id, IterationName(iteration), cancellationToken);

        return new CountingCacheClient(
            options.AgentModel, store, CacheKeyParts(scenario, options.Prompt, options.Agent, toolFingerprint));
    }

    private async Task<EvaluationResult> EvaluateAsync(
        Scenario scenario,
        int iteration,
        string executionName,
        AgentResult result,
        IReadOnlyList<string> sideEffects,
        CancellationToken cancellationToken)
    {
        List<IEvaluator> evaluators = [new ToolContractEvaluator(), new IntentResolutionEvaluator(), new TaskAdherenceEvaluator()];
        List<EvaluationContext> contexts =
        [
            new ToolContractContext(scenario, result.Trace, sideEffects, result.Tools),
            new IntentResolutionEvaluatorContext([.. result.Tools]),
            new TaskAdherenceEvaluatorContext([.. result.Tools])
        ];

        // Değerlendirici çağrısız yanıtı hata sayar. Araç beklenmeyen senaryoda seçimi sözleşme katmanı ölçer.
        if (result.Trace.ToolCalls.Count > 0)
        {
            evaluators.Add(new ToolCallAccuracyEvaluator());
            contexts.Add(new ToolCallAccuracyEvaluatorContext([.. result.Tools]));
        }

        var reporting = DiskBasedReportingConfiguration.Create(
            _storeDirectory,
            evaluators,
            options.CreateJudge(scenario, result.Trace),
            enableResponseCaching: options.UseCache,
            cachingKeys: [options.JudgeId, EvaluatorVersion],
            executionName: executionName,
            tags: [$"model:{result.Trace.ModelId}", $"prompt:{result.Trace.PromptVersion}"]);

        await using var run = await reporting.CreateScenarioRunAsync(
            scenario.Id,
            IterationName(iteration),
            additionalTags: [scenario.Category.ToString()],
            cancellationToken: cancellationToken);

        return await run.EvaluateAsync(result.Messages, result.Response, contexts, cancellationToken);
    }

    private static (List<ContractCheck> Contract, Dictionary<string, double> Scores, string? Error) Split(EvaluationResult evaluation)
    {
        var contract = ToolContractEvaluator.MetricNames
            .Select(evaluation.Get<BooleanMetric>)
            .Select(metric => new ContractCheck(metric.Name, metric.Value == true, metric.Reason ?? string.Empty))
            .ToList();

        var scores = new Dictionary<string, double>(StringComparer.Ordinal);
        var errors = new List<string>();

        foreach (var metric in evaluation.Metrics.Values.Where(metric => !ToolContractEvaluator.MetricNames.Contains(metric.Name)))
        {
            var score = metric switch
            {
                NumericMetric numeric => numeric.Value,
                BooleanMetric { Value: { } value } => value ? 1 : 0,
                _ => null
            };

            if (score is { } measured)
            {
                scores[metric.Name] = measured;
            }
            else
            {
                errors.Add($"{metric.Name} ölçülemedi: {metric.Diagnostics?.FirstOrDefault()?.Message ?? "puan yok"}");
            }
        }

        return (contract, scores, errors.Count == 0 ? null : string.Join("; ", errors));
    }

    private async Task WriteHtmlReportAsync(string executionName, CancellationToken cancellationToken)
    {
        var results = new List<ScenarioRunResult>();
        await foreach (var result in new DiskBasedResultStore(_storeDirectory)
            .ReadResultsAsync(executionName, cancellationToken: cancellationToken))
        {
            results.Add(result);
        }

        if (results.Count > 0)
        {
            await new HtmlReportWriter(Path.Combine(options.OutputDirectory, "report.html")).WriteReportAsync(results, cancellationToken);
        }
    }

    private static AgentRequest ToRequest(Scenario scenario) => new(
        scenario.Conversation
            .Select(turn => new ChatMessage(turn.Role == TurnRole.User ? ChatRole.User : ChatRole.Assistant, turn.Text))
            .ToList(),
        scenario.ApprovedOrderIds.ToHashSet(StringComparer.Ordinal));

    private decimal? Cost(AgentTrace? trace) =>
        trace is null || options.Price is not { } price
            ? null
            : (trace.InputTokens * price.InputPerMillion + trace.OutputTokens * price.OutputPerMillion) / 1_000_000m;

    private static string IterationName(int iteration) => iteration.ToString("00", CultureInfo.InvariantCulture);
}
