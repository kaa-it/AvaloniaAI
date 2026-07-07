using System;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;

namespace AvaloniaAI.Services;

public sealed class AiService
{
    private static readonly HttpClient AgentHttpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(600)
    };

    public record AiResponse(string Answer, int HistoryTokens = 0, int RequestTokens = 0, int ResponseTokens = 0);

    public async Task<AiResponse> SendRequestAsync(string request, CancellationToken cancellationToken = default)
    {
        try
        {
            var response = await AgentHttpClient.PostAsJsonAsync(
                "http://localhost:5333/api/message",
                new { text = request },
                cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadAsStringAsync(cancellationToken);
                return new AiResponse($"Error: {response.StatusCode}. {error}");
            }

            var messageResponse = await response.Content.ReadFromJsonAsync<AgentMessageResponse>(cancellationToken);
            return new AiResponse(
                messageResponse?.Answer ?? string.Empty,
                messageResponse?.HistoryTokens ?? 0,
                messageResponse?.RequestTokens ?? 0,
                messageResponse?.ResponseTokens ?? 0);
        }
        catch (HttpRequestException ex)
        {
            return new AiResponse($"Connection error: {ex.Message}");
        }
        catch (Exception ex)
        {
            return new AiResponse($"Unexpected error: {ex.Message}");
        }
    }

    private sealed class AgentMessageResponse
    {
        public string Answer { get; set; } = string.Empty;
        public int HistoryTokens { get; set; }
        public int RequestTokens { get; set; }
        public int ResponseTokens { get; set; }
    }
}