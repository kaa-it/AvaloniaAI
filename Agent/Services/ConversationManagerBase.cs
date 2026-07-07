using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Text.Json;
using Agent.Options;

namespace Agent.Services;

public abstract class ConversationManagerBase : IConversationManager
{
    private readonly List<ChatMessage> _history = new();
    private readonly Dictionary<string, string> _stickyFacts = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConversationOptions _conversationOptions;
    private readonly SemaphoreSlim _syncLock = new(1, 1);
    protected readonly ILogger _logger;

    private string _memorySummary = "Проект инициализирован. Предыдущих обсуждений нет.";

    protected ConversationManagerBase(
        IOptions<ConversationOptions> conversationOptions,
        ILogger logger)
    {
        _conversationOptions = conversationOptions.Value;
        _logger = logger;
    }

    public async Task InitializeAsync()
    {
        try
        {
            await EnsureDatabaseAsync();
            await LoadStateAsync();
            _logger.LogInformation("Conversation manager initialized.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to initialize conversation manager.");
            throw;
        }
    }

    public async Task<string> SendMessageAsync(string userPrompt, bool isPlanning)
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

            bool useStickyFacts = IsStickyFactsStrategy();
            string stickyFactsText = _stickyFacts.Count == 0
                ? "(пока нет зафиксированных фактов)"
                : string.Join('\n', _stickyFacts.Select(pair => $"- {pair.Key}: {pair.Value}"));

            string systemPrompt = useStickyFacts
                ? $"Ты — ведущий инженер. Контекст прошлых шагов проекта:\n{_memorySummary}\n\n" +
                  $"Sticky facts (ключ-значение, приоритетные факты проекта):\n{stickyFactsText}"
                : $"Ты — ведущий инженер. Контекст прошлых шагов проекта:\n{_memorySummary}";

            var requestMessages = useStickyFacts
                ? _history.ToList()
                : _history
                    .Skip(Math.Max(0, _history.Count - _conversationOptions.SlidingWindowSize))
                    .ToList();

            var assistantResponse = await CompleteAsync(systemPrompt, requestMessages, isPlanning);

            _history.Add(new ChatMessage { Role = "assistant", Content = assistantResponse });
            await SaveMessageAsync("assistant", assistantResponse);

            return assistantResponse;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while sending message to LLM.");
            throw;
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public int CalculateHistorySize()
    {
        return _history.Sum(m => m.Content.Length);
    }

    protected abstract Task<string> CompleteAsync(string systemPrompt, List<ChatMessage> messages, bool requiresJsonOutput);

    private async Task CompactHistoryAsync()
    {
        _logger.LogInformation("Compacting history...");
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

        string newSummary = await CompleteAsync("Ты — модуль архивации памяти ИИ.", compressionMessages, false);

        _memorySummary = newSummary;
        await UpdateSummaryAsync();
        _logger.LogInformation("History compacted.");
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

        string extractedFactsJson = await CompleteAsync(
            "Ты — модуль извлечения sticky facts для памяти ИИ.",
            [new ChatMessage { Role = "user", Content = factExtractionPrompt }],
            false);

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
            _logger.LogWarning(ex, "Failed to parse sticky facts payload from model response.");
        }
    }

    private bool IsStickyFactsStrategy()
    {
        return string.Equals(
            _conversationOptions.HistoryStrategy,
            ConversationOptions.StrategyStickyFacts,
            StringComparison.OrdinalIgnoreCase);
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
                _logger.LogWarning(ex, "Failed to deserialize sticky facts state. It will be rebuilt from next compaction.");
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
}
