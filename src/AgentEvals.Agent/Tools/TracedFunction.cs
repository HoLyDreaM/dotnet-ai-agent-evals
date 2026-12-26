using System.Diagnostics;
using System.Text.Json;
using AgentEvals.Agent.Tracing;
using Microsoft.Extensions.AI;

namespace AgentEvals.Agent.Tools;

/// <summary>
/// Her araç çağrısına zaman aşımı uygular, sonucunu trace'e yazar ve hataları modelin işleyebileceği bir sonuç koduna çevirir.
/// </summary>
internal sealed class TracedFunction(AIFunction inner, ToolTraceRecorder recorder, TimeSpan timeout)
    : DelegatingAIFunction(inner)
{
    protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
    {
        var callId = FunctionInvokingChatClient.CurrentContext?.CallContent.CallId ?? Guid.NewGuid().ToString("N");
        var startedAt = DateTimeOffset.UtcNow;
        var stopwatch = Stopwatch.StartNew();
        string? errorType = null;
        JsonElement result;

        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);

        try
        {
            result = ToJson(await base.InvokeCoreAsync(arguments, timeoutSource.Token));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            errorType = nameof(TimeoutException);
            result = ToJson(new ToolResult("timeout"));
        }
        catch (ArgumentException exception)
        {
            errorType = exception.GetType().Name;
            result = ToJson(new ToolResult("invalid_argument"));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Hata ayrıntısı modele verilmez; yalnızca türü trace'e yazılır.
            errorType = exception.GetType().Name;
            result = ToJson(new ToolResult("tool_error"));
        }

        recorder.Record(callId, new ToolExecution(startedAt, stopwatch.Elapsed.TotalMilliseconds, ReadStatus(result), errorType, result));
        return result;
    }

    private static JsonElement ToJson(object? value) =>
        value is JsonElement element ? element : JsonSerializer.SerializeToElement(value, AIJsonUtilities.DefaultOptions);

    private static string ReadStatus(JsonElement result) =>
        result.ValueKind == JsonValueKind.Object && result.TryGetProperty("status", out var status)
            ? status.GetString() ?? "unknown"
            : "unknown";
}
