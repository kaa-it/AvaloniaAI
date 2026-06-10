using System;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;

namespace AvaloniaAI.Services;

public sealed class AiService
{
    private static readonly HttpClient AgentHttpClient = new();

    public async Task<string> SendRequestAsync(string request, CancellationToken cancellationToken = default)
    {
        try
        {
            var response = await AgentHttpClient.PostAsJsonAsync(
                "http://localhost:5000/api/message",
                new { text = request },
                cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadAsStringAsync(cancellationToken);
                return $"Error: {response.StatusCode}. {error}";
            }

            var messageResponse = await response.Content.ReadFromJsonAsync<AgentMessageResponse>(cancellationToken);
            return messageResponse?.Answer ?? string.Empty;
        }
        catch (HttpRequestException ex)
        {
            return $"Connection error: {ex.Message}";
        }
        catch (Exception ex)
        {
            return $"Unexpected error: {ex.Message}";
        }
    }

    private sealed class AgentMessageResponse
    {
        public string Answer { get; set; } = string.Empty;
    }
}