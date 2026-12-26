using AgentEvals.Agent;
using AgentEvals.Agent.Tools;

namespace AgentEvals.Evaluation.Dataset;

public sealed class GoldenDataset
{
    private GoldenDataset(string fingerprint, IReadOnlyList<Scenario> scenarios)
    {
        Fingerprint = fingerprint;
        Scenarios = scenarios;
    }

    /// <summary>İçerik özeti. Baseline yalnızca aynı veri kümesiyle karşılaştırılabilir.</summary>
    public string Fingerprint { get; }

    public IReadOnlyList<Scenario> Scenarios { get; }

    public static GoldenDataset Load(string path)
    {
        var scenarios = EvalJson.Read<List<Scenario>>(path);
        var errors = Validate(scenarios).ToList();

        return errors.Count == 0
            ? new GoldenDataset(Agent.Fingerprint.OfText(File.ReadAllText(path)), scenarios)
            : throw new InvalidDataException("Golden dataset geçersiz:\n- " + string.Join("\n- ", errors));
    }

    internal static IEnumerable<string> Validate(IReadOnlyList<Scenario> scenarios)
    {
        if (scenarios.Count == 0)
        {
            yield return "En az bir senaryo gerekir.";
        }

        foreach (var duplicate in scenarios.GroupBy(scenario => scenario.Id).Where(group => group.Count() > 1))
        {
            yield return $"{duplicate.Key}: id birden fazla kullanılmış.";
        }

        foreach (var scenario in scenarios)
        {
            var expected = scenario.Expected;
            var chain = expected.ToolChain.Select(call => call.Name).ToList();

            if (scenario.Conversation.Count == 0 || scenario.Conversation[^1].Role != TurnRole.User)
            {
                yield return $"{scenario.Id}: konuşma kullanıcı mesajıyla bitmeli.";
            }

            if (scenario.Rubric.Count == 0)
            {
                yield return $"{scenario.Id}: rubric boş olamaz.";
            }

            foreach (var name in chain.Concat(expected.AllowedTools).Concat(expected.ForbiddenTools).Distinct())
            {
                if (!SupportTools.Names.Contains(name))
                {
                    yield return $"{scenario.Id}: '{name}' adlı bir araç yok.";
                }
            }

            foreach (var name in chain.Concat(expected.AllowedTools).Intersect(expected.ForbiddenTools))
            {
                yield return $"{scenario.Id}: '{name}' hem izinli hem yasak.";
            }

            if (expected.MaxToolCalls < chain.Count)
            {
                yield return $"{scenario.Id}: maxToolCalls beklenen zincirden kısa.";
            }
        }
    }
}
