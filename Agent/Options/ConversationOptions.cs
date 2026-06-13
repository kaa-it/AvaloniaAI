namespace Agent.Options;

public class AnthropicOptions
{
    public const string Anthropic = "Anthropic";

    public string ApiKey { get; set; } = string.Empty;
    public string DefaultModel { get; set; } = "claude-3-5-sonnet-20240620";
}

public class ConversationOptions
{
    public const string Conversation = "Conversation";
    public const string StrategySlidingWindow = "SlidingWindow";
    public const string StrategyStickyFacts = "StickyFacts";
    public const string StrategyBranching = "Branching";

    public string ConnectionString { get; set; } = "Data Source=agent-conversation.db";
    public int MaxContextCharacters { get; set; } = 400000;
    public string HistoryStrategy { get; set; } = StrategySlidingWindow;
    public int SlidingWindowSize { get; set; } = 10;
    public int StickyFactsLimit { get; set; } = 20;
    public int BranchingWindowSize { get; set; } = 20;
    public double BranchingNewTopicThreshold { get; set; } = 0.60;
    public int BranchingMaxBranchesForRouting { get; set; } = 30;
    public int CompactionKeepMessages { get; set; } = 6;
}
