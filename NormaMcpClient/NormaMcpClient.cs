using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace NormaMcpClient
{
    public class NormaMcpClient
    {
        private readonly StdioClientTransport _transport = new(
            new()
            {
                Command = "dotnet",
                Arguments = ["run", "--project", @"D:\\RiderProjects\\AvaloniaAI\NormaMcpServer"]
            }
        );

        public async Task<List<string>> Ingredients()
        {
            await using var client = await McpClient.CreateAsync(_transport);

            var allIngredients = await client.CallToolAsync(
                "get_ingredients",
                new Dictionary<string, object?>(),
                cancellationToken: CancellationToken.None
            );

            return ParseIngredientsResponse(allIngredients);
        }

        private List<string> ParseIngredientsResponse(CallToolResult result)
        {
            List<string> ingredients = new();
            
            foreach (var content in result.Content)
            {
                if (content is TextContentBlock textContent)
                {
                    ingredients.Add(textContent.Text);
                }
            }

            return ingredients;
        }
    }
}