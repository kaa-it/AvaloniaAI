using Agent.Models;
using Agent.Options;
using Agent.Services;
using Anthropic;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

// Configuration
builder.Services.Configure<AnthropicOptions>(builder.Configuration.GetSection(AnthropicOptions.Anthropic));
builder.Services.Configure<ConversationOptions>(builder.Configuration.GetSection(ConversationOptions.Conversation));
builder.Services.Configure<OpenAICompatibleOptions>(builder.Configuration.GetSection(OpenAICompatibleOptions.OpenAICompatible));

// Determine which LLM provider to use
var anthropicApiKey = builder.Configuration.GetSection("Anthropic")["ApiKey"];
if (string.IsNullOrEmpty(anthropicApiKey))
{
    anthropicApiKey = Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY");
}

bool useClaude = !string.IsNullOrEmpty(anthropicApiKey);

// Services
builder.Services.AddOpenApi();

if (useClaude)
{
    builder.Services.AddSingleton<AnthropicClient>(sp =>
    {
        var options = builder.Configuration.GetSection(AnthropicOptions.Anthropic).Get<AnthropicOptions>();
        var apiKey = options?.ApiKey
                     ?? Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY")
                     ?? throw new InvalidOperationException("Anthropic API key is not configured.");
        return new AnthropicClient { ApiKey = apiKey };
    });

    builder.Services.AddSingleton<IConversationManager, ClaudeConversationManager>();
}
else
{
    builder.Services.AddSingleton<IConversationManager>(sp =>
    {
        var httpClient = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(600) 
        };
        return new OpenAICompatibleConversationManager(
            httpClient,
            sp.GetRequiredService<IOptions<OpenAICompatibleOptions>>(),
            sp.GetRequiredService<IOptions<ConversationOptions>>(),
            sp.GetRequiredService<ILogger<OpenAICompatibleConversationManager>>());
    });
}

builder.Services.AddSingleton<Agent.Services.Agent>();

var app = builder.Build();

// Initialization
using (var scope = app.Services.CreateScope())
{
    var conversationManager = scope.ServiceProvider.GetRequiredService<IConversationManager>();
    await conversationManager.InitializeAsync();
}

// Pipeline
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

app.MapPost("/api/message", async Task<Results<Ok<MessageResponse>, BadRequest<string>>> (Message m, Agent.Services.Agent agent) =>
    {
        if (string.IsNullOrWhiteSpace(m.Text))
        {
            return TypedResults.BadRequest("Message text cannot be empty.");
        }

        var result = await agent.ProcessMessageAsync(m.Text);
        Console.WriteLine(result);
        return TypedResults.Ok(new MessageResponse
        {
            Answer = result,
        });
    })
    .WithName("Message");

app.MapGet("/api/history/size", (IConversationManager manager) =>
    TypedResults.Ok(new { Size = manager.CalculateHistorySize() }))
    .WithName("GetHistorySize");

app.Run();
