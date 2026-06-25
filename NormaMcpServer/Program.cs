using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NormaMcpServer.Repositories;
using NormaMcpServer.Tools;

var builder = Host.CreateApplicationBuilder(args);

// Configure all logs to go to stderr (stdout is used for the MCP protocol messages).
builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);

builder.Services.AddSingleton<IIngredientsRepository, IngredientsRepository>();
builder.Services.AddHttpClient<IngredientsTool>();

// Add the MCP services: the transport to use (stdio) and the tools to register.
builder.Services
    .AddMcpServer()
    .WithStdioServerTransport()
    .WithTools<IngredientsTool>();

var app = builder.Build();

// Ensure the database table exists on startup
var repository = app.Services.GetRequiredService<IIngredientsRepository>();
await repository.EnsureTableAsync();

await app.RunAsync();
