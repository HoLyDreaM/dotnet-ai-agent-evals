using AgentEvals.Agent;
using AgentEvals.Evaluation.Dataset;
using AgentEvals.Evaluation.Execution;
using AgentEvals.Evaluation.Gate;
using AgentEvals.Evaluation.Offline;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.AI.Evaluation;

namespace AgentEvals.Tests;

internal static class TestSupport
{
    public static readonly DateOnly Today = new(2026, 12, 26);

    public static string EvalsDirectory { get; } = FindEvals();

    public static GoldenDataset Dataset { get; } = GoldenDataset.Load(Path.Combine(EvalsDirectory, "golden.json"));

    public static GatePolicy Policy { get; } = GateFiles.LoadPolicy(Path.Combine(EvalsDirectory, "gate.json"));

    public static Baseline Baseline { get; } = GateFiles.LoadBaseline(Path.Combine(EvalsDirectory, "baseline.offline.json"))!;

    public static Scenario Scenario(string id) => Dataset.Scenarios.Single(scenario => scenario.Id == id);

    public static EvalOptions Options(string output, IChatClient model, string modelId, int iterations = 1) => new()
    {
        OutputDirectory = output,
        Iterations = iterations,
        AgentModel = model,
        Agent = new AgentSettings(modelId, ToolTimeout: TimeSpan.FromMilliseconds(250)),
        JudgeId = OfflineJudge.Id,
        CreateJudge = (scenario, trace) => new ChatConfiguration(new OfflineJudge(scenario, trace))
    };

    public static async Task<EvalRun> RunAsync(ScriptedBehavior behavior, string output, int iterations = 1)
    {
        var model = new ScriptedAgentModel(behavior);
        return await new EvalRunner(Dataset, Options(output, model, model.ModelId, iterations)).RunAsync();
    }

    private static string FindEvals()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "evals");
            if (File.Exists(Path.Combine(candidate, "golden.json")))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException("evals dizini bulunamadı.");
    }
}

public sealed class TempDirectory : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("agent-evals-").FullName;

    public void Dispose() => Directory.Delete(Path, recursive: true);
}

/// <summary>Verilen yanıtları sırayla döndüren model.</summary>
internal sealed class QueueModel(params AIContent[] replies) : IChatClient
{
    private readonly Queue<AIContent> _replies = new(replies);

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, [_replies.Dequeue()])));

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }
}
