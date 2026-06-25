using System.Text.Json;
using Anthropic.Models.Messages;

namespace Agent.Services;

internal static class McpToolDefinitions
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true
    };

    public static List<ToolUnion> GetTools() =>
    [
        new ToolUnion(new Tool
        {
            Name = "get_ingredients",
            Description = "Получает список всех доступных ингредиентов из API Нормы. Возвращает ID, название, тип (bun/main/sauce), БЖУ, калории и цену.",
            InputSchema = new InputSchema
            {
                Type = JsonSerializer.SerializeToElement("object", JsonOptions),
                Properties = new Dictionary<string, JsonElement>(),
                Required = null
            }
        }),
        new ToolUnion(new Tool
        {
            Name = "get_orders",
            Description = "Получает список всех заказов из локальной базы данных.",
            InputSchema = new InputSchema
            {
                Type = JsonSerializer.SerializeToElement("object", JsonOptions),
                Properties = new Dictionary<string, JsonElement>(),
                Required = null
            }
        }),
        new ToolUnion(new Tool
        {
            Name = "get_orders_by_status",
            Description = "Фильтрует заказы по статусу: done, pending или created.",
            InputSchema = new InputSchema
            {
                Type = JsonSerializer.SerializeToElement("object", JsonOptions),
                Properties = new Dictionary<string, JsonElement>
                {
                    ["status"] = JsonSerializer.SerializeToElement(new
                    {
                        type = "string",
                        description = "Статус заказа: done, pending или created"
                    }, JsonOptions)
                },
                Required = new List<string> { "status" }
            }
        })
    ];
}
