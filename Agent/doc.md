```csharp
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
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

    public class AnthropicRequest
    {
        [JsonPropertyName("model")]
        public string Model { get; set; } = "claude-3-5-sonnet-20241022";

        [JsonPropertyName("max_tokens")]
        public int MaxTokens { get; set; } = 4096;

        [JsonPropertyName("system")]
        public string System { get; set; }

        [JsonPropertyName("messages")]
        public List<ChatMessage> Messages { get; set; }
    }

    // 2. Основной менеджер контекста
    public class ClaudeConversationManager
    {
        private readonly HttpClient _httpClient;
        private readonly string _apiKey;
        private readonly List<ChatMessage> _history = new();
        
        // Долговременная сжатая память
        private string _memorySummary = "Проект инициализирован. Предыдущих обсуждений нет.";
        
        // Лимит для триггера сжатия (условно в символах, для надежности: 1 токен ~ 4 символа)
        private const int MaxContextCharacters = 400000; 

        public ClaudeConversationManager(HttpClient httpClient, string apiKey)
        {
            _httpClient = httpClient;
            _apiKey = apiKey;
        }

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

        // Вспомогательный метод для прямого HTTP-запроса к Anthropic
        private async Task<string> CallClaudeApiAsync(string systemPrompt, List<ChatMessage> messages)
        {
            var requestBody = new AnthropicRequest
            {
                System = systemPrompt,
                Messages = messages
            };

            var request = new HttpRequestMessage(HttpMethod.Post, "https://anthropic.com");
            request.Headers.Add("x-api-key", _apiKey);
            request.Headers.Add("anthropic-version", "2023-06-01"); // Актуальная версия API
            request.Content = JsonContent.Create(requestBody);

            var response = await _httpClient.SendAsync(request);
            response.EnsureSuccessStatusCode();

            using var jsonDocument = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
            
            // Извлекаем текст ответа из структуры Anthropic (content[0].text)
            var root = jsonDocument.RootElement;
            string textResult = root.GetProperty("content")[0].GetProperty("text").GetString();

            return textResult;
        }

        private int CalculateHistorySize()
        {
            // Быстрая оценка объема текста в памяти
            return _history.Sum(m => m.Content.Length);
        }
    }
}

```

```csharp
class Program
{
    static async Task Main(string[] args)
    {
        var httpClient = new HttpClient();
        string apiKey = Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY") ?? "your-api-key";

        var manager = new ClaudeConversationManager(httpClient, apiKey);

        // Диалог может продолжаться бесконечно в цикле
        string response1 = await manager.SendMessageAsync("Привет! Мы пишем микросервис на .NET для обработки транзакций. База данных — PostgreSQL.");
        Console.WriteLine($"Claude: {response1}\n");

        string response2 = await manager.SendMessageAsync("Добавь класс Transaction с полями Id, Amount и Status.");
        Console.WriteLine($"Claude: {response2}\n");
        
        // При сильном разрастании истории вызовется CompactHistoryAsync автоматически, 
        // и Claude не забудет про PostgreSQL и класс Transaction, даже если они уйдут из скользящего окна.
    }
}

```