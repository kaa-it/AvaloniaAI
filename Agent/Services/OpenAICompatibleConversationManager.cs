using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Agent.Options;
using Microsoft.Extensions.Options;

namespace Agent.Services;

public class OpenAICompatibleConversationManager : ConversationManagerBase, IConversationManager
{
    private readonly HttpClient _httpClient;
    private readonly OpenAICompatibleOptions _options;

    public OpenAICompatibleConversationManager(
        HttpClient httpClient,
        IOptions<OpenAICompatibleOptions> options,
        IOptions<ConversationOptions> conversationOptions,
        ILogger<OpenAICompatibleConversationManager> logger)
        : base(conversationOptions, logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
    }

    protected override async Task<string> CompleteAsync(string systemPrompt, List<ChatMessage> messages, bool requiresJsonOutput)
    {
        var messagesArray = new JsonArray
        {
            new JsonObject { ["role"] = "system", ["content"] = systemPrompt }
        };

        foreach (var message in messages)
        {
            messagesArray.Add(new JsonObject
            {
                ["role"] = message.Role,
                ["content"] = message.Content
            });
        }

        var requestBody = new JsonObject
        {
            ["model"] = _options.Model,
            ["messages"] = messagesArray,
        };

        if (requiresJsonOutput)
        {
            var schemaNode = JsonNode.Parse(PlanJsonSchema.Schema.GetRawText());
            requestBody["response_format"] = new JsonObject
            {
                ["type"] = "json_schema",
                ["json_schema"] = new JsonObject
                {
                    ["name"] = "plan",
                    ["strict"] = true,
                    ["schema"] = schemaNode
                }
            };
        }

        var json = JsonSerializer.Serialize(requestBody);
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{_options.BaseUrl.TrimEnd('/')}/chat/completions");
        request.Content = new StringContent(json, Encoding.UTF8, "application/json");

        if (!string.IsNullOrEmpty(_options.ApiKey) && _options.ApiKey != "not-needed")
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);
        }

        using var response = await _httpClient.SendAsync(request);

        if (!response.IsSuccessStatusCode)
        {
            var errorBody = await response.Content.ReadAsStringAsync();
            _logger.LogError("OpenAI-compatible API error: {StatusCode} {ReasonPhrase}: {Body}", (int)response.StatusCode, response.ReasonPhrase, errorBody);
            throw new HttpRequestException(
                $"OpenAI-compatible API returned {(int)response.StatusCode} {response.ReasonPhrase}: {errorBody}");
        }

        var responseJson = await response.Content.ReadAsStringAsync();
        _logger.LogInformation("OpenAI-compatible: {StatusCode} {ReasonPhrase}: {Body}", (int)response.StatusCode, response.ReasonPhrase, responseJson);
        var responseObject = JsonSerializer.Deserialize<JsonElement>(responseJson);
        //var field = requiresJsonOutput ? "reasoning_content" : "content";
        return responseObject.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? string.Empty;
    }
}
