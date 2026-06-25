using System.Globalization;
using Microsoft.Data.Sqlite;
using NormaMcpServer.Models;

namespace NormaMcpServer.Repositories;

internal class IngredientsRepository : IIngredientsRepository
{
    private const string ConnectionString = "Data Source=ingredients.db";

    public async Task EnsureTableAsync(CancellationToken ct = default)
    {
        await using var connection = new SqliteConnection(ConnectionString);
        await connection.OpenAsync(ct);

        const string sql = """
            CREATE TABLE IF NOT EXISTS Ingredients (
                Id TEXT PRIMARY KEY,
                Name TEXT NOT NULL,
                Type TEXT NOT NULL,
                Proteins INTEGER,
                Fat INTEGER,
                Carbohydrates INTEGER,
                Calories INTEGER,
                Price INTEGER,
                Image TEXT,
                ImageMobile TEXT,
                ImageLarge TEXT,
                Version INTEGER,
                FetchedAt TEXT NOT NULL
            )
        """;

        await using var command = new SqliteCommand(sql, connection);
        await command.ExecuteNonQueryAsync(ct);
    }

    public async Task UpsertAsync(List<Ingredient> ingredients, CancellationToken ct = default)
    {
        await using var connection = new SqliteConnection(ConnectionString);
        await connection.OpenAsync(ct);

        var fetchedAt = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);

        foreach (var ingredient in ingredients)
        {
            const string sql = """
                INSERT OR REPLACE INTO Ingredients
                    (Id, Name, Type, Proteins, Fat, Carbohydrates, Calories, Price, Image, ImageMobile, ImageLarge, Version, FetchedAt)
                VALUES
                    ($id, $name, $type, $proteins, $fat, $carbohydrates, $calories, $price, $image, $imageMobile, $imageLarge, $version, $fetchedAt)
            """;

            await using var command = new SqliteCommand(sql, connection);
            command.Parameters.AddWithValue("$id", ingredient.Id);
            command.Parameters.AddWithValue("$name", ingredient.Name);
            command.Parameters.AddWithValue("$type", ingredient.Type);
            command.Parameters.AddWithValue("$proteins", ingredient.Proteins);
            command.Parameters.AddWithValue("$fat", ingredient.Fat);
            command.Parameters.AddWithValue("$carbohydrates", ingredient.Carbohydrates);
            command.Parameters.AddWithValue("$calories", ingredient.Calories);
            command.Parameters.AddWithValue("$price", ingredient.Price);
            command.Parameters.AddWithValue("$image", ingredient.Image);
            command.Parameters.AddWithValue("$imageMobile", ingredient.ImageMobile);
            command.Parameters.AddWithValue("$imageLarge", ingredient.ImageLarge);
            command.Parameters.AddWithValue("$version", ingredient.Version);
            command.Parameters.AddWithValue("$fetchedAt", fetchedAt);

            await command.ExecuteNonQueryAsync(ct);
        }
    }

    public async Task<List<Ingredient>> GetAllAsync(CancellationToken ct = default)
    {
        var ingredients = new List<Ingredient>();

        await using var connection = new SqliteConnection(ConnectionString);
        await connection.OpenAsync(ct);

        const string sql = "SELECT * FROM Ingredients";

        await using var command = new SqliteCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(ct);

        while (await reader.ReadAsync(ct))
        {
            ingredients.Add(MapIngredient(reader));
        }

        return ingredients;
    }

    public async Task<List<Ingredient>> GetByTypeAsync(string type, CancellationToken ct = default)
    {
        var ingredients = new List<Ingredient>();

        await using var connection = new SqliteConnection(ConnectionString);
        await connection.OpenAsync(ct);

        const string sql = "SELECT * FROM Ingredients WHERE Type = $type";

        await using var command = new SqliteCommand(sql, connection);
        command.Parameters.AddWithValue("$type", type);
        await using var reader = await command.ExecuteReaderAsync(ct);

        while (await reader.ReadAsync(ct))
        {
            ingredients.Add(MapIngredient(reader));
        }

        return ingredients;
    }

    private static Ingredient MapIngredient(SqliteDataReader reader)
    {
        return new Ingredient
        {
            Id = reader.GetString(reader.GetOrdinal("Id")),
            Name = reader.GetString(reader.GetOrdinal("Name")),
            Type = reader.GetString(reader.GetOrdinal("Type")),
            Proteins = reader.IsDBNull(reader.GetOrdinal("Proteins")) ? 0 : reader.GetInt32(reader.GetOrdinal("Proteins")),
            Fat = reader.IsDBNull(reader.GetOrdinal("Fat")) ? 0 : reader.GetInt32(reader.GetOrdinal("Fat")),
            Carbohydrates = reader.IsDBNull(reader.GetOrdinal("Carbohydrates")) ? 0 : reader.GetInt32(reader.GetOrdinal("Carbohydrates")),
            Calories = reader.IsDBNull(reader.GetOrdinal("Calories")) ? 0 : reader.GetInt32(reader.GetOrdinal("Calories")),
            Price = reader.IsDBNull(reader.GetOrdinal("Price")) ? 0 : reader.GetInt32(reader.GetOrdinal("Price")),
            Image = reader.IsDBNull(reader.GetOrdinal("Image")) ? string.Empty : reader.GetString(reader.GetOrdinal("Image")),
            ImageMobile = reader.IsDBNull(reader.GetOrdinal("ImageMobile")) ? string.Empty : reader.GetString(reader.GetOrdinal("ImageMobile")),
            ImageLarge = reader.IsDBNull(reader.GetOrdinal("ImageLarge")) ? string.Empty : reader.GetString(reader.GetOrdinal("ImageLarge")),
            Version = reader.IsDBNull(reader.GetOrdinal("Version")) ? 0 : reader.GetInt32(reader.GetOrdinal("Version"))
        };
    }
}
