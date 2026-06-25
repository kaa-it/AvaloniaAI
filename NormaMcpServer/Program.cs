using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NormaMcpServer.Repositories;
using NormaMcpServer.Services;
using NormaMcpServer.Tools;
using Serilog;
using Serilog.Events;

// Configure Serilog: logs to stderr (for MCP protocol) and to rolling file.
Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Information()
    .WriteTo.Console(standardErrorFromLevel: LogEventLevel.Verbose)
    .WriteTo.File(
        path: Path.Combine(".", "logs", "norma-.log"),
        rollingInterval: RollingInterval.Day,
        retainedFileCountLimit: 14)
    .Enrich.FromLogContext()
    .CreateLogger();

try
{
    var builder = Host.CreateApplicationBuilder(args);

    builder.Services.AddSerilog();

    builder.Services.AddSingleton<IIngredientsRepository, IngredientsRepository>();
    builder.Services.AddSingleton<IOrdersRepository, OrdersRepository>();
    builder.Services.AddHttpClient<IngredientsTool>();
    builder.Services.AddHttpClient("OrdersClient", client =>
    {
        client.Timeout = TimeSpan.FromSeconds(30);
    });
    builder.Services.AddHostedService<OrdersBackgroundService>(sp =>
    {
        var provider = sp.GetRequiredService<IServiceProvider>();
        var logger = sp.GetRequiredService<ILogger<OrdersBackgroundService>>();
        return new OrdersBackgroundService(provider, logger, TimeSpan.FromSeconds(30));
    });

    // Add the MCP services: the transport to use (stdio) and the tools to register.
    builder.Services
        .AddMcpServer()
        .WithStdioServerTransport()
        .WithTools<IngredientsTool>()
        .WithTools<OrdersTool>();

    var app = builder.Build();

    // Ensure the database tables exist on startup
    var ingredientsRepo = app.Services.GetRequiredService<IIngredientsRepository>();
    await ingredientsRepo.EnsureTableAsync();

    var ordersRepo = app.Services.GetRequiredService<IOrdersRepository>();
    await ordersRepo.EnsureTableAsync();

    await app.RunAsync();
}
catch (Exception ex)
{
    Log.Fatal(ex, "Application terminated unexpectedly");
}
finally
{
    await Log.CloseAndFlushAsync();
}
