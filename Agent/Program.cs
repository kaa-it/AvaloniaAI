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

        if (m.Text.Contains("#get_ingredients"))
        {
            var lazyService = app.Services.GetRequiredService<AsyncLazy<NormaMcpClient.NormaMcpClient>>();
            var service = await lazyService.Value; 
            
            var ingredients = await service.Ingredients();
            Console.WriteLine(String.Join('\n', ingredients));
            return TypedResults.Ok(new MessageResponse
            {
                Answer = String.Join('\n', ingredients)
            });
        }
        
        if (m.Text.Contains("#get_orders"))
        {
            var lazyService = app.Services.GetRequiredService<AsyncLazy<NormaMcpClient.NormaMcpClient>>();
            var service = await lazyService.Value; 
            
            var orders = await service.Orders();
            Console.WriteLine(String.Join('\n', orders));
            return TypedResults.Ok(new MessageResponse
            {
                Answer = String.Join('\n', orders)
            });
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
