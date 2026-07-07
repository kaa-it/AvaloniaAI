# Промпт для OpenCode: Рефакторинг — выделение общего интерфейса IConversationManager

## Цель

Выполни рефакторинг класса `ClaudeConversationManager` в проекте `Agent`, чтобы через DI можно было подключать либо текущую реализацию для Claude, либо реализацию для OpenAI-совместимой локальной LLM.

Выдели общий интерфейс `IConversationManager` и абстрактный базовый класс `ConversationManagerBase`, чтобы вся логика SQLite, истории, compaction и sticky facts осталась в одном месте, а вызов конкретного LLM-API был вынесен в отдельные реализации.

---

## Текущие файлы (не изменяй логику работы конечного автомата и планирования)

- `Agent/Services/ClaudeConversationManager.cs` — god-class, смешивает общую логику и вызовы Anthropic SDK.
- `Agent/Services/Agent.cs` — использует `ClaudeConversationManager`.
- `Agent/Program.cs` — DI-регистрация и endpoint `/api/history/size`.
- `Agent/Options/ConversationOptions.cs` — общие настройки.
- `Agent/appsettings.json` — конфигурация.

---

## Требуемые изменения

### 1. Создай `Agent/Services/IConversationManager.cs`

```csharp
public interface IConversationManager
{
    Task InitializeAsync();
    Task<string> SendMessageAsync(string userPrompt, bool isPlanning);
    int CalculateHistorySize();
}
```

### 2. Создай абстрактный класс `Agent/Services/ConversationManagerBase.cs`

- Перенеси в него из `ClaudeConversationManager` всё общее состояние:
  - `_history`, `_stickyFacts`, `_memorySummary`, `_syncLock`, `_conversationOptions`.
- Перенеси все методы работы с SQLite:
  - `EnsureDatabaseAsync`, `LoadStateAsync`, `SaveMessageAsync`, `DeleteOldestMessagesAsync`, `UpdateSummaryAsync`, `UpdateStickyFactsStateAsync`.
- Перенеси логику `CompactHistoryAsync`, `UpdateStickyFactsAsync`, `IsStickyFactsStrategy`, `CalculateHistorySize`.
- Реализуй `InitializeAsync`, `SendMessageAsync` и `CalculateHistorySize` в базовом классе.
- В `SendMessageAsync` логика формирования `systemPrompt`, `requestMessages`, sliding window, compaction trigger остаётся без изменений. Вместо вызова `CallClaudeApiAsync` используй абстрактный метод:
  ```csharp
  protected abstract Task<string> CompleteAsync(string systemPrompt, List<ChatMessage> messages, bool requiresJsonOutput);
  ```
- `CompactHistoryAsync` и `UpdateStickyFactsAsync` должны вызывать `CompleteAsync` (с `requiresJsonOutput = false`) для получения текста от LLM.
- Перенеси класс `ChatMessage` в отдельный файл `Agent/Services/ChatMessage.cs` (или оставь внутри базового, но с `public` доступностью).

### 3. Преобразуй `Agent/Services/ClaudeConversationManager.cs`

- Унаследуй от `ConversationManagerBase`, реализуй `IConversationManager`.
- Конструктор принимает: `AnthropicClient`, `IOptions<AnthropicOptions>`, `IOptions<ConversationOptions>`, `ILogger<ClaudeConversationManager>`.
- В `CompleteAsync` реализуй вызов `AnthropicClient.Messages.Create(...)` с сохранением текущей логики:
  - При `requiresJsonOutput == true` создавай `OutputConfig` с `JsonOutputFormat` и текущей JSON-схемой (как сейчас для `isPlanning`).
  - Извлекай текст из `TextBlock` и возвращай `string`.
- Удали из этого класса всё, что перенесено в базовый.

### 4. Создай `Agent/Services/OpenAICompatibleConversationManager.cs`

- Унаследуй от `ConversationManagerBase`, реализуй `IConversationManager`.
- Конструктор принимает: `HttpClient`, `IOptions<OpenAICompatibleOptions>`, `IOptions<ConversationOptions>`, `ILogger<OpenAICompatibleConversationManager>`.
- Создай `Agent/Options/OpenAICompatibleOptions.cs` с полями:
  ```csharp
  public string BaseUrl { get; set; } = "http://localhost:1234/v1"; // пример для LM Studio
  public string Model { get; set; } = string.Empty;
  public string ApiKey { get; set; } = string.Empty; // может быть "not-needed" для локальных
  ```
- В `CompleteAsync` реализуй HTTP-запрос к OpenAI-compatible endpoint (`{BaseUrl}/chat/completions`) через `System.Text.Json`:
  - Тело запроса: `model`, `messages` (system + user/assistant), `temperature` (0.7).
  - При `requiresJsonOutput == true` добавляй `response_format: { "type": "json_object" }`.
  - Десериализуй ответ и возвращай `choices[0].message.content` как `string`.
  - Обрабатывай ошибки HTTP и логируй их.

### 5. Обнови `Agent/Program.cs`

- Зарегистрируй `OpenAICompatibleOptions` из конфигурации (`builder.Services.Configure<OpenAICompatibleOptions>(...)`).
- Измени регистрацию `IConversationManager` так, чтобы выбор реализации зависел от конфигурации. Варианты реализации:
  - Проверяй наличие ключа `Anthropic:ApiKey` — если задан, используй `ClaudeConversationManager`.
  - Иначе используй `OpenAICompatibleConversationManager`.
  - Или добавь явный switch по настройке `LLMProvider` (Claude / OpenAICompatible).
- `Agent.Services.Agent` и endpoint `/api/history/size` должны зависеть от `IConversationManager`, а не от конкретного класса.
- Зарегистрируй `HttpClient` для `OpenAICompatibleConversationManager` (можно через `IHttpClientFactory` или просто `new HttpClient()` в фабрике).

### 6. Обнови `Agent/Services/Agent.cs`

- Замени `private readonly ClaudeConversationManager _conversationManager;` на `private readonly IConversationManager _conversationManager;`.
- Конструктор принимает `IConversationManager`.

### 7. Обнови `Agent/appsettings.json`

- Добавь секцию `OpenAICompatible` с `BaseUrl`, `Model`, `ApiKey`.
- Пример:
  ```json
  "OpenAICompatible": {
    "BaseUrl": "http://localhost:1234/v1",
    "Model": "local-model",
    "ApiKey": "not-needed"
  }
  ```

---

## Ограничения

- Не меняй логику конечного автомата и планирования в `Agent.cs`.
- Не меняй схему SQLite (`EnsureDatabaseAsync` остаётся как есть).
- Сохрани текущее поведение `isPlanning` (JSON-вывод для построения плана).
- Сохрани логику sticky facts и compaction.
- Используй `System.Text.Json` для сериализации в `OpenAICompatibleConversationManager`.
- Не добавляй новые NuGet-пакеты (используй `HttpClient` из BCL).
- Сохрани все текущие `using`-директивы и namespace `Agent.Services`.

---

## Критерий завершения

- Проект компилируется без ошибок.
- `ClaudeConversationManager` по-прежнему работает с Anthropic API (при наличии `Anthropic:ApiKey`).
- `OpenAICompatibleConversationManager` может работать с локальным OpenAI-compatible endpoint (например, LM Studio, Ollama, vLLM).
- DI-контейнер корректно резолвит `IConversationManager` в зависимости от конфигурации.
- Endpoint `/api/history/size` работает через `IConversationManager`.
