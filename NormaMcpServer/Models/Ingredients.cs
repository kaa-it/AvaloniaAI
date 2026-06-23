using System.Text.Json.Serialization;

namespace NormaMcpServer.Models;

internal class IngredientsApiResponse
{
    [JsonPropertyName("success")]
    public bool Success { get; set; }

    [JsonPropertyName("data")]
    public List<Ingredient> Data { get; set; } = [];
}

internal class Ingredient
{
    [JsonPropertyName("_id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("proteins")]
    public int Proteins { get; set; }

    [JsonPropertyName("fat")]
    public int Fat { get; set; }

    [JsonPropertyName("carbohydrates")]
    public int Carbohydrates { get; set; }

    [JsonPropertyName("calories")]
    public int Calories { get; set; }

    [JsonPropertyName("price")]
    public int Price { get; set; }

    [JsonPropertyName("image")]
    public string Image { get; set; } = string.Empty;

    [JsonPropertyName("image_mobile")]
    public string ImageMobile { get; set; } = string.Empty;

    [JsonPropertyName("image_large")]
    public string ImageLarge { get; set; } = string.Empty;

    [JsonPropertyName("__v")]
    public int Version { get; set; }
}
