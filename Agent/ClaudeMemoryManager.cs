using System;
using System.Collections.Generic;
using System.Linq;
using Anthropic;
using Anthropic.Models.Messages;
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
    public class ClaudeConversationManager(string apiKey)
    {
        private readonly List<ChatMessage> _history = new();
        private readonly AnthropicClient _client = new() { ApiKey = apiKey };
        
        // Долговременная сжатая память
        private string _memorySummary = "Проект инициализирован. Предыдущих обсуждений нет.";
        
        // Лимит для триггера сжатия (условно в символах, для надежности: 1 токен ~ 4 символа)
        private const int MaxContextCharacters = 400000;

        // Метод отправки сообщения
        public async Task<string> SendMessageAsync(string userPrompt)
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

            return assistantResponse;
        }

        // Фоновое сжатие контекста (Compaction)
        private async Task CompactHistoryAsync()
        {
            // Отделяем старые сообщения (все, кроме последних 6 реплик)
            int messagesToKeep = 6;
            var messagesToCompress = _history.Take(_history.Count - messagesToKeep).ToList();
            
            // Удаляем их из активного скользящего окна
            _history.RemoveRange(0, _history.Count - messagesToKeep);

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