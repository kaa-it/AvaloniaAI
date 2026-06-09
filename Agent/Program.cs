using ClaudeMemoryManager;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();

var app = builder.Build();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

var apiKey = builder.Configuration["Anthropic:ApiKey"]
             ?? Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY")
             ?? throw new InvalidOperationException("Anthropic API key is not configured.");

var sqliteConnectionString = "Data Source=" + (
    builder.Configuration.GetConnectionString("CONVERSATION_DB")
    ?? "agent-conversation.db");

var claudeConversationManager = new ClaudeConversationManager(apiKey, sqliteConnectionString);
await claudeConversationManager.InitializeAsync();

app.MapPost("/api/message", async Task<IResult> (Message m) =>
    {
        Console.WriteLine($"Received message: {m.Text}");
        var answer = await claudeConversationManager.SendMessageAsync(m.Text);
        return TypedResults.Ok(new MessageResponse { Answer = answer });
    })
    .WithName("Message");

app.Run();