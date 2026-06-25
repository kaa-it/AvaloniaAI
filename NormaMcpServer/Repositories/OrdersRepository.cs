using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using NormaMcpServer.Models;

namespace NormaMcpServer.Repositories;

internal class OrdersRepository : IOrdersRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true
    };

    public async Task EnsureTableAsync(CancellationToken ct = default)
    {
        await using var connection = new SqliteConnection(DatabaseConfig.ConnectionString);
        await connection.OpenAsync(ct);

        const string sql = """
            CREATE TABLE IF NOT EXISTS Orders (
                Id TEXT PRIMARY KEY,
                Name TEXT NOT NULL,
                Status TEXT NOT NULL,
                Number INTEGER NOT NULL,
                CreatedAt TEXT,
                UpdatedAt TEXT,
                IngredientsJson TEXT,
                FetchedAt TEXT NOT NULL
            )
        """;

        await using var command = new SqliteCommand(sql, connection);
        await command.ExecuteNonQueryAsync(ct);
    }

    public async Task UpsertAsync(List<Order> orders, CancellationToken ct = default)
    {
        await using var connection = new SqliteConnection(DatabaseConfig.ConnectionString);
        await connection.OpenAsync(ct);

        var fetchedAt = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);

        foreach (var order in orders)
        {
            const string sql = """
                INSERT OR REPLACE INTO Orders
                    (Id, Name, Status, Number, CreatedAt, UpdatedAt, IngredientsJson, FetchedAt)
                VALUES
                    ($id, $name, $status, $number, $createdAt, $updatedAt, $ingredientsJson, $fetchedAt)
            """;

            await using var command = new SqliteCommand(sql, connection);
            command.Parameters.AddWithValue("$id", order.Id);
            command.Parameters.AddWithValue("$name", order.Name);
            command.Parameters.AddWithValue("$status", order.Status);
            command.Parameters.AddWithValue("$number", order.Number);
            command.Parameters.AddWithValue("$createdAt", order.CreatedAt.ToString("O", CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("$updatedAt", order.UpdatedAt.ToString("O", CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("$ingredientsJson", JsonSerializer.Serialize(order.Ingredients, JsonOptions));
            command.Parameters.AddWithValue("$fetchedAt", fetchedAt);

            await command.ExecuteNonQueryAsync(ct);
        }
    }

    public async Task<List<Order>> GetAllAsync(CancellationToken ct = default)
    {
        var orders = new List<Order>();

        await using var connection = new SqliteConnection(DatabaseConfig.ConnectionString);
        await connection.OpenAsync(ct);

        const string sql = "SELECT * FROM Orders ORDER BY Number DESC";

        await using var command = new SqliteCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(ct);

        while (await reader.ReadAsync(ct))
        {
            orders.Add(MapOrder(reader));
        }

        return orders;
    }

    public async Task<List<Order>> GetByStatusAsync(string status, CancellationToken ct = default)
    {
        var orders = new List<Order>();

        await using var connection = new SqliteConnection(DatabaseConfig.ConnectionString);
        await connection.OpenAsync(ct);

        const string sql = "SELECT * FROM Orders WHERE LOWER(Status) = LOWER($status)";

        await using var command = new SqliteCommand(sql, connection);
        command.Parameters.AddWithValue("$status", status);
        await using var reader = await command.ExecuteReaderAsync(ct);

        while (await reader.ReadAsync(ct))
        {
            orders.Add(MapOrder(reader));
        }

        return orders;
    }

    public async Task<int> GetTotalCountAsync(CancellationToken ct = default)
    {
        await using var connection = new SqliteConnection(DatabaseConfig.ConnectionString);
        await connection.OpenAsync(ct);

        const string sql = "SELECT COUNT(*) FROM Orders";

        await using var command = new SqliteCommand(sql, connection);
        var result = await command.ExecuteScalarAsync(ct);
        return Convert.ToInt32(result);
    }

    public async Task<int> GetTodayCountAsync(CancellationToken ct = default)
    {
        await using var connection = new SqliteConnection(DatabaseConfig.ConnectionString);
        await connection.OpenAsync(ct);

        var todayStart = DateTime.UtcNow.Date.ToString("O", CultureInfo.InvariantCulture);

        const string sql = "SELECT COUNT(*) FROM Orders WHERE FetchedAt >= $todayStart";

        await using var command = new SqliteCommand(sql, connection);
        command.Parameters.AddWithValue("$todayStart", todayStart);
        var result = await command.ExecuteScalarAsync(ct);
        return Convert.ToInt32(result);
    }

    private static Order MapOrder(SqliteDataReader reader)
    {
        var ingredientsJson = reader.IsDBNull(reader.GetOrdinal("IngredientsJson"))
            ? "[]"
            : reader.GetString(reader.GetOrdinal("IngredientsJson"));

        return new Order
        {
            Id = reader.GetString(reader.GetOrdinal("Id")),
            Name = reader.GetString(reader.GetOrdinal("Name")),
            Status = reader.GetString(reader.GetOrdinal("Status")),
            Number = reader.GetInt32(reader.GetOrdinal("Number")),
            CreatedAt = reader.IsDBNull(reader.GetOrdinal("CreatedAt"))
                ? DateTime.MinValue
                : DateTime.Parse(reader.GetString(reader.GetOrdinal("CreatedAt")), CultureInfo.InvariantCulture),
            UpdatedAt = reader.IsDBNull(reader.GetOrdinal("UpdatedAt"))
                ? DateTime.MinValue
                : DateTime.Parse(reader.GetString(reader.GetOrdinal("UpdatedAt")), CultureInfo.InvariantCulture),
            Ingredients = JsonSerializer.Deserialize<List<string>>(ingredientsJson, JsonOptions) ?? []
        };
    }
}
