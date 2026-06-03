using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Anthropic;
using Anthropic.Models.Messages;

namespace AvaloniaAI.Services;

public sealed class AiService(string _apiKey)
{
    private AnthropicClient _client = new() { ApiKey = _apiKey };

    public async Task<string> SendRequestAsync(string request, CancellationToken cancellationToken = default)
    {
        MessageCreateParams parameters = new()
        {
            MaxTokens = 1024,
            Messages =
            [
                new()
                {
                    Role = Role.User,
                    Content = request,
                },
            ],
            Model = Model.ClaudeOpus4_8,
        };

        var message = await _client.Messages.Create(parameters);

        return string.Concat(
            string.Concat(
                message.Content
                    .Select(block => block.Value)
                    .OfType<TextBlock>()
                    .Select(textBlock => textBlock.Text ?? string.Empty)));
    }
}