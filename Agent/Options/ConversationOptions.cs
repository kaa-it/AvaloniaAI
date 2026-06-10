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

    public string ConnectionString { get; set; } = "Data Source=agent-conversation.db";
    public int MaxContextCharacters { get; set; } = 400000;
    public int SlidingWindowSize { get; set; } = 10;
    public int CompactionKeepMessages { get; set; } = 6;
}
