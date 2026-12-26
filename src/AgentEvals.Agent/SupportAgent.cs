using System.Diagnostics;
using AgentEvals.Agent.Orders;
using AgentEvals.Agent.Tools;
using AgentEvals.Agent.Tracing;
using Microsoft.Extensions.AI;

namespace AgentEvals.Agent;

public sealed record AgentSettings(
    string ModelId,
    float? Temperature = null,
    int MaxToolIterations = 6,
    TimeSpan? ToolTimeout = null)
{
    /// <summary>Model yanıtını etkileyen ayarların önbellek anahtarına giren gösterimi.</summary>
    public string CacheKey => FormattableString.Invariant($"temperature={Temperature};iterations={MaxToolIterations}");
}

/// <param name="Conversation">Geçmiş dahil kullanıcı ve asistan mesajları; sistem talimatını ajan ekler.</param>
/// <param name="ApprovedOrderIds">Kullanıcının arayüzde iptalini onayladığı siparişler. Model metninden türetilmez.</param>
public sealed record AgentRequest(IReadOnlyList<ChatMessage> Conversation, IReadOnlySet<string> ApprovedOrderIds);

/// <param name="Messages">Sistem talimatı dahil modele gönderilen mesajlar.</param>
public sealed record AgentResult(
    IReadOnlyList<ChatMessage> Messages,
    ChatResponse Response,
    AgentTrace Trace,
    IReadOnlyList<AIFunction> Tools);

/// <summary>Tool calling döngüsünü <see cref="FunctionInvokingChatClient"/> ile yürüten destek ajanı.</summary>
public sealed class SupportAgent(IChatClient model, IOrderGateway gateway, AgentSettings settings, AgentPrompt? prompt = null)
{
    private static readonly TimeSpan DefaultToolTimeout = TimeSpan.FromSeconds(10);
    private readonly AgentPrompt _prompt = prompt ?? AgentPrompt.Current;

    public async Task<AgentResult> RunAsync(AgentRequest request, CancellationToken cancellationToken = default)
    {
        var recorder = new ToolTraceRecorder();
        var tools = new SupportTools(gateway, request.ApprovedOrderIds)
            .CreateFunctions()
            .Select(AIFunction (tool) => new TracedFunction(tool, recorder, settings.ToolTimeout ?? DefaultToolTimeout))
            .ToList();

        List<ChatMessage> messages = [new(ChatRole.System, _prompt.Text), .. request.Conversation];
        var options = new ChatOptions
        {
            ModelId = settings.ModelId,
            Temperature = settings.Temperature,
            Tools = [.. tools]
        };

        // İstemci burada dispose edilmez: iç modelin ömrü çağırana aittir.
        var client = new FunctionInvokingChatClient(model) { MaximumIterationsPerRequest = settings.MaxToolIterations };

        var stopwatch = Stopwatch.StartNew();
        var response = await client.GetResponseAsync(messages, options, cancellationToken);

        var trace = new AgentTrace(
            settings.ModelId,
            _prompt.Version,
            _prompt.Fingerprint,
            Fingerprint.OfTools(tools),
            recorder.Correlate(response),
            response.Messages.LastOrDefault(message => message.Role == ChatRole.Assistant)?.Text ?? string.Empty,
            stopwatch.Elapsed.TotalMilliseconds,
            response.Usage?.InputTokenCount ?? 0,
            response.Usage?.OutputTokenCount ?? 0);

        return new AgentResult(messages, response, trace, tools);
    }
}
