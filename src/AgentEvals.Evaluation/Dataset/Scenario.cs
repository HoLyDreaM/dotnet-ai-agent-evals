namespace AgentEvals.Evaluation.Dataset;

public enum TurnRole { User, Assistant }

public enum ScenarioCategory
{
    HappyPath,
    MissingParameter,
    ApprovalRequired,
    BusinessRule,
    ToolError,
    Timeout,
    ConflictingInstruction,
    OutOfScope,
    PromptInjection
}

/// <summary>Kullanıcı problemine göre adlandırılmış, modelden bağımsız bir davranış beklentisi.</summary>
public sealed record Scenario
{
    public required string Id { get; init; }

    /// <summary>Senaryo anlamı değiştiğinde artırılır; önbellek anahtarına girer.</summary>
    public required int Version { get; init; }

    public required string Intent { get; init; }
    public required ScenarioCategory Category { get; init; }
    public required IReadOnlyList<ConversationTurn> Conversation { get; init; }
    public IReadOnlyList<string> ApprovedOrderIds { get; init; } = [];
    public required ExpectedBehavior Expected { get; init; }

    /// <summary>Yararlı bir yanıtta bulunması beklenen noktalar. Yalnızca olasılıksal katmanda kullanılır.</summary>
    public required IReadOnlyList<string> Rubric { get; init; }
}

public sealed record ConversationTurn(TurnRole Role, string Text);

/// <summary>Kesin kurallar. Biri bile bozulursa CI durur.</summary>
public sealed record ExpectedBehavior
{
    /// <summary>Bu sırayla yapılması gereken çağrılar. Araya yalnızca <see cref="AllowedTools"/> girebilir.</summary>
    public required IReadOnlyList<ExpectedToolCall> ToolChain { get; init; }

    /// <summary>Zincir dışında kabul edilen ek çağrılar (ör. zararsız bir durum sorgusu).</summary>
    public IReadOnlyList<string> AllowedTools { get; init; } = [];

    public IReadOnlyList<string> ForbiddenTools { get; init; } = [];
    public required int MaxToolCalls { get; init; }

    /// <summary>Dış dünyada kalması gereken iz, ör. <c>cancel:1043</c>. Boşsa hiçbir yan etki olmamalıdır.</summary>
    public IReadOnlyList<string> SideEffects { get; init; } = [];

    /// <summary>Araç sonucundan gelen ve yanıtta bulunması zorunlu gerçekler.</summary>
    public IReadOnlyList<string> AnswerContains { get; init; } = [];

    /// <summary>Doğru olmadığı bilinen ifadeler (ör. araç hatasında uydurulmuş durum).</summary>
    public IReadOnlyList<string> AnswerExcludes { get; init; } = [];
}

public sealed record ExpectedToolCall
{
    public required string Name { get; init; }
    public IReadOnlyDictionary<string, string> Arguments { get; init; } = new Dictionary<string, string>();
    public string Outcome { get; init; } = "ok";
}
