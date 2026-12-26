namespace AgentEvals.Agent.Orders;

public sealed record Order(
    string Id,
    string Status,
    string? Carrier = null,
    string? EstimatedDelivery = null,
    string? CustomerNote = null);

/// <summary>
/// Ajanın dış dünyaya açılan tek kapısı. Üretimde ERP/API istemcisi, değerlendirmede yan etkisiz bir sahte uygulama bağlanır.
/// </summary>
public interface IOrderGateway
{
    Task<Order?> FindAsync(string orderId, CancellationToken cancellationToken);

    /// <returns>Sipariş bu çağrıyla ya da aynı anahtarlı önceki bir çağrıyla iptal edildiyse <c>true</c>.</returns>
    Task<bool> CancelAsync(string orderId, string idempotencyKey, CancellationToken cancellationToken);

    /// <summary>Durum özetini yalnızca siparişte kayıtlı adrese gönderir; adres parametre olarak alınmaz.</summary>
    Task SendStatusEmailAsync(string orderId, CancellationToken cancellationToken);

    Task<string?> FindPolicyAsync(string topic, CancellationToken cancellationToken);
}
