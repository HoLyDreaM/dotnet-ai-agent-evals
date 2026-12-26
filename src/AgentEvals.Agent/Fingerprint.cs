using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.AI;

namespace AgentEvals.Agent;

/// <summary>Prompt, şema ve veri kümesi sürümlerini karşılaştırmak için kısa ve kararlı içerik özeti.</summary>
public static class Fingerprint
{
    public static string OfText(string text)
    {
        // Satır sonu farkı (Windows/Linux checkout) içerik değişikliği sayılmaz.
        var normalized = text.ReplaceLineEndings("\n");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)))[..12].ToLowerInvariant();
    }

    public static string OfTools(IEnumerable<AIFunction> tools) =>
        OfText(string.Join('\n', tools
            .OrderBy(tool => tool.Name, StringComparer.Ordinal)
            .Select(tool => $"{tool.Name}|{tool.Description}|{tool.JsonSchema.GetRawText()}")));
}
