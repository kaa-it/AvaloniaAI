using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace NormaMcpClient
{
    public class NormaMcpClient
    {
        private readonly StdioClientTransport _transport;
        private McpClient? _client { get; set; }
        
        private NormaMcpClient()
        {
            _transport = new(
                new()
                {
                    Command = "dotnet",
                    Arguments = ["run", "--project", "/Users/akruglov/RiderProjects/AvaloniaAI/NormaMcpServer"]
                }
            );
        }
        
        private async Task InitializeAsync()
        {
            _client = await McpClient.CreateAsync(_transport);
        }
        
        public static async Task<NormaMcpClient> CreateAsync()
        {
            var client = new NormaMcpClient();
            await client.InitializeAsync();
            return client;
        }

        public async Task<List<string>> Ingredients()
        {
            await using var client = await McpClient.CreateAsync(_transport);

            var allIngredients = await client.CallToolAsync(
                "get_ingredients",
                new Dictionary<string, object?>(),
                cancellationToken: CancellationToken.None
            );

            return ParseResponse(allIngredients);
        }

        public async Task<List<string>> Orders()
        {
            await using var client = await McpClient.CreateAsync(_transport);

            var result = await client.CallToolAsync(
                "get_orders",
                new Dictionary<string, object?>(),
                cancellationToken: CancellationToken.None
            );

            return ParseResponse(result);
        }

        public async Task<List<string>> OrdersByStatus(string status)
        {
            await using var client = await McpClient.CreateAsync(_transport);

            var result = await client.CallToolAsync(
                "get_orders_by_status",
                new Dictionary<string, object?> { ["status"] = status },
                cancellationToken: CancellationToken.None
            );

            return ParseResponse(result);
        }

        private static List<string> ParseResponse(CallToolResult result)
        {
            List<string> texts = new();
            
            foreach (var content in result.Content)
            {
                if (content is TextContentBlock textContent)
                {
                    texts.Add(textContent.Text);
                }
            }

            return texts;
        }
    }
}