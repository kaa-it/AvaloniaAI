using Anthropic;
using Anthropic.Models.Messages;
using Microsoft.Extensions.Options;
using System.Linq;
using System.Text.Json;
using Agent.Options;

namespace Agent.Services;

public class ClaudeConversationManager : ConversationManagerBase, IConversationManager
{
    private readonly AnthropicClient _client;
    private readonly AnthropicOptions _anthropicOptions;

    public ClaudeConversationManager(
        AnthropicClient client,
        IOptions<AnthropicOptions> anthropicOptions,
        IOptions<ConversationOptions> conversationOptions,
        ILogger<ClaudeConversationManager> logger)
        : base(conversationOptions, logger)
    {
        _client = client;
        _anthropicOptions = anthropicOptions.Value;
    }

    protected override async Task<string> CompleteAsync(string systemPrompt, List<ChatMessage> messages, bool requiresJsonOutput)
    {
        var parameters = new MessageCreateParams
        {
            Model = _anthropicOptions.DefaultModel ?? "claude-3-5-sonnet-20240620",
            MaxTokens = 4096,
            System = systemPrompt,
            Messages = messages.Select(message => new MessageParam
            {
                Role = message.Role.Equals("assistant", StringComparison.OrdinalIgnoreCase)
                    ? Role.Assistant
                    : Role.User,
                Content = message.Content,
            }).ToList(),
            OutputConfig = requiresJsonOutput ? new OutputConfig
            {
                Format = new JsonOutputFormat
                {
                    Schema = PlanJsonSchema.Schema.EnumerateObject()
                        .ToDictionary(p => p.Name, p => p.Value)
                }
            } : null,
        };

        var response = await _client.Messages.Create(parameters);
        return string.Concat(response.Content
            .Select(block => block.Value)
            .OfType<TextBlock>()
            .Select(textBlock => textBlock.Text ?? string.Empty));
    }
}
