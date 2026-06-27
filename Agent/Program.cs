using Agent.Models;
using Agent.Options;
using Agent.Services;
using Anthropic;
using Microsoft.AspNetCore.Http.HttpResults;

var builder = WebApplication.CreateBuilder(args);

// Configuration
builder.Services.Configure<AnthropicOptions>(builder.Configuration.GetSection(AnthropicOptions.Anthropic));
builder.Services.Configure<ConversationOptions>(builder.Configuration.GetSection(ConversationOptions.Conversation));

// Services
builder.Services.AddOpenApi();
builder.Services.AddSingleton<AnthropicClient>(sp => 
{
    var options = builder.Configuration.GetSection(AnthropicOptions.Anthropic).Get<AnthropicOptions>();
    var apiKey = options?.ApiKey 
                 ?? Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY") 
                 ?? throw new InvalidOperationException("Anthropic API key is not configured.");
    return new AnthropicClient { ApiKey = apiKey };
});

builder.Services.AddSingleton<ClaudeConversationManager>();
builder.Services.AddSingleton<Agent.Services.Agent>();

// Registration
builder.Services.AddSingleton<AsyncLazy<NormaMcpClient.NormaMcpClient>>(provider =>
{
    return new AsyncLazy<NormaMcpClient.NormaMcpClient>(async () => await NormaMcpClient.NormaMcpClient.CreateAsync());
});

builder.Services.AddSingleton<AsyncLazy<FilesMcpClient.FilesMcpClient>>(provider =>
{
    return new AsyncLazy<FilesMcpClient.FilesMcpClient>(async () => await FilesMcpClient.FilesMcpClient.CreateAsync());
});


var app = builder.Build();

// Initialization
using (var scope = app.Services.CreateScope())
{
    var conversationManager = scope.ServiceProvider.GetRequiredService<ClaudeConversationManager>();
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

app.MapGet("/api/history/size", (ClaudeConversationManager manager) => 
    TypedResults.Ok(new { Size = manager.CalculateHistorySize() }))
    .WithName("GetHistorySize");

app.Run();
