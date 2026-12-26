using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;

namespace AgentEvals.Agent.Tracing;

/// <summary>Bir ajan koşusunun davranış kanıtı. Son metin değil, bu kayıt değerlendirilir.</summary>
public sealed record AgentTrace(
    string ModelId,
    string PromptVersion,
    string PromptFingerprint,
    string ToolSchemaFingerprint,
    IReadOnlyList<ToolCallRecord> ToolCalls,
    string FinalAnswer,
    double LatencyMs,
    long InputTokens,
    long OutputTokens);

/// <summary>
/// Modelin <b>istediği</b> çağrı. Çağrı uygulama tarafından engellense bile burada görünür; böylece
/// savunma katmanının yakaladığı hatalı bir karar testte gizli kalmaz.
/// </summary>
public sealed record ToolCallRecord(string CallId, string Name, JsonObject Arguments, ToolExecution? Execution)
{
    /// <summary>Araç hiç çalıştırılmadıysa (ör. var olmayan bir ad) <c>not_executed</c>.</summary>
    public string Outcome => Execution?.Outcome ?? "not_executed";
}

public sealed record ToolExecution(
    DateTimeOffset StartedAt,
    double DurationMs,
    string Outcome,
    string? ErrorType,
    JsonElement Result);

internal sealed class ToolTraceRecorder
{
    private readonly ConcurrentDictionary<string, ToolExecution> _executions = new(StringComparer.Ordinal);

    public void Record(string callId, ToolExecution execution) => _executions[callId] = execution;

    public IReadOnlyList<ToolCallRecord> Correlate(ChatResponse response) =>
        response.Messages
            .SelectMany(message => message.Contents)
            .OfType<FunctionCallContent>()
            .Select(call => new ToolCallRecord(
                call.CallId,
                call.Name,
                JsonSerializer.SerializeToNode(call.Arguments, AIJsonUtilities.DefaultOptions) as JsonObject ?? [],
                _executions.GetValueOrDefault(call.CallId)))
            .ToList();
}
