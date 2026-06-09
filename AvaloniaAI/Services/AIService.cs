using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Anthropic;
using Anthropic.Models.Messages;

namespace AvaloniaAI.Services;

public sealed class AiService
{
    private static readonly HttpClient AgentHttpClient = new();

    public async Task<string> SendRequestAsync(string request, CancellationToken cancellationToken = default)
    {
        var response = await AgentHttpClient.PostAsJsonAsync(
            "http://localhost:5246/api/message",
            new { text = request },
            cancellationToken);

        response.EnsureSuccessStatusCode();

        var messageResponse = await response.Content.ReadFromJsonAsync<AgentMessageResponse>(cancellationToken);
        return messageResponse?.Answer ?? string.Empty;
    }

    private sealed class AgentMessageResponse
    {
        public string Answer { get; set; } = string.Empty;
    }
}