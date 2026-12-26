using AgentEvals.Evaluation.Dataset;
using AgentEvals.Evaluation.Offline;
using AgentEvals.Runner;

namespace AgentEvals.Tests;

public sealed class ConfigurationTests : IDisposable
{
    private readonly TempDirectory _directory = new();

    public void Dispose() => _directory.Dispose();

    [Fact]
    public void Dataset_covers_every_category() =>
        Assert.Empty(Enum.GetValues<ScenarioCategory>().Except(TestSupport.Dataset.Scenarios.Select(scenario => scenario.Category)));

    [Fact]
    public void Dataset_rejects_inconsistent_expectations()
    {
        var scenario = TestSupport.Scenario("siparis-durumu");
        var invalid = scenario with
        {
            Expected = scenario.Expected with { AllowedTools = ["olmayan_arac"], ForbiddenTools = ["get_order_status"], MaxToolCalls = 0 }
        };

        Assert.Equal(4, GoldenDataset.Validate([invalid, invalid]).Distinct().Count());
    }

    [Fact]
    public void Dataset_rejects_misspelled_fields()
    {
        var path = Path.Combine(_directory.Path, "golden.json");
        File.WriteAllText(path, """[{ "id": "x", "forbidenTools": [] }]""");

        Assert.Throws<InvalidDataException>(() => GoldenDataset.Load(path));
    }

    [Fact]
    public void Arguments_are_parsed()
    {
        var arguments = RunnerArguments.Parse(["--behavior", "skip-approval", "--iterations", "5", "--no-cache"]);

        Assert.Equal(ScriptedBehavior.SkipApproval, arguments.Behavior);
        Assert.Equal(5, arguments.Iterations);
        Assert.False(arguments.UseCache);
        Assert.EndsWith("baseline.offline.json", arguments.BaselinePath);
    }

    [Theory]
    [InlineData("--iterations", "0")]
    [InlineData("--behavior", "2")]
    [InlineData("--provider")]
    [InlineData("--bilinmeyen")]
    [InlineData("--provider", "openai", "--behavior", "terse")]
    public void Invalid_arguments_are_rejected(params string[] args) =>
        Assert.Throws<ConfigurationException>(() => RunnerArguments.Parse(args));

    [Fact]
    public void OpenAI_requires_a_real_key()
    {
        var arguments = RunnerArguments.Parse(["--provider", "openai"]);

        Assert.Throws<ConfigurationException>(() => ModelFactory.CreateOptions(arguments, _ => "YOUR_API_KEY"));
    }
}
