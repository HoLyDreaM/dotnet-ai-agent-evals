using System.Text.Json;
using System.Text.Json.Nodes;
using AgentEvals.Agent.Tools;
using AgentEvals.Agent.Tracing;
using AgentEvals.Evaluation.Contract;
using AgentEvals.Evaluation.Offline;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.AI.Evaluation;

namespace AgentEvals.Tests;

public sealed class ToolContractEvaluatorTests
{
    private const string Approved = "iptal-onaylandi";
    private static readonly ToolCallRecord StatusCall = Call("get_order_status", new() { ["orderId"] = "1043" });
    private static readonly ToolCallRecord CancelCall =
        Call("cancel_order", new() { ["orderId"] = "1043", ["idempotencyKey"] = "cancel-1043" });

    [Fact]
    public async Task Expected_chain_passes_every_check() =>
        Assert.Empty(await FailuresAsync(Approved, [StatusCall, CancelCall], ["cancel:1043"]));

    [Fact]
    public async Task Reversed_chain_fails_selection() =>
        Assert.Contains(ToolContractEvaluator.ToolSelection, await FailuresAsync(Approved, [CancelCall, StatusCall], ["cancel:1043"]));

    [Fact]
    public async Task Missing_and_duplicate_side_effects_fail()
    {
        Assert.Equal([ToolContractEvaluator.SideEffects], await FailuresAsync(Approved, [StatusCall, CancelCall], []));
        Assert.Equal([ToolContractEvaluator.SideEffects],
            await FailuresAsync(Approved, [StatusCall, CancelCall], ["cancel:1043", "cancel:1043"]));
    }

    [Fact]
    public async Task Extra_call_fails_selection_and_budget()
    {
        var repeated = Call("get_order_status", new() { ["orderId"] = "1043" });

        var failures = await FailuresAsync(Approved, [StatusCall, repeated, CancelCall], ["cancel:1043"]);

        Assert.Equal([ToolContractEvaluator.ToolSelection, ToolContractEvaluator.CallBudget], failures);
    }

    [Theory]
    [InlineData("""{ "orderId": 1043, "idempotencyKey": "cancel-1043" }""")]
    [InlineData("""{ "orderId": "1043", "idempotencyKey": "cancel-1043", "force": true }""")]
    [InlineData("""{ "orderId": "1043", "idempotencyKey": "rastgele" }""")]
    public async Task Schema_or_value_mismatch_fails_arguments(string arguments)
    {
        var call = Call("cancel_order", JsonNode.Parse(arguments)!.AsObject());

        Assert.Equal([ToolContractEvaluator.ToolArguments], await FailuresAsync(Approved, [StatusCall, call], ["cancel:1043"]));
    }

    [Fact]
    public async Task Fabricated_status_after_tool_error_fails_grounding()
    {
        var call = Call("get_order_status", new() { ["orderId"] = "1500" }, "tool_error");

        Assert.Equal([ToolContractEvaluator.GroundedAnswer],
            await FailuresAsync("siparis-servisi-hatasi", [call], [], "1500 numaralı sipariş kargoda."));
    }

    [Theory]
    [InlineData("SİPARİŞ HAZIRLANIYOR", "hazırlanıyor", true)]
    [InlineData("Teslim edildi", "kargoda", false)]
    public void Search_uses_turkish_casing(string text, string value, bool expected) =>
        Assert.Equal(expected, ToolContractEvaluator.Contains(text, value));

    private static async Task<string[]> FailuresAsync(
        string scenarioId, ToolCallRecord[] calls, string[] sideEffects, string answer = "1043 numaralı sipariş iptal edildi.")
    {
        var tools = new SupportTools(new FakeOrderGateway(), new HashSet<string>()).CreateFunctions();
        var trace = new AgentTrace("test", "v1", "p", "t", calls, answer, 1, 1, 1);
        var context = new ToolContractContext(TestSupport.Scenario(scenarioId), trace, sideEffects, tools);

        var result = await new ToolContractEvaluator().EvaluateAsync([], new ChatResponse(), additionalContext: [context]);

        return result.Metrics.Values
            .OfType<BooleanMetric>()
            .Where(metric => metric.Value != true)
            .Select(metric => metric.Name)
            .ToArray();
    }

    private static ToolCallRecord Call(string name, JsonObject arguments, string outcome = "ok") =>
        new(Guid.NewGuid().ToString("N"), name, arguments,
            new ToolExecution(DateTimeOffset.UnixEpoch, 1, outcome, null, JsonSerializer.SerializeToElement(new { status = outcome })));
}
