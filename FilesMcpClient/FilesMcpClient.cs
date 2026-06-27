using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace FilesMcpClient
{
    public class FilesMcpClient
    {
        private readonly StdioClientTransport _transport;
        private McpClient? _client { get; set; }

        private FilesMcpClient()
        {
            _transport = new(
                new()
                {
                    Command = "dotnet",
                    Arguments = ["run", "--project", "/Users/akruglov/RiderProjects/AvaloniaAI/FilesMcpServer"]
                }
            );
        }

        private async Task InitializeAsync()
        {
            _client = await McpClient.CreateAsync(_transport);
        }

        public static async Task<FilesMcpClient> CreateAsync()
        {
            var client = new FilesMcpClient();
            await client.InitializeAsync();
            return client;
        }

        public async Task<string> WriteStringToFileAsync(string content, string filePath)
        {
            var result = await _client.CallToolAsync(
                "write_string_to_file",
                new Dictionary<string, object?>
                {
                    ["content"] = content,
                    ["filePath"] = filePath
                },
                cancellationToken: CancellationToken.None
            );

            return ParseResponse(result);
        }

        private static string ParseResponse(CallToolResult result)
        {
            var texts = new List<string>();

            foreach (var content in result.Content)
            {
                if (content is TextContentBlock textContent)
                {
                    texts.Add(textContent.Text);
                }
            }

            return string.Concat(texts);
        }
    }
}
