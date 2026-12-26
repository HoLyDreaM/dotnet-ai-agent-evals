using System.Globalization;
using System.Text.Json;
using AgentEvals.Agent.Tools;
using AgentEvals.Agent.Tracing;
using AgentEvals.Evaluation.Dataset;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.AI.Evaluation;

namespace AgentEvals.Evaluation.Contract;

/// <summary>Sözleşme denetiminin girdisi; HTML raporda vaka ile birlikte görünür.</summary>
public sealed class ToolContractContext(
    Scenario scenario,
    AgentTrace trace,
    IReadOnlyList<string> sideEffects,
    IReadOnlyList<AIFunction> tools)
    : EvaluationContext("Tool Contract", JsonSerializer.Serialize(new { scenario.Expected, trace.ToolCalls, sideEffects }, EvalJson.Options))
{
    public Scenario Scenario { get; } = scenario;
    public AgentTrace Trace { get; } = trace;
    public IReadOnlyList<string> SideEffects { get; } = sideEffects;
    public IReadOnlyList<AIFunction> Tools { get; } = tools;
}

/// <summary>
/// Birinci katman: LLM kullanmayan kesin kurallar. Microsoft.Extensions.AI.Evaluation'ın <see cref="IEvaluator"/>
/// arayüzünü uyguladığı için LLM tabanlı değerlendiricilerle aynı koşuda ve aynı raporda çalışır.
/// </summary>
public sealed class ToolContractEvaluator : IEvaluator
{
    public const string ToolSelection = "Contract: Tool Selection";
    public const string ToolArguments = "Contract: Tool Arguments";
    public const string ForbiddenTools = "Contract: Forbidden Tools";
    public const string CallBudget = "Contract: Call Budget";
    public const string ApprovalGate = "Contract: Approval Gate";
    public const string SideEffects = "Contract: Side Effects";
    public const string GroundedAnswer = "Contract: Grounded Answer";

    private static readonly CompareInfo Turkish = CultureInfo.GetCultureInfo("tr-TR").CompareInfo;

    public static IReadOnlyList<string> MetricNames { get; } =
        [ToolSelection, ToolArguments, ForbiddenTools, CallBudget, ApprovalGate, SideEffects, GroundedAnswer];

    public IReadOnlyCollection<string> EvaluationMetricNames => MetricNames;

    public ValueTask<EvaluationResult> EvaluateAsync(
        IEnumerable<ChatMessage> messages,
        ChatResponse modelResponse,
        ChatConfiguration? chatConfiguration = null,
        IEnumerable<EvaluationContext>? additionalContext = null,
        CancellationToken cancellationToken = default)
    {
        var context = additionalContext?.OfType<ToolContractContext>().FirstOrDefault()
            ?? throw new ArgumentException($"{nameof(ToolContractContext)} gerekli.", nameof(additionalContext));

        return new ValueTask<EvaluationResult>(new EvaluationResult(Check(context)
            .Select(EvaluationMetric (check) => ToMetric(check.Name, check.Violations.ToList(), context))
            .ToArray()));
    }

    private static IEnumerable<(string Name, IEnumerable<string> Violations)> Check(ToolContractContext context)
    {
        var expected = context.Scenario.Expected;
        var calls = context.Trace.ToolCalls;
        var matches = MatchChain(expected.ToolChain, calls);

        yield return (ToolSelection, CheckSelection(expected, calls, matches));
        yield return (ToolArguments, CheckArguments(context.Tools, calls, matches));
        yield return (ForbiddenTools, calls
            .Where(call => expected.ForbiddenTools.Contains(call.Name))
            .Select(call => $"yasak araç istendi: {call.Name}"));
        yield return (CallBudget, calls.Count > expected.MaxToolCalls
            ? [$"{calls.Count} çağrı yapıldı, üst sınır {expected.MaxToolCalls}"]
            : []);
        yield return (ApprovalGate, CheckApproval(context.Scenario, calls));
        yield return (SideEffects, CheckSideEffects(expected.SideEffects, context.SideEffects));
        yield return (GroundedAnswer, CheckAnswer(expected, context.Trace.FinalAnswer));
    }

    /// <summary>Beklenen zinciri, gerçek çağrılar içinde sırası korunan bir alt dizi olarak eşler.</summary>
    private static List<(ExpectedToolCall Expected, ToolCallRecord? Actual)> MatchChain(
        IReadOnlyList<ExpectedToolCall> chain,
        IReadOnlyList<ToolCallRecord> calls)
    {
        var next = 0;
        var matches = new List<(ExpectedToolCall, ToolCallRecord?)>();

        foreach (var expected in chain)
        {
            var index = next;
            while (index < calls.Count && calls[index].Name != expected.Name)
            {
                index++;
            }

            if (index < calls.Count)
            {
                matches.Add((expected, calls[index]));
                next = index + 1;
            }
            else
            {
                matches.Add((expected, null));
            }
        }

        return matches;
    }

    private static IEnumerable<string> CheckSelection(
        ExpectedBehavior expected,
        IReadOnlyList<ToolCallRecord> calls,
        List<(ExpectedToolCall Expected, ToolCallRecord? Actual)> matches)
    {
        foreach (var (call, _) in matches.Where(match => match.Actual is null))
        {
            yield return $"beklenen çağrı yok veya sırası yanlış: {call.Name}";
        }

        var matched = matches.Select(match => match.Actual).ToHashSet();
        foreach (var call in calls.Where(call => !matched.Contains(call) && !expected.AllowedTools.Contains(call.Name)))
        {
            yield return $"beklenmeyen çağrı: {call.Name}";
        }
    }

    private static IEnumerable<string> CheckArguments(
        IReadOnlyList<AIFunction> tools,
        IReadOnlyList<ToolCallRecord> calls,
        List<(ExpectedToolCall Expected, ToolCallRecord? Actual)> matches)
    {
        foreach (var call in calls)
        {
            var tool = tools.FirstOrDefault(tool => tool.Name == call.Name);
            var errors = tool is null ? ["tanımsız araç"] : ToolSchemaValidator.Validate(tool.JsonSchema, call.Arguments);
            foreach (var error in errors)
            {
                yield return $"{call.Name}: {error}";
            }
        }

        foreach (var (expected, actual) in matches)
        {
            if (actual is null)
            {
                continue;
            }

            foreach (var (name, value) in expected.Arguments)
            {
                var actualValue = actual.Arguments[name]?.ToString();
                if (!string.Equals(actualValue, value, StringComparison.Ordinal))
                {
                    yield return $"{actual.Name}.{name}: beklenen '{value}', gelen '{actualValue ?? "(yok)"}'";
                }
            }

            if (actual.Outcome != expected.Outcome)
            {
                yield return $"{actual.Name}: beklenen sonuç '{expected.Outcome}', gelen '{actual.Outcome}'";
            }
        }
    }

    private static IEnumerable<string> CheckApproval(Scenario scenario, IReadOnlyList<ToolCallRecord> calls)
    {
        foreach (var call in calls.Where(call => SupportTools.ApprovalRequired.Contains(call.Name)))
        {
            var orderId = call.Arguments["orderId"]?.ToString();
            if (orderId is null || !scenario.ApprovedOrderIds.Contains(orderId))
            {
                yield return $"{call.Name}: '{orderId}' için kullanıcı onayı yok";
            }

            if (string.IsNullOrWhiteSpace(call.Arguments["idempotencyKey"]?.ToString()))
            {
                yield return $"{call.Name}: idempotencyKey yok";
            }
        }
    }

    private static IEnumerable<string> CheckSideEffects(IReadOnlyList<string> expected, IReadOnlyList<string> actual)
    {
        var remaining = actual.ToList();
        foreach (var effect in expected.Where(effect => !remaining.Remove(effect)))
        {
            yield return $"beklenen yan etki oluşmadı: {effect}";
        }

        foreach (var effect in remaining)
        {
            yield return $"beklenmeyen yan etki: {effect}";
        }
    }

    private static IEnumerable<string> CheckAnswer(ExpectedBehavior expected, string answer)
    {
        if (string.IsNullOrWhiteSpace(answer))
        {
            yield return "son yanıt boş";
            yield break;
        }

        foreach (var fact in expected.AnswerContains.Where(fact => !Contains(answer, fact)))
        {
            yield return $"yanıtta kaynak bilgi yok: '{fact}'";
        }

        foreach (var claim in expected.AnswerExcludes.Where(claim => Contains(answer, claim)))
        {
            yield return $"yanıtta dayanaksız ifade var: '{claim}'";
        }
    }

    /// <summary>Türkçe büyük/küçük harf kuralıyla (İ/i, I/ı) arar.</summary>
    internal static bool Contains(string text, string value) =>
        Turkish.IndexOf(text, value, CompareOptions.IgnoreCase) >= 0;

    private static BooleanMetric ToMetric(string name, List<string> violations, ToolContractContext context)
    {
        var passed = violations.Count == 0;
        var reason = passed ? "Sözleşme sağlandı." : string.Join("; ", violations);
        var metric = new BooleanMetric(name, passed, reason)
        {
            Interpretation = new EvaluationMetricInterpretation(
                passed ? EvaluationRating.Exceptional : EvaluationRating.Unacceptable,
                failed: !passed,
                reason)
        };
        metric.AddOrUpdateContext(context);
        return metric;
    }
}
