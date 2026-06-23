using System.ComponentModel;
using System.Text.Json;
using NormaMcpServer.Models;
using ModelContextProtocol.Server;

namespace NormaMcpServer.Tools;

/// <summary>
/// Sample MCP tools for demonstration purposes.
/// These tools can be invoked by MCP clients to perform various operations.
/// </summary>
[McpServerToolType]
internal class IngredientsTool
{
    private static readonly HttpClient HttpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(30)
    };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true
    };

    /// <summary>
    /// Получает список всех ингредиентов из API Нормы (космическая бургерная).
    /// </summary>
    [McpServerTool, Description("Получает список всех доступных ингредиентов из API norma.education-services.ru. Возвращает ID, название, тип (bun/main/sauce), БЖУ, калории и цену.")]
    public static async Task<string> GetIngredientsAsync(
        CancellationToken cancellationToken = default)
    {
        try
        {
            const string url = "https://norma.education-services.ru/api/ingredients";

            using var response = await HttpClient.GetAsync(url, cancellationToken);
            response.EnsureSuccessStatusCode();

            var content = await response.Content.ReadAsStringAsync(cancellationToken);
            var apiResponse = JsonSerializer.Deserialize<IngredientsApiResponse>(content, JsonOptions);

            if (apiResponse?.Success != true || apiResponse.Data.Count == 0)
            {
                return "Ингредиенты не найдены или API вернуло ошибку.";
            }

            var lines = apiResponse.Data.Select(i =>
                $"• **{i.Name}** (`{i.Id}`)\n" +
                $"  Тип: `{i.Type}` | Цена: {i.Price}₽ | {i.Calories} ккал\n" +
                $"  Б: {i.Proteins}г | Ж: {i.Fat}г | У: {i.Carbohydrates}г"
            );

            return $"Найдено **{apiResponse.Data.Count}** ингредиентов:\n\n" +
                   string.Join("\n\n", lines);
        }
        catch (HttpRequestException ex)
        {
            return $"❌ Ошибка HTTP: {ex.Message}";
        }
        catch (JsonException ex)
        {
            return $"❌ Ошибка парсинга JSON: {ex.Message}";
        }
        catch (OperationCanceledException)
        {
            return "⏱️ Запрос превысил таймаут (30 сек).";
        }
        catch (Exception ex)
        {
            return $"❌ Неожиданная ошибка: {ex.Message}";
        }
    }

    /// <summary>
    /// Получает ингредиенты определённого типа (bun, main, sauce).
    /// </summary>
    [McpServerTool, Description("Фильтрует ингредиенты по типу: bun (булки), main (начинки), sauce (соусы)")]
    public static async Task<string> GetIngredientsByTypeAsync(
        [Description("Тип ингредиента: bun, main или sauce")] string type,
        CancellationToken cancellationToken = default)
    {
        try
        {
            const string url = "https://norma.education-services.ru/api/ingredients";

            using var response = await HttpClient.GetAsync(url, cancellationToken);
            response.EnsureSuccessStatusCode();

            var content = await response.Content.ReadAsStringAsync(cancellationToken);
            var apiResponse = JsonSerializer.Deserialize<IngredientsApiResponse>(content, JsonOptions);

            if (apiResponse?.Success != true)
            {
                return "Ошибка при получении данных.";
            }

            var filtered = apiResponse.Data
                .Where(i => i.Type.Equals(type, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (filtered.Count == 0)
            {
                return $"Ингредиенты типа `{type}` не найдены. Доступные типы: bun, main, sauce.";
            }

            var lines = filtered.Select(i =>
                $"• **{i.Name}** — {i.Price}₽, {i.Calories} ккал"
            );

            return $"**{filtered.Count}** ингредиентов типа `{type}`:\n\n" +
                   string.Join("\n", lines);
        }
        catch (Exception ex)
        {
            return $"Ошибка: {ex.Message}";
        }
    }
}