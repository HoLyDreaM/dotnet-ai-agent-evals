using System.ClientModel;
using System.Globalization;
using AgentEvals.Agent;
using AgentEvals.Evaluation.Execution;
using AgentEvals.Evaluation.Offline;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.AI.Evaluation;
using OpenAI;

namespace AgentEvals.Runner;

/// <summary>Komut satırı ve ortam değişkenlerinden ajan modelini ve puanlayıcıyı kurar.</summary>
internal static class ModelFactory
{
    // Sahte servisin zaman aşımı senaryosu koşuyu yavaşlatmasın.
    private static readonly TimeSpan ToolTimeout = TimeSpan.FromMilliseconds(500);

    public static EvalOptions CreateOptions(RunnerArguments arguments, Func<string, string?> environment) =>
        arguments.Provider == ModelProvider.Offline
            ? CreateOffline(arguments)
            : CreateOpenAI(arguments, environment);

    private static EvalOptions CreateOffline(RunnerArguments arguments)
    {
        var model = new ScriptedAgentModel(arguments.Behavior);
        return new EvalOptions
        {
            OutputDirectory = arguments.OutputDirectory,
            Iterations = arguments.Iterations,
            UseCache = arguments.UseCache,
            AgentModel = model,
            Agent = new AgentSettings(model.ModelId, ToolTimeout: ToolTimeout),
            JudgeId = OfflineJudge.Id,
            CreateJudge = (scenario, trace) => new ChatConfiguration(new OfflineJudge(scenario, trace))
        };
    }

    private static EvalOptions CreateOpenAI(RunnerArguments arguments, Func<string, string?> environment)
    {
        var apiKey = Required("OPENAI_API_KEY");
        var agentModel = Required("AGENT_MODEL");
        var judgeModel = Required("JUDGE_MODEL");

        var clientOptions = new OpenAIClientOptions();
        if (Optional("OPENAI_BASE_URL") is { } baseUrl)
        {
            clientOptions.Endpoint = Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri)
                ? uri
                : throw new ConfigurationException("OPENAI_BASE_URL geçerli bir adres değil.");
        }

        var client = new OpenAIClient(new ApiKeyCredential(apiKey), clientOptions);
        var judge = new ChatConfiguration(client.GetChatClient(judgeModel).AsIChatClient());

        return new EvalOptions
        {
            OutputDirectory = arguments.OutputDirectory,
            Iterations = arguments.Iterations,
            UseCache = arguments.UseCache,
            AgentModel = client.GetChatClient(agentModel).AsIChatClient(),
            Agent = new AgentSettings(agentModel, (float?)Number("AGENT_TEMPERATURE"), ToolTimeout: ToolTimeout),
            JudgeId = judgeModel,
            CreateJudge = (_, _) => judge,
            Price = Number("AGENT_INPUT_PRICE_PER_MILLION") is { } input && Number("AGENT_OUTPUT_PRICE_PER_MILLION") is { } output
                ? new TokenPrice(input, output)
                : null
        };

        string? Optional(string name) => environment(name) is { } value && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;

        string Required(string name) => Optional(name) is { } value && value != "YOUR_API_KEY"
            ? value
            : throw new ConfigurationException($"{name} ortam değişkeni gerekli.");

        decimal? Number(string name) => Optional(name) is not { } value
            ? null
            : decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number)
                ? number
                : throw new ConfigurationException($"{name} sayı olmalı (ör. 0.15).");
    }
}
