using System.ComponentModel;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using NormaMcpServer.Models;
using NormaMcpServer.Repositories;
using ModelContextProtocol.Server;

namespace NormaMcpServer.Tools;

[McpServerToolType]
internal class IngredientsTool
{
    private readonly HttpClient _httpClient;
    private readonly IIngredientsRepository _repository;
    private readonly ILogger<IngredientsTool> _logger;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true
    };

    public IngredientsTool(
        HttpClient httpClient,
        IIngredientsRepository repository,
        ILogger<IngredientsTool> logger)
    {
        _httpClient = httpClient;
        _repository = repository;
        _logger = logger;
    }

    [McpServerTool, Description("Получает список всех доступных ингредиентов из API norma.education-services.ru. Возвращает ID, название, тип (bun/main/sauce), БЖУ, калории и цену.")]
    public async Task<string> GetIngredientsAsync(
        CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Requesting ingredients...");
        
        try
        {
            const string url = "https://norma.education-services.ru/api/ingredients";

            using var response = await _httpClient.GetAsync(url, cancellationToken);
            response.EnsureSuccessStatusCode();

            var content = await response.Content.ReadAsStringAsync(cancellationToken);
            var apiResponse = JsonSerializer.Deserialize<IngredientsApiResponse>(content, JsonOptions);

            if (apiResponse?.Success != true || apiResponse.Data.Count == 0)
            {
                return "Ингредиенты не найдены или API вернуло ошибку.";
            }

            await SaveToDatabaseAsync(apiResponse.Data, cancellationToken);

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

    [McpServerTool, Description("Фильтрует ингредиенты по типу: bun (булки), main (начинки), sauce (соусы)")]
    public async Task<string> GetIngredientsByTypeAsync(
        [Description("Тип ингредиента: bun, main или sauce")] string type,
        CancellationToken cancellationToken = default)
    {
        try
        {
            const string url = "https://norma.education-services.ru/api/ingredients";

            using var response = await _httpClient.GetAsync(url, cancellationToken);
            response.EnsureSuccessStatusCode();

            var content = await response.Content.ReadAsStringAsync(cancellationToken);
            var apiResponse = JsonSerializer.Deserialize<IngredientsApiResponse>(content, JsonOptions);

            if (apiResponse?.Success != true)
            {
                return "Ошибка при получении данных.";
            }

            await SaveToDatabaseAsync(apiResponse.Data, cancellationToken);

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

    private async Task SaveToDatabaseAsync(List<Ingredient> ingredients, CancellationToken ct)
    {
        try
        {
            await _repository.UpsertAsync(ingredients, ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save ingredients to database");
        }
    }
}
