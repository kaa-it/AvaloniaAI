using NormaMcpServer.Models;

namespace NormaMcpServer.Repositories;

internal interface IOrdersRepository
{
    Task EnsureTableAsync(CancellationToken ct = default);
    Task UpsertAsync(List<Order> orders, CancellationToken ct = default);
    Task<List<Order>> GetAllAsync(CancellationToken ct = default);
    Task<List<Order>> GetByStatusAsync(string status, CancellationToken ct = default);
    Task<int> GetTotalCountAsync(CancellationToken ct = default);
    Task<int> GetTodayCountAsync(CancellationToken ct = default);
}
