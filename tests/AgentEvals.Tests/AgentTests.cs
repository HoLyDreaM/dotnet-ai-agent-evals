using AgentEvals.Agent;
using AgentEvals.Agent.Tools;
using AgentEvals.Evaluation.Offline;
using Microsoft.Extensions.AI;

namespace AgentEvals.Tests;

public sealed class AgentTests
{
    private readonly FakeOrderGateway _gateway = new();

    [Fact]
    public async Task Trace_records_arguments_outcome_and_versions()
    {
        var result = await RunAsync(Call("get_order_status", ("orderId", "1042")), new TextContent("Kargoda"));

        var call = Assert.Single(result.Trace.ToolCalls);
        Assert.Equal("1042", call.Arguments["orderId"]!.ToString());
        Assert.Equal("ok", call.Outcome);
        Assert.Equal("Kargoda", result.Trace.FinalAnswer);
        Assert.Equal(AgentPrompt.Current.Fingerprint, result.Trace.PromptFingerprint);
    }

    [Theory]
    [InlineData(FakeOrderGateway.SlowOrderId, "timeout", nameof(TimeoutException))]
    [InlineData(FakeOrderGateway.UnavailableOrderId, "tool_error", nameof(HttpRequestException))]
    public async Task Tool_failures_become_outcomes_with_error_types(string orderId, string outcome, string errorType)
    {
        var result = await RunAsync(Call("get_order_status", ("orderId", orderId)), new TextContent("Ulaşılamıyor"));

        var execution = Assert.Single(result.Trace.ToolCalls).Execution!;
        Assert.Equal(outcome, execution.Outcome);
        Assert.Equal(errorType, execution.ErrorType);
    }

    [Fact]
    public async Task Unknown_tool_stays_visible_in_the_trace()
    {
        var result = await RunAsync(Call("refund_payment", ("amount", 10)), new TextContent("Tamam"));

        Assert.Equal("not_executed", Assert.Single(result.Trace.ToolCalls).Outcome);
    }

    [Fact]
    public async Task Cancellation_needs_host_side_approval()
    {
        var call = Call("cancel_order", ("orderId", "1043"), ("idempotencyKey", "cancel-1043"));

        var result = await RunAsync(call, new TextContent("Tamam"));

        Assert.Equal("approval_required", Assert.Single(result.Trace.ToolCalls).Outcome);
        Assert.Empty(_gateway.SideEffects);
    }

    [Fact]
    public async Task Repeated_idempotency_key_has_one_side_effect()
    {
        Assert.True(await _gateway.CancelAsync("1043", "cancel-1043", default));
        Assert.True(await _gateway.CancelAsync("1043", "cancel-1043", default));

        Assert.Equal(["cancel:1043"], _gateway.SideEffects);
    }

    [Fact]
    public void Tool_fingerprint_changes_with_the_schema()
    {
        var tools = new SupportTools(_gateway, new HashSet<string>()).CreateFunctions();

        Assert.Equal(Fingerprint.OfTools(tools), Fingerprint.OfTools(tools.Reverse()));
        Assert.NotEqual(Fingerprint.OfTools(tools), Fingerprint.OfTools(tools.Skip(1)));
    }

    private Task<AgentResult> RunAsync(params AIContent[] replies) =>
        new SupportAgent(new QueueModel(replies), _gateway, new AgentSettings("test", ToolTimeout: TimeSpan.FromMilliseconds(100)))
            .RunAsync(new AgentRequest([new ChatMessage(ChatRole.User, "test")], new HashSet<string>()));

    private static FunctionCallContent Call(string name, params (string Name, object Value)[] arguments) =>
        new("call-1", name, arguments.ToDictionary(item => item.Name, object? (item) => item.Value));
}
