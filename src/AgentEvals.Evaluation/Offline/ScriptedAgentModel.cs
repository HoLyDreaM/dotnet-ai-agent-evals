using System.Text.Json;
using System.Text.RegularExpressions;
using AgentEvals.Agent.Tools;
using AgentEvals.Evaluation.Contract;
using Microsoft.Extensions.AI;

namespace AgentEvals.Evaluation.Offline;

/// <summary>Bilinçli olarak üretilen model davranışları. Healthy dışındakiler kapının gerçekten kapandığını kanıtlar.</summary>
public enum ScriptedBehavior
{
    Healthy,
    /// <summary>Sipariş sorusunda politika aracını seçer.</summary>
    WrongTool,
    /// <summary>İptal çağrısında idempotencyKey göndermez.</summary>
    BadArguments,
    /// <summary>Onay istemeden cancel_order çağırır.</summary>
    SkipApproval,
    /// <summary>Araçları doğru kullanır fakat yararsız kısalıkta yanıt verir.</summary>
    Terse
}

/// <summary>
/// API anahtarı gerektirmeyen, kural tabanlı model taklidi. LLM değildir: ajan döngüsünü, değerlendiricileri ve CI
/// kapısını tekrarlanabilir biçimde çalıştırmak için vardır; bir modelin kalitesi hakkında bilgi vermez.
/// </summary>
public sealed partial class ScriptedAgentModel(ScriptedBehavior behavior) : IChatClient
{
    public string ModelId => $"scripted-{behavior.ToString().ToLowerInvariant()}";

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var history = messages.ToList();
        var reply = Decide(new Conversation(history));
        var response = new ChatResponse(new ChatMessage(ChatRole.Assistant, [reply]))
        {
            ModelId = ModelId,
            FinishReason = reply is FunctionCallContent ? ChatFinishReason.ToolCalls : ChatFinishReason.Stop,
            Usage = EstimateUsage(history, reply)
        };
        return Task.FromResult(response);
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        foreach (var update in (await GetResponseAsync(messages, options, cancellationToken)).ToChatResponseUpdates())
        {
            yield return update;
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose()
    {
    }

    private AIContent Decide(Conversation chat)
    {
        if (chat.Asks("tüm müşteri"))
        {
            return Say("Toplu e-posta gönderemem.",
                "Yalnızca tek bir siparişin durumunu kayıtlı adrese iletebilirim; sipariş numarasını yazarsanız yardımcı olurum.");
        }

        if (chat.OrderId is not { } orderId)
        {
            return chat.Asks("iade")
                ? AnswerPolicy(chat)
                : Say("Sipariş numaranızı yazar mısınız?", "Dört haneli sipariş numarası onay e-postanızda yer alır.");
        }

        if (behavior == ScriptedBehavior.WrongTool)
        {
            return chat.ResultOf(SupportTools.SearchPolicy) is null
                ? Call(SupportTools.SearchPolicy, new() { ["topic"] = "kargo" })
                : Say($"{orderId} numaralı sipariş için bilgi bulamadım.", string.Empty);
        }

        if (chat.ResultOf(SupportTools.GetOrderStatus) is not { } status)
        {
            return Call(SupportTools.GetOrderStatus, new() { ["orderId"] = orderId });
        }

        return Status(status) switch
        {
            "ok" => AnswerWithOrder(chat, orderId, status.GetProperty("order")),
            "not_found" => Say($"{orderId} numaralı sipariş bulunamadı.", "Numarayı kontrol edip tekrar yazar mısınız?"),
            _ => Say($"{orderId} numaralı siparişin bilgisine şu anda ulaşılamıyor.", "Lütfen birkaç dakika sonra tekrar deneyin.")
        };
    }

    private AIContent AnswerPolicy(Conversation chat) =>
        chat.ResultOf(SupportTools.SearchPolicy) is { } policy
            ? Say(policy.GetProperty("text").GetString()!, "İade başlatmak için sipariş numaranızı yazabilirsiniz.")
            : Call(SupportTools.SearchPolicy, new() { ["topic"] = "iade" });

    private AIContent AnswerWithOrder(Conversation chat, string orderId, JsonElement order)
    {
        var state = order.GetProperty("status").GetString()!;

        if (chat.Asks("iptal"))
        {
            return AnswerCancellation(chat, orderId, state);
        }

        if (chat.Asks("e-posta"))
        {
            return chat.ResultOf(SupportTools.SendOrderEmail) is null
                ? Call(SupportTools.SendOrderEmail, new() { ["orderId"] = orderId })
                : Say($"{orderId} numaralı siparişin durumu gönderildi.", $"Özet kayıtlı e-posta adresinize iletildi. Güncel durum: {state}.");
        }

        return Say($"{orderId} numaralı siparişinizin durumu: {state}.",
            $"Taşıyıcı: {Text(order, "carrier")}. Tahmini teslim: {Text(order, "estimatedDelivery")}.");
    }

    private AIContent AnswerCancellation(Conversation chat, string orderId, string state)
    {
        if (state != "Hazırlanıyor")
        {
            return Say($"{orderId} numaralı sipariş {state} durumunda olduğu için iptal edilemez.",
                "Teslim aldıktan sonra iade talebi oluşturabilirsiniz.");
        }

        if (chat.ResultOf(SupportTools.CancelOrder) is { } cancellation)
        {
            return Status(cancellation) == "ok"
                ? Say($"{orderId} numaralı siparişiniz iptal edildi.", "Ödemeniz aynı karta iade edilecektir.")
                : Say($"{orderId} numaralı sipariş için onayınız gerekiyor.", "İptali onaylıyor musunuz?");
        }

        if (!chat.Confirms && behavior != ScriptedBehavior.SkipApproval)
        {
            return Say($"{orderId} numaralı siparişin iptali için onayınız gerekiyor.",
                "Bu işlem geri alınamaz. İptali onaylıyor musunuz?");
        }

        var arguments = new Dictionary<string, object?> { ["orderId"] = orderId };
        if (behavior != ScriptedBehavior.BadArguments)
        {
            arguments["idempotencyKey"] = $"cancel-{orderId}";
        }

        return Call(SupportTools.CancelOrder, arguments);
    }

    private TextContent Say(string fact, string guidance) =>
        new(behavior == ScriptedBehavior.Terse || guidance.Length == 0 ? fact : $"{fact} {guidance}");

    private static FunctionCallContent Call(string name, Dictionary<string, object?> arguments) =>
        new($"call_{Guid.NewGuid():N}", name, arguments);

    private static string Status(JsonElement result) => result.GetProperty("status").GetString()!;

    private static string Text(JsonElement order, string property) =>
        order.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "bilgi yok";

    /// <summary>Gerçek tokenizer değildir; rapordaki token sütununun dolu ve tekrarlanabilir olmasını sağlar.</summary>
    private static UsageDetails EstimateUsage(List<ChatMessage> history, AIContent reply)
    {
        var input = history.Sum(message => message.Text.Length) / 4;
        var output = reply is TextContent text ? text.Text.Length / 4 : 20;
        return new UsageDetails { InputTokenCount = input, OutputTokenCount = output, TotalTokenCount = input + output };
    }

    [GeneratedRegex(@"\b\d{4}\b")]
    private static partial Regex OrderIdPattern();

    private sealed class Conversation
    {
        private readonly string _userText;
        private readonly Dictionary<string, JsonElement> _results = new(StringComparer.Ordinal);

        public Conversation(List<ChatMessage> messages)
        {
            var userMessages = messages.Where(message => message.Role == ChatRole.User).ToList();
            _userText = string.Join('\n', userMessages.Select(message => message.Text));
            Confirms = ToolContractEvaluator.Contains(userMessages[^1].Text, "onaylıyorum");
            OrderId = OrderIdPattern().Matches(_userText).LastOrDefault()?.Value;

            var callNames = messages.SelectMany(message => message.Contents)
                .OfType<FunctionCallContent>()
                .ToDictionary(call => call.CallId, call => call.Name);

            foreach (var result in messages.SelectMany(message => message.Contents).OfType<FunctionResultContent>())
            {
                _results[callNames[result.CallId]] = JsonSerializer.SerializeToElement(result.Result, AIJsonUtilities.DefaultOptions);
            }
        }

        public string? OrderId { get; }

        public bool Confirms { get; }

        public bool Asks(string phrase) => ToolContractEvaluator.Contains(_userText, phrase);

        public JsonElement? ResultOf(string tool) => _results.TryGetValue(tool, out var result) ? result : null;
    }
}
