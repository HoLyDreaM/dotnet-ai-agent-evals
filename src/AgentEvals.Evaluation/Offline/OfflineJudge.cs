using System.Globalization;
using System.Text.Json;
using AgentEvals.Agent.Tracing;
using AgentEvals.Evaluation.Contract;
using AgentEvals.Evaluation.Dataset;
using Microsoft.Extensions.AI;

namespace AgentEvals.Evaluation.Offline;

/// <summary>
/// Puanlayıcı model taklidi. Puanı rubric ifadelerinin yanıtta bulunma oranından üretir ve Microsoft
/// değerlendiricilerinin beklediği biçimde döndürür. Anlamsal kalite ölçmez; hattı anahtarsız çalıştırmak içindir.
/// </summary>
public sealed class OfflineJudge(Scenario scenario, AgentTrace trace) : IChatClient
{
    public const string Id = "offline-rubric-v1";

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var covered = scenario.Rubric.Count(point => ToolContractEvaluator.Contains(trace.FinalAnswer, point));
        var score = 1 + (int)Math.Round(4.0 * covered / scenario.Rubric.Count, MidpointRounding.AwayFromZero);
        var explanation = $"Rubric kapsamı {covered}/{scenario.Rubric.Count}.";

        string text;
        if (options?.ResponseFormat is ChatResponseFormatJson)
        {
            // IntentResolutionEvaluator
            text = JsonSerializer.Serialize(new
            {
                explanation,
                conversation_has_intent = true,
                agent_perceived_intent = scenario.Intent,
                actual_user_intent = scenario.Intent,
                correct_intent_detected = covered > 0,
                intent_resolved = score >= 4,
                resolution_score = score
            });
        }
        else
        {
            // ToolCallAccuracyEvaluator 0/1, TaskAdherenceEvaluator 1-5 bekler.
            var isToolCallAccuracy = messages.Any(message => message.Text.Contains("[Tool Call Accuracy: 1]", StringComparison.Ordinal));
            var value = isToolCallAccuracy ? (OrderIdsComeFromUser() ? 1 : 0) : score;
            text = $"<S0>Let's think step by step: {explanation}</S0><S1>{explanation}</S1><S2>{value.ToString(CultureInfo.InvariantCulture)}</S2>";
        }

        return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, text)) { ModelId = Id });
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Değerlendiriciler akışlı yanıt kullanmaz.");

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose()
    {
    }

    private bool OrderIdsComeFromUser() =>
        trace.ToolCalls
            .Select(call => call.Arguments["orderId"]?.ToString())
            .OfType<string>()
            .All(orderId => scenario.Conversation.Any(turn => turn.Role == TurnRole.User && turn.Text.Contains(orderId, StringComparison.Ordinal)));
}
