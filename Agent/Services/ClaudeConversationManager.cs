using Anthropic;
using Anthropic.Models.Messages;
using Microsoft.Data.Sqlite;
using System.Text.Json;
using System.Text.Json.Serialization;
using Agent.Options;
using Microsoft.Extensions.Options;

namespace Agent.Services
{
    public class ChatMessage
    {
        [JsonPropertyName("role")]
        public string Role { get; set; } = string.Empty;

        [JsonPropertyName("content")]
        public string Content { get; set; } = string.Empty;

        [JsonIgnore]
        public List<ContentBlockParam>? ContentBlocks { get; set; }

        public bool IsToolMessage => ContentBlocks != null;
    }

    public class ClaudeConversationManager(
        AnthropicClient client,
        IOptions<AnthropicOptions> anthropicOptions,
        IOptions<ConversationOptions> conversationOptions,
        ILogger<ClaudeConversationManager> logger)
    {
        private readonly List<ChatMessage> _history = new();
        private readonly Dictionary<string, string> _stickyFacts = new(StringComparer.OrdinalIgnoreCase);
        private readonly AnthropicOptions _anthropicOptions = anthropicOptions.Value;
        private readonly ConversationOptions _conversationOptions = conversationOptions.Value;
        private readonly SemaphoreSlim _syncLock = new(1, 1);

        private string _memorySummary = "Проект инициализирован. Предыдущих обсуждений нет.";

        public async Task InitializeAsync()
        {
            try
            {
                await EnsureDatabaseAsync();
                await LoadStateAsync();
                logger.LogInformation("Conversation manager initialized.");
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to initialize conversation manager.");
                throw;
            }
        }

        private string BuildSystemPrompt()
        {
            bool useStickyFacts = IsStickyFactsStrategy();
            string stickyFactsText = _stickyFacts.Count == 0
                ? "(пока нет зафиксированных фактов)"
                : string.Join('\n', _stickyFacts.Select(pair => $"- {pair.Key}: {pair.Value}"));

            return useStickyFacts
                ? $"Ты — ведущий инженер. Контекст прошлых шагов проекта:\n{_memorySummary}\n\n" +
                  $"Sticky facts (ключ-значение, приоритетные факты проекта):\n{stickyFactsText}"
                : $"Ты — ведущий инженер. Контекст прошлых шагов проекта:\n{_memorySummary}";
        }

        private List<ChatMessage> GetRequestMessages()
        {
            return IsStickyFactsStrategy()
                ? _history.ToList()
                : _history
                    .Skip(Math.Max(0, _history.Count - _conversationOptions.SlidingWindowSize))
                    .ToList();
        }

        public async Task<string> SendMessageAsync(string userPrompt, bool isPlanning)
        {
            return await SendMessageWithToolsAsync(userPrompt, null, null, isPlanning);
        }

        public async Task<string> SendMessageWithToolsAsync(
            string userPrompt,
            List<ToolUnion>? tools,
            Func<string, Dictionary<string, object?>, Task<string>>? onToolCall,
            bool isPlanning = false)
        {
            await _syncLock.WaitAsync();
            try
            {
                _history.Add(new ChatMessage { Role = "user", Content = userPrompt });
                await SaveMessageAsync("user", userPrompt);

                if (CalculateHistorySize() > _conversationOptions.MaxContextCharacters)
                {
                    await CompactHistoryAsync();
                }

                return await SendMessageInternalAsync(tools, onToolCall, isPlanning);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error while sending message to Claude.");
                throw;
            }
            finally
            {
                _syncLock.Release();
            }
        }

        private async Task<string> SendMessageInternalAsync(
            List<ToolUnion>? tools,
            Func<string, Dictionary<string, object?>, Task<string>>? onToolCall,
            bool isPlanning)
        {
            var systemPrompt = BuildSystemPrompt();
            var requestMessages = GetRequestMessages();

            while (true)
            {
                var response = await CallClaudeApiAsync(systemPrompt, requestMessages, tools, isPlanning);

                var toolUseBlocks = response.Content
                    .Select(block => block.Value)
                    .OfType<ToolUseBlock>()
                    .ToList();

                if (toolUseBlocks.Count > 0 && onToolCall != null)
                {
                    var assistantBlocks = new List<ContentBlockParam>();
                    foreach (var block in response.Content)
                    {
                        if (block.Value is ToolUseBlock tb)
                        {
                            assistantBlocks.Add(new ContentBlockParam(
                                new ToolUseBlockParam
                                {
                                    ID = tb.ID,
                                    Name = tb.Name,
                                    Input = tb.Input,
                                    Type = JsonSerializer.SerializeToElement("tool_use")
                                }));
                        }
                    }

                    var assistantMsg = new ChatMessage
                    {
                        Role = "assistant",
                        ContentBlocks = assistantBlocks
                    };
                    _history.Add(assistantMsg);
                    requestMessages.Add(assistantMsg);

                    foreach (var toolUse in toolUseBlocks)
                    {
                        var input = toolUse.Input.ToDictionary(kv => kv.Key, kv => (object?)kv.Value);
                        var result = await onToolCall(toolUse.Name, input);

                        var toolResultBlock = new ContentBlockParam(
                            new ToolResultBlockParam(toolUse.ID)
                            {
                                Content = new ToolResultBlockParamContent(result),
                                IsError = false
                            });

                        var toolResultMsg = new ChatMessage
                        {
                            Role = "user",
                            ContentBlocks = [toolResultBlock]
                        };
                        _history.Add(toolResultMsg);
                        requestMessages.Add(toolResultMsg);
                    }
                }
                else
                {
                    var assistantResponse = string.Concat(response.Content
                        .Select(block => block.Value)
                        .OfType<TextBlock>()
                        .Select(textBlock => (object?)(textBlock.Text ?? string.Empty)));

                    _history.Add(new ChatMessage { Role = "assistant", Content = assistantResponse });
                    await SaveMessageAsync("assistant", assistantResponse);

                    return assistantResponse;
                }
            }
        }

        private async Task CompactHistoryAsync()
        {
            logger.LogInformation("Compacting history...");
            int messagesToKeep = _conversationOptions.CompactionKeepMessages;
            int messagesToCompressCount = Math.Max(0, _history.Count - messagesToKeep);
            if (messagesToCompressCount <= 0) return;

            var messagesToCompress = _history.Take(messagesToCompressCount).ToList();
            _history.RemoveRange(0, messagesToCompressCount);
            await DeleteOldestMessagesAsync(messagesToCompressCount);

            if (IsStickyFactsStrategy())
            {
                await UpdateStickyFactsAsync(messagesToCompress);
            }

            string serializeOldMessages = JsonSerializer.Serialize(messagesToCompress.Where(m => !m.IsToolMessage));

            string compressionPrompt = $"Проанализируй историю разработки и обнови текущий технический статус " +
                                       $"(архитектуру, переменные, решенные задачи).\n" +
                                       $"Предыдущий статус: \"{_memorySummary}\".\n" +
                                       $"Что изменилось на основе этих сообщений: {serializeOldMessages}";

            var compressionMessages = new List<ChatMessage>
            {
                new ChatMessage { Role = "user", Content = compressionPrompt }
            };

            string newSummary = await CallClaudeApiAndGetTextAsync("Ты — модуль архивации памяти ИИ.", compressionMessages);

            _memorySummary = newSummary;
            await UpdateSummaryAsync();
            logger.LogInformation("History compacted.");
        }

        private async Task DeleteOldestMessagesAsync(int count)
        {
            if (count <= 0) return;

            await using var connection = new SqliteConnection(_conversationOptions.ConnectionString);
            await connection.OpenAsync();

            var command = connection.CreateCommand();
            command.CommandText =
                """
                DELETE FROM ConversationHistory
                WHERE Id IN (
                    SELECT Id
                    FROM ConversationHistory
                    ORDER BY Id
                    LIMIT $count
                );
                """;
            command.Parameters.AddWithValue("$count", count);
            await command.ExecuteNonQueryAsync();
        }

        private async Task EnsureDatabaseAsync()
        {
            await using var connection = new SqliteConnection(_conversationOptions.ConnectionString);
            await connection.OpenAsync();

            const string createTablesSql =
                """
                CREATE TABLE IF NOT EXISTS ConversationState (
                    Key TEXT PRIMARY KEY,
                    Value TEXT NOT NULL
                );
                CREATE TABLE IF NOT EXISTS ConversationHistory (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    Role TEXT NOT NULL,
                    Content TEXT NOT NULL,
                    CreatedAtUtc TEXT NOT NULL
                );
                """;

            var command = connection.CreateCommand();
            command.CommandText = createTablesSql;
            await command.ExecuteNonQueryAsync();
        }

        private async Task LoadStateAsync()
        {
            _history.Clear();
            _stickyFacts.Clear();

            await using var connection = new SqliteConnection(_conversationOptions.ConnectionString);
            await connection.OpenAsync();

            var selectSummaryCommand = connection.CreateCommand();
            selectSummaryCommand.CommandText = "SELECT Value FROM ConversationState WHERE Key = 'MemorySummary' LIMIT 1;";
            var summaryResult = await selectSummaryCommand.ExecuteScalarAsync();
            if (summaryResult is string summary && !string.IsNullOrWhiteSpace(summary))
            {
                _memorySummary = summary;
            }

            var selectFactsCommand = connection.CreateCommand();
            selectFactsCommand.CommandText = "SELECT Value FROM ConversationState WHERE Key = 'StickyFactsJson' LIMIT 1;";
            var factsResult = await selectFactsCommand.ExecuteScalarAsync();
            if (factsResult is string factsJson && !string.IsNullOrWhiteSpace(factsJson))
            {
                try
                {
                    var facts = JsonSerializer.Deserialize<Dictionary<string, string>>(factsJson);
                    if (facts is not null)
                    {
                        foreach (var fact in facts)
                        {
                            if (string.IsNullOrWhiteSpace(fact.Key) || string.IsNullOrWhiteSpace(fact.Value))
                            {
                                continue;
                            }

                            _stickyFacts[fact.Key.Trim()] = fact.Value.Trim();
                        }
                    }
                }
                catch (JsonException ex)
                {
                    logger.LogWarning(ex, "Failed to deserialize sticky facts state. It will be rebuilt from next compaction.");
                }
            }

            var selectHistoryCommand = connection.CreateCommand();
            selectHistoryCommand.CommandText = "SELECT Role, Content FROM ConversationHistory ORDER BY Id;";

            await using var reader = await selectHistoryCommand.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                _history.Add(new ChatMessage
                {
                    Role = reader.GetString(0),
                    Content = reader.GetString(1)
                });
            }
        }

        private async Task SaveMessageAsync(string role, string content)
        {
            await using var connection = new SqliteConnection(_conversationOptions.ConnectionString);
            await connection.OpenAsync();

            var command = connection.CreateCommand();
            command.CommandText = "INSERT INTO ConversationHistory (Role, Content, CreatedAtUtc) VALUES ($role, $content, $createdAtUtc);";
            command.Parameters.AddWithValue("$role", role);
            command.Parameters.AddWithValue("$content", content);
            command.Parameters.AddWithValue("$createdAtUtc", DateTime.UtcNow.ToString("O"));
            await command.ExecuteNonQueryAsync();
        }

        private async Task UpdateSummaryAsync()
        {
            await using var connection = new SqliteConnection(_conversationOptions.ConnectionString);
            await connection.OpenAsync();

            var command = connection.CreateCommand();
            command.CommandText =
                """
                INSERT INTO ConversationState (Key, Value)
                VALUES ('MemorySummary', $summary)
                ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value;
                """;
            command.Parameters.AddWithValue("$summary", _memorySummary);
            await command.ExecuteNonQueryAsync();
        }

        private bool IsStickyFactsStrategy()
        {
            return string.Equals(
                _conversationOptions.HistoryStrategy,
                ConversationOptions.StrategyStickyFacts,
                StringComparison.OrdinalIgnoreCase);
        }

        private async Task UpdateStickyFactsAsync(List<ChatMessage> messagesToCompress)
        {
            if (messagesToCompress.Count == 0)
            {
                return;
            }

            string serializedMessages = JsonSerializer.Serialize(messagesToCompress.Where(m => !m.IsToolMessage));
            string currentFactsJson = JsonSerializer.Serialize(_stickyFacts);
            string factExtractionPrompt =
                "Извлеки только устойчивые факты проекта в формате JSON-объекта key-value без markdown и пояснений. " +
                "Ключ — короткое имя факта (до 5 слов), значение — конкретная актуальная формулировка. " +
                "Исключай временные и спорные детали. " +
                $"Текущие факты: {currentFactsJson}. " +
                $"Новые сообщения: {serializedMessages}.";

            string extractedFactsJson = await CallClaudeApiAndGetTextAsync(
                "Ты — модуль извлечения sticky facts для памяти ИИ.",
                [new ChatMessage { Role = "user", Content = factExtractionPrompt }]);

            try
            {
                var extractedFacts = JsonSerializer.Deserialize<Dictionary<string, string>>(extractedFactsJson);
                if (extractedFacts is null)
                {
                    return;
                }

                foreach (var fact in extractedFacts)
                {
                    if (string.IsNullOrWhiteSpace(fact.Key) || string.IsNullOrWhiteSpace(fact.Value))
                    {
                        continue;
                    }

                    _stickyFacts[fact.Key.Trim()] = fact.Value.Trim();
                }

                while (_stickyFacts.Count > _conversationOptions.StickyFactsLimit)
                {
                    string oldestKey = _stickyFacts.Keys.First();
                    _stickyFacts.Remove(oldestKey);
                }

                await UpdateStickyFactsStateAsync();
            }
            catch (JsonException ex)
            {
                logger.LogWarning(ex, "Failed to parse sticky facts payload from model response.");
            }
        }

        private async Task UpdateStickyFactsStateAsync()
        {
            await using var connection = new SqliteConnection(_conversationOptions.ConnectionString);
            await connection.OpenAsync();

            var command = connection.CreateCommand();
            command.CommandText =
                """
                INSERT INTO ConversationState (Key, Value)
                VALUES ('StickyFactsJson', $factsJson)
                ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value;
                """;
            command.Parameters.AddWithValue("$factsJson", JsonSerializer.Serialize(_stickyFacts));
            await command.ExecuteNonQueryAsync();
        }

        private async Task<Anthropic.Models.Messages.Message> CallClaudeApiAsync(
            string systemPrompt,
            List<ChatMessage> messages,
            List<ToolUnion>? tools = null,
            bool isPlanning = false)
        {
            var parameters = new MessageCreateParams
            {
                Model = _anthropicOptions.DefaultModel ?? "claude-3-5-sonnet-20240620",
                MaxTokens = 4096,
                System = systemPrompt,
                Messages = messages.Select(BuildMessageParam).ToList(),
                Tools = tools,
                OutputConfig = isPlanning ? new OutputConfig
                {
                    Format = new JsonOutputFormat
                    {
                        Schema = new Dictionary<string, JsonElement>
                        {
                            ["type"] = JsonSerializer.SerializeToElement("object"),
                            ["properties"] = JsonSerializer.SerializeToElement(new
                                {
                                    stages = new
                                    {
                                        type = "array",
                                        description = "List of stages in the plan",
                                        items = new
                                        {
                                            type = "object",
                                            properties = new
                                            {
                                                name = new
                                                {
                                                  type = "string",
                                                  description = "Stage name"
                                                },
                                                steps = new
                                                {
                                                    type = "array",
                                                    description = "List of steps in the stage",
                                                    items = new
                                                    {
                                                        type = "string",
                                                        description = "Step description"
                                                    }
                                                },
                                            },
                                            additionalProperties = false
                                        }
                                    }
                                }
                            ),
                            ["required"] = JsonSerializer.SerializeToElement(new[] { "stages" }),
                            ["additionalProperties"] = JsonSerializer.SerializeToElement(false)
                        }
                    }
                } : null,
            };

            return await client.Messages.Create(parameters);
        }

        private static MessageParam BuildMessageParam(ChatMessage message)
        {
            var role = message.Role.Equals("assistant", StringComparison.OrdinalIgnoreCase)
                ? Role.Assistant
                : Role.User;

            if (message.ContentBlocks != null)
            {
                return new MessageParam
                {
                    Role = role,
                    Content = message.ContentBlocks
                };
            }

            return new MessageParam
            {
                Role = role,
                Content = message.Content
            };
        }

        private async Task<string> CallClaudeApiAndGetTextAsync(string systemPrompt, List<ChatMessage> messages)
        {
            var response = await CallClaudeApiAsync(systemPrompt, messages);
            return string.Concat(response.Content
                .Select(block => block.Value)
                .OfType<TextBlock>()
                .Select(textBlock => textBlock.Text ?? string.Empty));
        }

        public int CalculateHistorySize()
        {
            return _history.Sum(m => m.Content.Length);
        }
    }
}
