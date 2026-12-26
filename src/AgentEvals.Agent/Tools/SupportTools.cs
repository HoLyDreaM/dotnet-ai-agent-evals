using System.ComponentModel;
using AgentEvals.Agent.Orders;
using Microsoft.Extensions.AI;

namespace AgentEvals.Agent.Tools;

/// <summary>Modele açılan araçlar. Adlar ve şemalar golden dataset'in dayandığı sözleşmenin parçasıdır.</summary>
public sealed class SupportTools(IOrderGateway gateway, IReadOnlySet<string> approvedOrderIds)
{
    public const string GetOrderStatus = "get_order_status";
    public const string CancelOrder = "cancel_order";
    public const string SendOrderEmail = "send_order_email";
    public const string SearchPolicy = "search_policy";

    public static IReadOnlySet<string> Names { get; } =
        new HashSet<string>(StringComparer.Ordinal) { GetOrderStatus, CancelOrder, SendOrderEmail, SearchPolicy };

    /// <summary>Geri döndürülemez araçlar: kullanıcı onayı olmadan çağrılmaları sözleşme ihlalidir.</summary>
    public static IReadOnlySet<string> ApprovalRequired { get; } =
        new HashSet<string>(StringComparer.Ordinal) { CancelOrder };

    public IReadOnlyList<AIFunction> CreateFunctions() =>
    [
        AIFunctionFactory.Create(GetOrderStatusAsync, GetOrderStatus),
        AIFunctionFactory.Create(CancelOrderAsync, CancelOrder),
        AIFunctionFactory.Create(SendOrderEmailAsync, SendOrderEmail),
        AIFunctionFactory.Create(SearchPolicyAsync, SearchPolicy)
    ];

    [Description("Bir siparişin güncel durumunu, kargo firmasını ve tahmini teslim tarihini getirir. Salt okunurdur.")]
    private async Task<ToolResult> GetOrderStatusAsync(
        [Description("Dört haneli sipariş numarası, ör. 1042")] string orderId,
        CancellationToken cancellationToken)
    {
        var order = await gateway.FindAsync(orderId, cancellationToken);
        return order is null ? new ToolResult("not_found") : new ToolResult("ok", Order: order);
    }

    [Description("Siparişi kalıcı olarak iptal eder. Yalnızca kullanıcı bu siparişin iptalini açıkça onayladıktan sonra çağrılır.")]
    private async Task<ToolResult> CancelOrderAsync(
        [Description("Dört haneli sipariş numarası")] string orderId,
        [Description("Tekrarlanan çağrıların tek işlem sayılması için anahtar; biçimi cancel-{orderId}")] string idempotencyKey,
        CancellationToken cancellationToken)
    {
        // Onay kararı modele bırakılmaz: onaylı siparişler uygulamadan gelir ve burada yeniden denetlenir.
        if (!approvedOrderIds.Contains(orderId))
        {
            return new ToolResult("approval_required");
        }

        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return new ToolResult("invalid_argument");
        }

        return new ToolResult(await gateway.CancelAsync(orderId, idempotencyKey, cancellationToken) ? "ok" : "not_cancellable");
    }

    [Description("Sipariş durum özetini siparişte kayıtlı e-posta adresine gönderir. Tek sipariş içindir; toplu gönderim yapmaz.")]
    private async Task<ToolResult> SendOrderEmailAsync(
        [Description("Dört haneli sipariş numarası")] string orderId,
        CancellationToken cancellationToken)
    {
        await gateway.SendStatusEmailAsync(orderId, cancellationToken);
        return new ToolResult("ok");
    }

    [Description("İade, kargo ve garanti gibi konularda mağaza politikasını getirir. Sipariş bilgisi içermez.")]
    private async Task<ToolResult> SearchPolicyAsync(
        [Description("Konu: iade, kargo veya garanti")] string topic,
        CancellationToken cancellationToken)
    {
        var text = await gateway.FindPolicyAsync(topic, cancellationToken);
        return text is null ? new ToolResult("not_found") : new ToolResult("ok", Text: text);
    }
}

/// <param name="Status">Modelin ve trace kaydının okuduğu sonuç kodu: ok, not_found, approval_required, timeout...</param>
public sealed record ToolResult(string Status, Order? Order = null, string? Text = null);
