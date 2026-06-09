using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Anthropic;
using Anthropic.Models.Messages;
using Microsoft.Data.Sqlite;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace ClaudeMemoryManager
{
    // 1. Модели данных для Anthropic API
    public class ChatMessage
    {
        [JsonPropertyName("role")]
        public string Role { get; set; } // "user" или "assistant"

        [JsonPropertyName("content")]
        public string Content { get; set; }
    }

    // 2. Основной менеджер контекста
    public class ClaudeConversationManager(string apiKey, string sqliteConnectionString)
    {
        private readonly List<ChatMessage> _history = new();
        private readonly AnthropicClient _client = new() { ApiKey = apiKey };
        private readonly string _sqliteConnectionString = sqliteConnectionString;
        private readonly SemaphoreSlim _syncLock = new(1, 1);
        
        // Долговременная сжатая память
        private string _memorySummary = "Проект инициализирован. Предыдущих обсуждений нет.";
        
        // Лимит для триггера сжатия (условно в символах, для надежности: 1 токен ~ 4 символа)
        private const int MaxContextCharacters = 400000;

        public async Task InitializeAsync()
        {
            await EnsureDatabaseAsync();
            await LoadStateAsync();
        }

        // Метод отправки сообщения
        public async Task<string> SendMessageAsync(string userPrompt)
        {
            await _syncLock.WaitAsync();
            try
            {
                // Добавляем реплику пользователя в полную историю (БД / локальный список)
                _history.Add(new ChatMessage { Role = "user", Content = userPrompt });

                // Проверяем размер текущей истории. Если превышен лимит — сжимаем старую часть
                if (CalculateHistorySize() > MaxContextCharacters)
                {
                    await CompactHistoryAsync();
                }

                // Формируем системный промпт, куда зашита сжатая память
                string systemPrompt = $"Ты — ведущий инженер. Контекст прошлых шагов проекта:\n{_memorySummary}";

                // Берем скользящее окно: только последние 10 сообщений для сохранения мгновенного контекста
                var slidingWindowMessages = _history.Skip(Math.Max(0, _history.Count - 10)).ToList();

                // Делаем запрос к Claude
                string assistantResponse = await CallClaudeApiAsync(systemPrompt, slidingWindowMessages);

                // Сохраняем ответ ассистента
                _history.Add(new ChatMessage { Role = "assistant", Content = assistantResponse });
                await SaveStateAsync();

                return assistantResponse;
            }
            finally
            {
                _syncLock.Release();
            }
        }

        // Фоновое сжатие контекста (Compaction)
        private async Task CompactHistoryAsync()
        {
            // Отделяем старые сообщения (все, кроме последних 6 реплик)
            int messagesToKeep = 6;
            int messagesToCompressCount = Math.Max(0, _history.Count - messagesToKeep);
            if (messagesToCompressCount == 0)
            {
                return;
            }

            var messagesToCompress = _history.Take(messagesToCompressCount).ToList();
            
            // Удаляем их из активного скользящего окна
            _history.RemoveRange(0, messagesToCompressCount);

            string serializeOldMessages = JsonSerializer.Serialize(messagesToCompress);
            
            string compressionPrompt = $"Проанализируй историю разработки и обнови текущий технический статус " +
                                       $"(архитектуру, переменные, решенные задачи).\n" +
                                       $"Предыдущий статус: \"{_memorySummary}\".\n" +
                                       $"Что изменилось на основе этих сообщений: {serializeOldMessages}";

            var compressionMessages = new List<ChatMessage> 
            { 
                new ChatMessage { Role = "user", Content = compressionPrompt } 
            };

            // Запрашиваем у модели новую выжимку
            string newSummary = await CallClaudeApiAsync("Ты — модуль архивации памяти ИИ.", compressionMessages);
            
            // Обновляем состояние долгосрочной памяти
            _memorySummary = newSummary;
            await SaveStateAsync();
        }

        private async Task EnsureDatabaseAsync()
        {
            await using var connection = new SqliteConnection(_sqliteConnectionString);
            await connection.OpenAsync();

            var createStateTableCommand = connection.CreateCommand();
            createStateTableCommand.CommandText =
                """
                CREATE TABLE IF NOT EXISTS ConversationState (
                    Key TEXT PRIMARY KEY,
                    Value TEXT NOT NULL
                );
                """;
            await createStateTableCommand.ExecuteNonQueryAsync();

            var createHistoryTableCommand = connection.CreateCommand();
            createHistoryTableCommand.CommandText =
                """
                CREATE TABLE IF NOT EXISTS ConversationHistory (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    Role TEXT NOT NULL,
                    Content TEXT NOT NULL,
                    CreatedAtUtc TEXT NOT NULL
                );
                """;
            await createHistoryTableCommand.ExecuteNonQueryAsync();
        }

        private async Task LoadStateAsync()
        {
            _history.Clear();

            await using var connection = new SqliteConnection(_sqliteConnectionString);
            await connection.OpenAsync();

            var selectSummaryCommand = connection.CreateCommand();
            selectSummaryCommand.CommandText = "SELECT Value FROM ConversationState WHERE Key = 'MemorySummary' LIMIT 1;";
            var summaryResult = await selectSummaryCommand.ExecuteScalarAsync();
            if (summaryResult is string summary && !string.IsNullOrWhiteSpace(summary))
            {
                _memorySummary = summary;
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

        private async Task SaveStateAsync()
        {
            await using var connection = new SqliteConnection(_sqliteConnectionString);
            await connection.OpenAsync();
            await using var transaction = connection.BeginTransaction();

            var clearHistoryCommand = connection.CreateCommand();
            clearHistoryCommand.Transaction = transaction;
            clearHistoryCommand.CommandText = "DELETE FROM ConversationHistory;";
            await clearHistoryCommand.ExecuteNonQueryAsync();

            foreach (var message in _history)
            {
                var insertHistoryCommand = connection.CreateCommand();
                insertHistoryCommand.Transaction = transaction;
                insertHistoryCommand.CommandText =
                    "INSERT INTO ConversationHistory (Role, Content, CreatedAtUtc) VALUES ($role, $content, $createdAtUtc);";
                insertHistoryCommand.Parameters.AddWithValue("$role", message.Role);
                insertHistoryCommand.Parameters.AddWithValue("$content", message.Content);
                insertHistoryCommand.Parameters.AddWithValue("$createdAtUtc", DateTime.UtcNow.ToString("O"));
                await insertHistoryCommand.ExecuteNonQueryAsync();
            }

            var upsertSummaryCommand = connection.CreateCommand();
            upsertSummaryCommand.Transaction = transaction;
            upsertSummaryCommand.CommandText =
                """
                INSERT INTO ConversationState (Key, Value)
                VALUES ('MemorySummary', $summary)
                ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value;
                """;
            upsertSummaryCommand.Parameters.AddWithValue("$summary", _memorySummary);
            await upsertSummaryCommand.ExecuteNonQueryAsync();

            await transaction.CommitAsync();
        }

        // Вспомогательный метод для запроса к Anthropic через SDK
        private async Task<string> CallClaudeApiAsync(string systemPrompt, List<ChatMessage> messages)
        {
            var parameters = new MessageCreateParams
            {
                Model = Model.ClaudeOpus4_8,
                MaxTokens = 4096,
                System = systemPrompt,
                Messages =
                [
                    ..messages.Select(message => new MessageParam
                    {
                        Role = message.Role.Equals("assistant", StringComparison.OrdinalIgnoreCase)
                            ? Role.Assistant
                            : Role.User,
                        Content = message.Content,
                    }),
                ],
            };

            var message = await _client.Messages.Create(parameters);
            return string.Concat(message.Content
                .Select(block => block.Value)
                .OfType<TextBlock>()
                .Select(textBlock => textBlock.Text ?? string.Empty));
        }

        private int CalculateHistorySize()
        {
            // Быстрая оценка объема текста в памяти
            return _history.Sum(m => m.Content.Length);
        }
    }
}