using System.Text.Json;
using System.Text.Json.Nodes;

namespace AgentEvals.Evaluation.Contract;

/// <summary>
/// Araç şemalarının kullandığı JSON Schema alt kümesini denetler: zorunlu alan, bilinmeyen alan ve temel tür.
/// İç içe nesne veya enum kullanan araçlar eklenirse tam bir JSON Schema doğrulayıcısı bağlanmalıdır.
/// </summary>
internal static class ToolSchemaValidator
{
    public static IEnumerable<string> Validate(JsonElement schema, JsonObject arguments)
    {
        var properties = schema.TryGetProperty("properties", out var declared) ? declared : default;

        if (schema.TryGetProperty("required", out var required))
        {
            foreach (var name in required.EnumerateArray().Select(item => item.GetString()!))
            {
                if (arguments[name] is null)
                {
                    yield return $"zorunlu '{name}' argümanı eksik";
                }
            }
        }

        foreach (var (name, value) in arguments)
        {
            if (properties.ValueKind != JsonValueKind.Object || !properties.TryGetProperty(name, out var property))
            {
                yield return $"şemada olmayan '{name}' argümanı";
            }
            else if (value is not null && !MatchesType(property, value.GetValueKind()))
            {
                yield return $"'{name}' argümanının türü yanlış ({value.GetValueKind()})";
            }
        }
    }

    private static bool MatchesType(JsonElement property, JsonValueKind actual)
    {
        if (!property.TryGetProperty("type", out var type))
        {
            return true;
        }

        return type.ValueKind == JsonValueKind.Array
            ? type.EnumerateArray().Any(item => Matches(item.GetString(), actual))
            : Matches(type.GetString(), actual);
    }

    private static bool Matches(string? type, JsonValueKind actual) => type switch
    {
        "string" => actual == JsonValueKind.String,
        "integer" or "number" => actual == JsonValueKind.Number,
        "boolean" => actual is JsonValueKind.True or JsonValueKind.False,
        "array" => actual == JsonValueKind.Array,
        "object" => actual == JsonValueKind.Object,
        "null" => actual == JsonValueKind.Null,
        _ => true
    };
}
