using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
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
            MaxTokens = 50000,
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
        
        Console.WriteLine(message);

        return string.Concat(
            string.Concat(
                message.Content
                    .Select(block => block.Value)
                    .OfType<TextBlock>()
                    .Select(textBlock => textBlock.Text ?? string.Empty)));
    }

    public async Task<string> SendRequestWithOptionsAsync(string request, CancellationToken cancellationToken = default)
    {
        MessageCreateParams parameters = new()
        {
            MaxTokens = 1024,
            StopSequences = [ "}" ],
            Messages =
            [
                new()
                {
                    Role = Role.User,
                    Content = request,
                },
            ],
            OutputConfig = new ()
            {
              Format  = new JsonOutputFormat
              {
                  Schema = new Dictionary<string, JsonElement>
                  {
                      ["type"] = JsonSerializer.SerializeToElement("object"),
                      ["properties"] = JsonSerializer.SerializeToElement(new 
                      {
                        capital = new { type = "string", description = "The capital of the country" }
                      }),
                      ["required"] = JsonSerializer.SerializeToElement(new[] { "capital" }),
                      ["additionalProperties"] = JsonSerializer.SerializeToElement(false),
                  }
              }
            },
            Model = Model.ClaudeOpus4_8,
        };

        var message = await _client.Messages.Create(parameters);
        
        Console.WriteLine(message);

        return string.Concat(
            string.Concat(
                message.Content
                    .Select(block => block.Value)
                    .OfType<TextBlock>()
                    .Select(textBlock => textBlock.Text ?? string.Empty)));
    }
    
    public async Task<string> SendRequestWithTemperatureAsync(string request, double temperature, CancellationToken cancellationToken = default)
    {
        MessageCreateParams parameters = new()
        {
            MaxTokens = 50000,
            Messages =
            [
                new()
                {
                    Role = Role.User,
                    Content = request,
                },
            ],
            Model = Model.ClaudeOpus4_5,
            Temperature = temperature,
        };

        var message = await _client.Messages.Create(parameters);
        
        Console.WriteLine(message);

        return string.Concat(
            string.Concat(
                message.Content
                    .Select(block => block.Value)
                    .OfType<TextBlock>()
                    .Select(textBlock => textBlock.Text ?? string.Empty)));
    }
    
    public async Task<string> SendRequestWithEffortAsync(string request, Effort effort, CancellationToken cancellationToken = default)
    {
        MessageCreateParams parameters = new()
        {
            MaxTokens = 50000,
            Messages =
            [
                new()
                {
                    Role = Role.User,
                    Content = request,
                },
            ],
            Model = Model.ClaudeOpus4_8,
            OutputConfig = new()
            {
                Effort = effort
            }
        };

        var message = await _client.Messages.Create(parameters);
        
        Console.WriteLine(message);

        return string.Concat(
            string.Concat(
                message.Content
                    .Select(block => block.Value)
                    .OfType<TextBlock>()
                    .Select(textBlock => textBlock.Text ?? string.Empty)));
    }
}