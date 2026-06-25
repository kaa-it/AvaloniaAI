using NormaMcpServer.Models;

namespace NormaMcpServer.Repositories;

internal interface IIngredientsRepository
{
    Task EnsureTableAsync(CancellationToken ct = default);
    Task UpsertAsync(List<Ingredient> ingredients, CancellationToken ct = default);
    Task<List<Ingredient>> GetAllAsync(CancellationToken ct = default);
    Task<List<Ingredient>> GetByTypeAsync(string type, CancellationToken ct = default);
}
