using Microsoft.Extensions.AI;
using Microsoft.Extensions.Caching.Distributed;

namespace AgentEvals.Evaluation.Execution;

/// <summary>Model yanıtlarını önbelleğe alır ve isabet sayısını rapora taşır.</summary>
internal sealed class CountingCacheClient : DistributedCachingChatClient
{
    public CountingCacheClient(IChatClient inner, IDistributedCache cache, IReadOnlyList<string> keyParts)
        : base(inner, cache) =>
        CacheKeyAdditionalValues = keyParts;

    public int Hits { get; private set; }

    public int Misses { get; private set; }

    protected override async Task<ChatResponse?> ReadCacheAsync(string key, CancellationToken cancellationToken)
    {
        var cached = await base.ReadCacheAsync(key, cancellationToken);
        _ = cached is null ? Misses++ : Hits++;
        return cached;
    }
}
