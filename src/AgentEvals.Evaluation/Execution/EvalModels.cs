using AgentEvals.Agent;
using AgentEvals.Agent.Tracing;
using AgentEvals.Evaluation.Dataset;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.AI.Evaluation;

namespace AgentEvals.Evaluation.Execution;

public sealed record EvalOptions
{
    public required string OutputDirectory { get; init; }
    public required AgentSettings Agent { get; init; }

    /// <summary>Ajan modeli. Ömrü çağırana aittir.</summary>
    public required IChatClient AgentModel { get; init; }

    /// <summary>Puanlayıcının kimliği. Baseline yalnızca aynı puanlayıcıyla karşılaştırılır.</summary>
    public required string JudgeId { get; init; }

    public required Func<Scenario, AgentTrace, ChatConfiguration> CreateJudge { get; init; }

    /// <summary>Varyansı görmek için her senaryonun tekrar sayısı.</summary>
    public int Iterations { get; init; } = 3;

    public bool UseCache { get; init; } = true;
    public AgentPrompt Prompt { get; init; } = AgentPrompt.Current;

    /// <summary>1 milyon token başına ücret. Verilmezse maliyet raporlanmaz.</summary>
    public TokenPrice? Price { get; init; }
}

public sealed record TokenPrice(decimal InputPerMillion, decimal OutputPerMillion);

public sealed record EvalRun(
    string ExecutionName,
    DateTimeOffset StartedAt,
    string DatasetFingerprint,
    string JudgeId,
    string EvaluatorVersion,
    int Iterations,
    IReadOnlyList<CaseResult> Cases);

/// <param name="Error">Ajan ya da değerlendirici çalışamadıysa neden. Ölçülemeyen vaka başarılı sayılmaz.</param>
public sealed record CaseResult(
    string ScenarioId,
    int Iteration,
    AgentTrace? Trace,
    IReadOnlyList<string> SideEffects,
    IReadOnlyList<ContractCheck> Contract,
    IReadOnlyDictionary<string, double> Scores,
    int CacheHits,
    int CacheMisses,
    decimal? Cost,
    string? Error)
{
    public bool ContractPassed => Error is null && Contract.Count > 0 && Contract.All(check => check.Passed);
}

public sealed record ContractCheck(string Name, bool Passed, string Reason);
