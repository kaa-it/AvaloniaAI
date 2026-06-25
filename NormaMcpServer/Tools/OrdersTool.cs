using System.ComponentModel;
using Microsoft.Extensions.Logging;
using NormaMcpServer.Models;
using NormaMcpServer.Repositories;
using ModelContextProtocol.Server;

namespace NormaMcpServer.Tools;

[McpServerToolType]
internal class OrdersTool
{
    private readonly IOrdersRepository _repository;
    private readonly ILogger<OrdersTool> _logger;

    public OrdersTool(IOrdersRepository repository, ILogger<OrdersTool> logger)
    {
        _repository = repository;
        _logger = logger;
    }

    [McpServerTool, Description("Получает список всех заказов из локальной базы данных.")]
    public async Task<string> GetOrdersAsync(CancellationToken cancellationToken = default)
    {
        var orders = await _repository.GetAllAsync(cancellationToken);
        return FormatOrdersResponse(orders);
    }

    [McpServerTool, Description("Фильтрует заказы по статусу: done, pending или created.")]
    public async Task<string> GetOrdersByStatusAsync(
        [Description("Статус заказа: done, pending или created")] string status,
        CancellationToken cancellationToken = default)
    {
        var orders = await _repository.GetByStatusAsync(status, cancellationToken);
        return FormatOrdersResponse(orders, status);
    }

    private static string FormatOrdersResponse(List<Order> orders, string? filterStatus = null)
    {
        if (orders.Count == 0)
        {
            return filterStatus != null
                ? $"Заказы со статусом `{filterStatus}` не найдены."
                : "Заказы не найдены.";
        }

        var lines = orders.Select(o =>
            $"• **#{o.Number}** — {o.Name}\n" +
            $"  Статус: `{o.Status}` | Создан: {o.CreatedAt:yyyy-MM-dd HH:mm}\n" +
            $"  Ингредиенты: {o.Ingredients.Count} шт."
        );

        var header = filterStatus != null
            ? $"**{orders.Count}** заказов со статусом `{filterStatus}`:"
            : $"**{orders.Count}** заказов:";

        return header + "\n\n" + string.Join("\n\n", lines);
    }
}
