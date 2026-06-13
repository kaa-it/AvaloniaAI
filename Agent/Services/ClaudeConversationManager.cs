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
    }

    public class ConversationResult
    {
        public string Answer { get; set; } = string.Empty;
        public int HistoryTokens { get; set; }
        public int RequestTokens { get; set; }
        public int ResponseTokens { get; set; }
    }

    internal sealed class ConversationBranch
    {
        public string Id { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Summary { get; set; } = string.Empty;
        public string CreatedAtUtc { get; set; } = string.Empty;
        public string UpdatedAtUtc { get; set; } = string.Empty;
    }

    internal sealed class BranchRoutingDecision
    {
        [JsonPropertyName("decision")]
        public string Decision { get; set; } = string.Empty;

        [JsonPropertyName("branchId")]
        public string? BranchId { get; set; }

        [JsonPropertyName("newBranchTitle")]
        public string? NewBranchTitle { get; set; }

        [JsonPropertyName("confidence")]
        public double Confidence { get; set; }

        [JsonPropertyName("reason")]
        public string Reason { get; set; } = string.Empty;

        [JsonPropertyName("topicSummary")]
        public string TopicSummary { get; set; } = string.Empty;
    }

    internal sealed class BranchSummaryUpdate
    {
        [JsonPropertyName("updatedSummary")]
        public string UpdatedSummary { get; set; } = string.Empty;

        [JsonPropertyName("keyFacts")]
        public List<string> KeyFacts { get; set; } = [];

        [JsonPropertyName("nextStep")]
        public string NextStep { get; set; } = string.Empty;
    }

    public class ClaudeConversationManager(
        AnthropicClient client,
        IOptions<AnthropicOptions> anthropicOptions,
        IOptions<ConversationOptions> conversationOptions,
        ILogger<ClaudeConversationManager> logger)
    {
        private readonly List<ChatMessage> _history = new();
        private readonly Dictionary<string, string> _stickyFacts = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<ConversationBranch> _branches = [];
        private readonly AnthropicOptions _anthropicOptions = anthropicOptions.Value;
        private readonly ConversationOptions _conversationOptions = conversationOptions.Value;
        private readonly SemaphoreSlim _syncLock = new(1, 1);

        private const string ActiveBranchStateKey = "ActiveBranchId";
        private const string LegacyBranchId = "legacy-null-history";

        private const string BranchingRouterSystemPrompt = """
            Ты — модуль маршрутизации истории диалога (Branching Memory Router).
            Твоя задача: по новому сообщению пользователя и summaries существующих тем определить:
            1) относится ли сообщение к одной из существующих тем,
            2) или нужно создать новую тему.

            Правила:
            - Сравнивай по смыслу задачи, цели и сущностей (проект, модуль, функция, баг, фича), а не по отдельным словам.
            - Если сообщение продолжает работу в уже существующей теме (уточнение, вопрос, фикс, рефакторинг, расширение той же задачи) — выбирай существующую тему.
            - Если цель явно новая или слабо связана с текущими темами — создавай новую тему.
            - Отвечай СТРОГО JSON, без markdown и без текста вне JSON.

            Формат ответа:
            {
              "decision": "existing" | "new",
              "branchId": "string|null",
              "newBranchTitle": "string|null",
              "confidence": 0.0,
              "reason": "кратко, 1-2 предложения",
              "topicSummary": "краткое summary темы в 1-2 предложениях"
            }
            """;

        private const string BranchingSummaryUpdaterSystemPrompt = """
            Ты — модуль обновления summary ветки диалога.
            Обнови summary так, чтобы оно отражало текущее состояние задачи: цель, сделанное, важные ограничения, следующий шаг.
            Пиши кратко и технически точно.
            Отвечай строго JSON без markdown.

            Формат ответа:
            {
              "updatedSummary": "3-6 предложений",
              "keyFacts": ["факт 1", "факт 2"],
              "nextStep": "1 короткое предложение"
            }
            """;

        private string? _activeBranchId;
        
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

        public async Task<ConversationResult> SendMessageAsync(string userPrompt)
        {
            await _syncLock.WaitAsync();
            try
            {
                if (IsBranchingStrategy())
                {
                    return await SendMessageWithBranchingAsync(userPrompt);
                }

                _history.Add(new ChatMessage { Role = "user", Content = userPrompt });
                await SaveMessageAsync("user", userPrompt);

                if (CalculateHistorySize() > _conversationOptions.MaxContextCharacters)
                {
                    await CompactHistoryAsync();
                }

                bool useStickyFacts = IsStickyFactsStrategy();
                string stickyFactsText = _stickyFacts.Count == 0
                    ? "(пока нет зафиксированных фактов)"
                    : string.Join('\n', _stickyFacts.Select(pair => $"- {pair.Key}: {pair.Value}"));

                string systemPrompt = useStickyFacts
                    ? $"Ты — ведущий инженер. Контекст прошлых шагов проекта:\n{_memorySummary}\n\n" +
                      $"Sticky facts (ключ-значение, приоритетные факты проекта):\n{stickyFactsText}"
                    : $"Ты — ведущий инженер. Контекст прошлых шагов проекта:\n{_memorySummary}";
                
                // string systemPrompt = useStickyFacts
                //     ? $"Sticky facts (ключ-значение, приоритетные факты проекта):\n{stickyFactsText}"
                //     : _memorySummary; // Сейчас не меняется в соответствии с заданием

                var requestMessages = useStickyFacts
                    ? _history.ToList()
                    : _history
                        .Skip(Math.Max(0, _history.Count - _conversationOptions.SlidingWindowSize))
                        .ToList();

                var apiResponse = await CallClaudeApiAsync(systemPrompt, requestMessages);
                string assistantResponse = string.Concat(apiResponse.Content
                    .Select(block => block.Value)
                    .OfType<TextBlock>()
                    .Select(textBlock => (object?)(textBlock.Text ?? string.Empty)));

                _history.Add(new ChatMessage { Role = "assistant", Content = assistantResponse });
                await SaveMessageAsync("assistant", assistantResponse);
                
                return new ConversationResult
                {
                    Answer = assistantResponse,
                    HistoryTokens = CalculateHistorySize(),
                    RequestTokens = (int)(apiResponse.Usage?.InputTokens ?? 0),
                    ResponseTokens = (int)(apiResponse.Usage?.OutputTokens ?? 0)
                };
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error while sending message to Claude.");
                return new ConversationResult { Answer = "Извините, произошла ошибка при обработке вашего сообщения." };
            }
            finally
            {
                _syncLock.Release();
            }
        }

        private async Task<ConversationResult> SendMessageWithBranchingAsync(string userPrompt)
        {
            var branch = await ResolveBranchForMessageAsync(userPrompt);
            bool includeLegacyUnassignedHistory = string.Equals(branch.Id, LegacyBranchId, StringComparison.Ordinal);
            string? branchIdForMessage = includeLegacyUnassignedHistory ? null : branch.Id;

            await SetActiveBranchAsync(branch.Id);
            await LoadBranchHistoryAsync(branch.Id, includeLegacyUnassignedHistory);

            _history.Add(new ChatMessage { Role = "user", Content = userPrompt });
            await SaveMessageAsync("user", userPrompt, branchIdForMessage);

            var requestMessages = _history
                .Skip(Math.Max(0, _history.Count - Math.Max(1, _conversationOptions.BranchingWindowSize)))
                .ToList();

            string systemPrompt = string.IsNullOrWhiteSpace(branch.Summary)
                ? "Контекст темы пока пуст. Отвечай как ведущий инженер, продолжая текущую тему ветки."
                : branch.Summary;

            var apiResponse = await CallClaudeApiAsync(systemPrompt, requestMessages);
            string assistantResponse = ExtractTextContent(apiResponse);

            _history.Add(new ChatMessage { Role = "assistant", Content = assistantResponse });
            await SaveMessageAsync("assistant", assistantResponse, branchIdForMessage);

            await UpdateBranchSummaryAsync(branch);

            return new ConversationResult
            {
                Answer = assistantResponse,
                HistoryTokens = CalculateHistorySize(),
                RequestTokens = (int)(apiResponse.Usage?.InputTokens ?? 0),
                ResponseTokens = (int)(apiResponse.Usage?.OutputTokens ?? 0)
            };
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

            string serializeOldMessages = JsonSerializer.Serialize(messagesToCompress);
            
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
                    WHERE BranchId IS NULL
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
                    CreatedAtUtc TEXT NOT NULL,
                    BranchId TEXT NULL
                );
                CREATE TABLE IF NOT EXISTS ConversationBranches (
                    Id TEXT PRIMARY KEY,
                    Title TEXT NOT NULL,
                    Summary TEXT NOT NULL,
                    CreatedAtUtc TEXT NOT NULL,
                    UpdatedAtUtc TEXT NOT NULL
                );
                """;
            
            var command = connection.CreateCommand();
            command.CommandText = createTablesSql;
            await command.ExecuteNonQueryAsync();

            try
            {
                var alterCommand = connection.CreateCommand();
                alterCommand.CommandText = "ALTER TABLE ConversationHistory ADD COLUMN BranchId TEXT NULL;";
                await alterCommand.ExecuteNonQueryAsync();
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode == 1 && ex.Message.Contains("duplicate column name", StringComparison.OrdinalIgnoreCase))
            {
            }

            var indexCommand = connection.CreateCommand();
            indexCommand.CommandText = "CREATE INDEX IF NOT EXISTS IX_ConversationHistory_BranchId_Id ON ConversationHistory (BranchId, Id);";
            await indexCommand.ExecuteNonQueryAsync();
        }

        private async Task LoadStateAsync()
        {
            _history.Clear();
            _stickyFacts.Clear();
            _branches.Clear();
            _activeBranchId = null;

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

            await LoadBranchesAsync(connection);

            if (IsBranchingStrategy())
            {
                await EnsureLegacyBranchForUnassignedHistoryAsync(connection);

                var selectActiveBranchCommand = connection.CreateCommand();
                selectActiveBranchCommand.CommandText = "SELECT Value FROM ConversationState WHERE Key = $key LIMIT 1;";
                selectActiveBranchCommand.Parameters.AddWithValue("$key", ActiveBranchStateKey);
                var activeBranchResult = await selectActiveBranchCommand.ExecuteScalarAsync();
                if (activeBranchResult is string activeBranchId && !string.IsNullOrWhiteSpace(activeBranchId) &&
                    _branches.Any(branch => string.Equals(branch.Id, activeBranchId, StringComparison.Ordinal)))
                {
                    _activeBranchId = activeBranchId;
                }
                else
                {
                    _activeBranchId = _branches
                        .OrderByDescending(branch => ParseUtc(branch.UpdatedAtUtc))
                        .Select(branch => branch.Id)
                        .FirstOrDefault();
                }

                if (!string.IsNullOrWhiteSpace(_activeBranchId))
                {
                    await LoadBranchHistoryAsync(_activeBranchId, string.Equals(_activeBranchId, LegacyBranchId, StringComparison.Ordinal));
                }

                return;
            }

            var selectHistoryCommand = connection.CreateCommand();
            selectHistoryCommand.CommandText = "SELECT Role, Content FROM ConversationHistory WHERE BranchId IS NULL ORDER BY Id;";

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

        private async Task SaveMessageAsync(string role, string content, string? branchId = null)
        {
            await using var connection = new SqliteConnection(_conversationOptions.ConnectionString);
            await connection.OpenAsync();

            var command = connection.CreateCommand();
            command.CommandText = "INSERT INTO ConversationHistory (Role, Content, CreatedAtUtc, BranchId) VALUES ($role, $content, $createdAtUtc, $branchId);";
            command.Parameters.AddWithValue("$role", role);
            command.Parameters.AddWithValue("$content", content);
            command.Parameters.AddWithValue("$createdAtUtc", DateTime.UtcNow.ToString("O"));
            command.Parameters.AddWithValue("$branchId", (object?)branchId ?? DBNull.Value);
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

        private bool IsBranchingStrategy()
        {
            return string.Equals(
                _conversationOptions.HistoryStrategy,
                ConversationOptions.StrategyBranching,
                StringComparison.OrdinalIgnoreCase);
        }

        private static DateTime ParseUtc(string value)
        {
            return DateTime.TryParse(value, null, System.Globalization.DateTimeStyles.RoundtripKind, out var parsed)
                ? parsed
                : DateTime.MinValue;
        }

        private async Task<ConversationBranch> ResolveBranchForMessageAsync(string userPrompt)
        {
            int maxBranchesForRouting = Math.Max(1, _conversationOptions.BranchingMaxBranchesForRouting);
            var routingBranches = _branches
                .OrderByDescending(branch => ParseUtc(branch.UpdatedAtUtc))
                .Take(maxBranchesForRouting)
                .Select(branch => new
                {
                    branchId = branch.Id,
                    title = branch.Title,
                    summary = branch.Summary,
                    lastUpdatedUtc = branch.UpdatedAtUtc
                })
                .ToList();

            string branchesJson = JsonSerializer.Serialize(routingBranches);
            string routingPrompt =
                $"Новое сообщение пользователя:\n{userPrompt}\n\n" +
                $"Порог новой темы: {_conversationOptions.BranchingNewTopicThreshold:0.00}.\n" +
                $"Существующие темы:\n{branchesJson}";

            string routingResponse = await CallClaudeApiAndGetTextAsync(
                BranchingRouterSystemPrompt,
                [new ChatMessage { Role = "user", Content = routingPrompt }]);

            if (TryParseRoutingDecision(routingResponse, out var decision) && decision is not null)
            {
                if (string.Equals(decision.Decision, "existing", StringComparison.OrdinalIgnoreCase) &&
                    decision.Confidence >= _conversationOptions.BranchingNewTopicThreshold &&
                    !string.IsNullOrWhiteSpace(decision.BranchId))
                {
                    var existingBranch = _branches.FirstOrDefault(branch => string.Equals(branch.Id, decision.BranchId, StringComparison.Ordinal));
                    if (existingBranch is not null)
                    {
                        logger.LogInformation("Branching routing selected existing branch {BranchId}. Confidence: {Confidence:0.00}", existingBranch.Id, decision.Confidence);
                        return existingBranch;
                    }
                }

                string newBranchTitle = string.IsNullOrWhiteSpace(decision.NewBranchTitle)
                    ? BuildBranchTitle(userPrompt)
                    : decision.NewBranchTitle.Trim();
                string newBranchSummary = string.IsNullOrWhiteSpace(decision.TopicSummary)
                    ? $"Тема: {newBranchTitle}."
                    : decision.TopicSummary.Trim();

                logger.LogInformation("Branching routing created new branch. Confidence: {Confidence:0.00}. Reason: {Reason}", decision.Confidence, decision.Reason);
                return await CreateBranchAsync(newBranchTitle, newBranchSummary);
            }

            logger.LogWarning("Branching routing returned invalid JSON. Fallback to new branch.");
            return await CreateBranchAsync(BuildBranchTitle(userPrompt), $"Тема: {BuildBranchTitle(userPrompt)}.");
        }

        private static bool TryParseRoutingDecision(string payload, out BranchRoutingDecision? decision)
        {
            decision = null;
            if (string.IsNullOrWhiteSpace(payload))
            {
                return false;
            }

            try
            {
                decision = JsonSerializer.Deserialize<BranchRoutingDecision>(payload, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });
                return decision is not null;
            }
            catch (JsonException)
            {
                return false;
            }
        }

        private static string BuildBranchTitle(string userPrompt)
        {
            var words = userPrompt
                .Split([' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries)
                .Take(8)
                .ToArray();

            if (words.Length == 0)
            {
                return "Новая тема";
            }

            string title = string.Join(' ', words);
            return title.Length <= 120 ? title : title[..120];
        }

        private async Task LoadBranchesAsync(SqliteConnection connection)
        {
            var command = connection.CreateCommand();
            command.CommandText = "SELECT Id, Title, Summary, CreatedAtUtc, UpdatedAtUtc FROM ConversationBranches;";

            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                _branches.Add(new ConversationBranch
                {
                    Id = reader.GetString(0),
                    Title = reader.GetString(1),
                    Summary = reader.GetString(2),
                    CreatedAtUtc = reader.GetString(3),
                    UpdatedAtUtc = reader.GetString(4)
                });
            }
        }

        private async Task EnsureLegacyBranchForUnassignedHistoryAsync(SqliteConnection connection)
        {
            var countCommand = connection.CreateCommand();
            countCommand.CommandText = "SELECT COUNT(1) FROM ConversationHistory WHERE BranchId IS NULL;";
            var countResult = await countCommand.ExecuteScalarAsync();
            long unassignedMessages = countResult is long count ? count : 0;
            if (unassignedMessages == 0)
            {
                return;
            }

            if (_branches.Any(branch => string.Equals(branch.Id, LegacyBranchId, StringComparison.Ordinal)))
            {
                return;
            }

            string utcNow = DateTime.UtcNow.ToString("O");
            var insertCommand = connection.CreateCommand();
            insertCommand.CommandText =
                """
                INSERT INTO ConversationBranches (Id, Title, Summary, CreatedAtUtc, UpdatedAtUtc)
                VALUES ($id, $title, $summary, $createdAtUtc, $updatedAtUtc);
                """;
            insertCommand.Parameters.AddWithValue("$id", LegacyBranchId);
            insertCommand.Parameters.AddWithValue("$title", "Исторический диалог");
            insertCommand.Parameters.AddWithValue("$summary", _memorySummary);
            insertCommand.Parameters.AddWithValue("$createdAtUtc", utcNow);
            insertCommand.Parameters.AddWithValue("$updatedAtUtc", utcNow);
            await insertCommand.ExecuteNonQueryAsync();

            _branches.Add(new ConversationBranch
            {
                Id = LegacyBranchId,
                Title = "Исторический диалог",
                Summary = _memorySummary,
                CreatedAtUtc = utcNow,
                UpdatedAtUtc = utcNow
            });
        }

        private async Task<ConversationBranch> CreateBranchAsync(string title, string summary)
        {
            string utcNow = DateTime.UtcNow.ToString("O");
            var branch = new ConversationBranch
            {
                Id = Guid.NewGuid().ToString("N"),
                Title = title,
                Summary = summary,
                CreatedAtUtc = utcNow,
                UpdatedAtUtc = utcNow
            };

            await using var connection = new SqliteConnection(_conversationOptions.ConnectionString);
            await connection.OpenAsync();

            var command = connection.CreateCommand();
            command.CommandText =
                """
                INSERT INTO ConversationBranches (Id, Title, Summary, CreatedAtUtc, UpdatedAtUtc)
                VALUES ($id, $title, $summary, $createdAtUtc, $updatedAtUtc);
                """;
            command.Parameters.AddWithValue("$id", branch.Id);
            command.Parameters.AddWithValue("$title", branch.Title);
            command.Parameters.AddWithValue("$summary", branch.Summary);
            command.Parameters.AddWithValue("$createdAtUtc", branch.CreatedAtUtc);
            command.Parameters.AddWithValue("$updatedAtUtc", branch.UpdatedAtUtc);
            await command.ExecuteNonQueryAsync();

            _branches.Add(branch);
            return branch;
        }

        private async Task SetActiveBranchAsync(string branchId)
        {
            _activeBranchId = branchId;

            await using var connection = new SqliteConnection(_conversationOptions.ConnectionString);
            await connection.OpenAsync();

            var command = connection.CreateCommand();
            command.CommandText =
                """
                INSERT INTO ConversationState (Key, Value)
                VALUES ($key, $value)
                ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value;
                """;
            command.Parameters.AddWithValue("$key", ActiveBranchStateKey);
            command.Parameters.AddWithValue("$value", branchId);
            await command.ExecuteNonQueryAsync();
        }

        private async Task LoadBranchHistoryAsync(string branchId, bool includeLegacyUnassignedHistory)
        {
            _history.Clear();

            await using var connection = new SqliteConnection(_conversationOptions.ConnectionString);
            await connection.OpenAsync();

            var command = connection.CreateCommand();
            command.CommandText = includeLegacyUnassignedHistory
                ? "SELECT Role, Content FROM ConversationHistory WHERE BranchId = $branchId OR BranchId IS NULL ORDER BY Id;"
                : "SELECT Role, Content FROM ConversationHistory WHERE BranchId = $branchId ORDER BY Id;";
            command.Parameters.AddWithValue("$branchId", branchId);

            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                _history.Add(new ChatMessage
                {
                    Role = reader.GetString(0),
                    Content = reader.GetString(1)
                });
            }
        }

        private async Task UpdateBranchSummaryAsync(ConversationBranch branch)
        {
            var recentMessages = _history
                .Skip(Math.Max(0, _history.Count - Math.Max(2, _conversationOptions.BranchingWindowSize)))
                .ToList();

            string updatePrompt =
                $"Текущий summary ветки:\n{branch.Summary}\n\n" +
                $"Новые сообщения (последний кусок диалога):\n{JsonSerializer.Serialize(recentMessages)}";

            string updateResponse = await CallClaudeApiAndGetTextAsync(
                BranchingSummaryUpdaterSystemPrompt,
                [new ChatMessage { Role = "user", Content = updatePrompt }]);

            if (!TryParseBranchSummaryUpdate(updateResponse, out var summaryUpdate) || summaryUpdate is null)
            {
                logger.LogWarning("Branch summary update returned invalid JSON for branch {BranchId}.", branch.Id);
                return;
            }

            if (string.IsNullOrWhiteSpace(summaryUpdate.UpdatedSummary))
            {
                return;
            }

            branch.Summary = summaryUpdate.UpdatedSummary.Trim();
            branch.UpdatedAtUtc = DateTime.UtcNow.ToString("O");

            await using var connection = new SqliteConnection(_conversationOptions.ConnectionString);
            await connection.OpenAsync();

            var command = connection.CreateCommand();
            command.CommandText =
                """
                UPDATE ConversationBranches
                SET Summary = $summary,
                    UpdatedAtUtc = $updatedAtUtc
                WHERE Id = $id;
                """;
            command.Parameters.AddWithValue("$summary", branch.Summary);
            command.Parameters.AddWithValue("$updatedAtUtc", branch.UpdatedAtUtc);
            command.Parameters.AddWithValue("$id", branch.Id);
            await command.ExecuteNonQueryAsync();
        }

        private static bool TryParseBranchSummaryUpdate(string payload, out BranchSummaryUpdate? update)
        {
            update = null;
            if (string.IsNullOrWhiteSpace(payload))
            {
                return false;
            }

            try
            {
                update = JsonSerializer.Deserialize<BranchSummaryUpdate>(payload, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });
                return update is not null;
            }
            catch (JsonException)
            {
                return false;
            }
        }

        private static string ExtractTextContent(Anthropic.Models.Messages.Message response)
        {
            return string.Concat(response.Content
                .Select(block => block.Value)
                .OfType<TextBlock>()
                .Select(textBlock => textBlock.Text ?? string.Empty));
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

            string serializedMessages = JsonSerializer.Serialize(messagesToCompress);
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

        private async Task<Anthropic.Models.Messages.Message> CallClaudeApiAsync(string systemPrompt, List<ChatMessage> messages, double? temperature = null)
        {
            List<MessageParam> requestMessages = messages.Select(message => new MessageParam
                {
                    Role = message.Role.Equals("assistant", StringComparison.OrdinalIgnoreCase)
                        ? Role.Assistant
                        : Role.User,
                    Content = message.Content,
                }).ToList();

            MessageCreateParams parameters = temperature.HasValue
                ? new MessageCreateParams
                {
                    Model = _anthropicOptions.DefaultModel ?? "claude-3-5-sonnet-20240620",
                    MaxTokens = 4096,
                    System = systemPrompt,
                    Temperature = temperature.Value,
                    Messages = requestMessages,
                }
                : new MessageCreateParams
                {
                    Model = _anthropicOptions.DefaultModel ?? "claude-3-5-sonnet-20240620",
                    MaxTokens = 4096,
                    System = systemPrompt,
                    Messages = requestMessages,
                };

            return await client.Messages.Create(parameters);
        }

        private async Task<string> CallClaudeApiAndGetTextAsync(string systemPrompt, List<ChatMessage> messages, double? temperature = null)
        {
            var response = await CallClaudeApiAsync(systemPrompt, messages, temperature);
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
