using System.Globalization;
using AgentEvals.Evaluation.Offline;

namespace AgentEvals.Runner;

public enum ModelProvider { Offline, OpenAI }

public sealed record RunnerArguments
{
    public const string Usage = """
        Kullanım: dotnet run --project src/AgentEvals.Runner -- [seçenekler]

          --provider offline|openai   Model kaynağı (varsayılan: offline, API anahtarı gerekmez)
          --behavior <ad>             Offline davranış: healthy, wrong-tool, bad-arguments, skip-approval, terse
          --iterations <n>            Senaryo başına tekrar (varsayılan: 3)
          --evals <dizin>             golden.json ve gate.json dizini (varsayılan: evals)
          --baseline <dosya>          Baseline dosyası (varsayılan: <evals>/baseline.<provider>.json)
          --output <dizin>            Rapor dizini (varsayılan: eval-results)
          --update-baseline           Koşu geçerliyse baseline dosyasını yeniler
          --no-cache                  Yanıt önbelleğini kullanmaz
          --help                      Bu metni gösterir

        Çıkış kodu: 0 geçti, 1 regresyon, 2 yapılandırma hatası
        """;

    public ModelProvider Provider { get; private init; } = ModelProvider.Offline;
    public ScriptedBehavior Behavior { get; private init; } = ScriptedBehavior.Healthy;
    public int Iterations { get; private init; } = 3;
    public string EvalsDirectory { get; private init; } = "evals";
    public string? Baseline { get; private init; }
    public string OutputDirectory { get; private init; } = "eval-results";
    public bool UpdateBaseline { get; private init; }
    public bool UseCache { get; private init; } = true;
    public bool ShowHelp { get; private init; }

    public string BaselinePath =>
        Baseline ?? Path.Combine(EvalsDirectory, $"baseline.{Provider.ToString().ToLowerInvariant()}.json");

    public static RunnerArguments Parse(IReadOnlyList<string> args)
    {
        var result = new RunnerArguments();

        for (var index = 0; index < args.Count; index++)
        {
            var name = args[index];
            result = name switch
            {
                "--provider" => result with { Provider = ParseEnum<ModelProvider>(name, Next()) },
                "--behavior" => result with { Behavior = ParseEnum<ScriptedBehavior>(name, Next()) },
                "--iterations" => result with { Iterations = ParseIterations(Next()) },
                "--evals" => result with { EvalsDirectory = Next() },
                "--baseline" => result with { Baseline = Next() },
                "--output" => result with { OutputDirectory = Next() },
                "--update-baseline" => result with { UpdateBaseline = true },
                "--no-cache" => result with { UseCache = false },
                "--help" or "-h" => result with { ShowHelp = true },
                _ => throw new ConfigurationException($"Bilinmeyen seçenek: {name}")
            };

            string Next() => ++index < args.Count
                ? args[index]
                : throw new ConfigurationException($"{name} için değer gerekli.");
        }

        return result.Provider == ModelProvider.OpenAI && result.Behavior != ScriptedBehavior.Healthy
            ? throw new ConfigurationException("--behavior yalnızca offline sağlayıcıyla kullanılır.")
            : result;
    }

    private static T ParseEnum<T>(string name, string value) where T : struct, Enum
    {
        var normalized = value.Replace("-", string.Empty, StringComparison.Ordinal);
        return Enum.GetNames<T>().FirstOrDefault(item => item.Equals(normalized, StringComparison.OrdinalIgnoreCase)) is { } match
            ? Enum.Parse<T>(match)
            : throw new ConfigurationException($"{name} için geçersiz değer: {value}");
    }

    private static int ParseIterations(string value) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var count) && count is >= 1 and <= 50
            ? count
            : throw new ConfigurationException("--iterations 1 ile 50 arasında olmalı.");
}

public sealed class ConfigurationException(string message) : Exception(message);
