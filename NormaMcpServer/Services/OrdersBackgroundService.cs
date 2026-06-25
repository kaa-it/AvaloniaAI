using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NormaMcpServer.Models;
using NormaMcpServer.Repositories;

namespace NormaMcpServer.Services;

internal class OrdersBackgroundService : BackgroundService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<OrdersBackgroundService> _logger;
    private readonly TimeSpan _period;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true
    };

    public OrdersBackgroundService(
        IServiceProvider serviceProvider,
        ILogger<OrdersBackgroundService> logger,
        TimeSpan? period = null)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
        _period = period ?? TimeSpan.FromMinutes(1);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await FetchAndSaveAsync(stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(_period, stoppingToken);
                await FetchAndSaveAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in orders background fetch");
            }
        }
    }

    private async Task FetchAndSaveAsync(CancellationToken ct)
    {
        using var scope = _serviceProvider.CreateScope();
        var httpClientFactory = scope.ServiceProvider.GetRequiredService<IHttpClientFactory>();
        var repository = scope.ServiceProvider.GetRequiredService<IOrdersRepository>();

        _logger.LogInformation("Fetching orders from API...");
        
        try
        {
            var client = httpClientFactory.CreateClient("OrdersClient");

            const string url = "https://norma.education-services.ru/api/orders/all";
            using var response = await client.GetAsync(url, ct);
            response.EnsureSuccessStatusCode();

            var content = await response.Content.ReadAsStringAsync(ct);
            var apiResponse = JsonSerializer.Deserialize<OrdersApiResponse>(content, JsonOptions);

            if (apiResponse?.Success == true && apiResponse.Orders.Count > 0)
            {
                await repository.UpsertAsync(apiResponse.Orders, ct);
                _logger.LogInformation("Saved {Count} orders to database", apiResponse.Orders.Count);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to fetch orders from API");
        }
    }
}
