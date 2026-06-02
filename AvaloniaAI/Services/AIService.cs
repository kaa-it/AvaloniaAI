using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Http;

namespace AvaloniaAI.Services;

public readonly struct AuthResponse
{
    [JsonPropertyName("access_token")] public string AccessToken { get; init; }

    [JsonPropertyName("expires_at")] public long ExpiresAt { get; init; }
}

public sealed class AiService(IHttpClientFactory httpClientFactory)
{
    private AuthResponse? _authResponse;
    private const string AuthClientName = "authClient";

    public async Task<string> SendRequestAsync(string request, CancellationToken cancellationToken = default)
    {
        if (_authResponse == null)
        {
            await AuthenticateAsync("https://ngw.devices.sberbank.ru:9443/api/v2/oauth");
        }
        
        var uri = $"https://httpbin.org/get?query={Uri.EscapeDataString(request)}";
        var client = httpClientFactory.CreateClient();
        return await client.GetStringAsync(uri, cancellationToken);
    }

    public async Task<AuthResponse> AuthenticateAsync(string authUrl, CancellationToken cancellationToken = default)
    {
        var client = httpClientFactory.CreateClient(AuthClientName);
        
        using var request = new HttpRequestMessage(HttpMethod.Post, authUrl);

        request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
            "MDE5ZTgzZTctNmY1ZS03MjhkLWE0YzAtZTY4ZWI5OGExYjk1OmQyOWUzNzRmLWJiMTctNDk2MC05MzBiLWIwZTEwYWEzZmU3Yg==");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["scope"] = "GIGACHAT_API_PERS"
        });
        request.Content = content;

        using var response = await client.SendAsync(request, cancellationToken);
        
        var responseContent = await response.Content.ReadAsStringAsync(cancellationToken);
        
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException(
                $"HTTP {(int)response.StatusCode} {response.ReasonPhrase}. Response: {responseContent}");
        }

        var authResponse = await response.Content.ReadFromJsonAsync<AuthResponse>(cancellationToken);
        if (string.IsNullOrEmpty(authResponse.AccessToken))
        {
            throw new HttpRequestException($"Invalid auth response. Raw: {responseContent}");
        }
        
        _authResponse = authResponse;

        return authResponse;
    }
}
