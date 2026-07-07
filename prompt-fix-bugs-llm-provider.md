# Промпт для OpenCode: Исправление багов после рефакторинга LLM-провайдера

Исправь баги в рефакторинге, который был выполнен ранее. Не вноси никаких других изменений, кроме указанных ниже.

---

## Файл: `Agent/Services/OpenAICompatibleConversationManager.cs`

### 1. Исправь установку заголовка `Authorization`

Сейчас код пытается добавить `Authorization` в `content.Headers`, что вызывает `InvalidOperationException`, потому что `Authorization` — это request-header, а не content-header.

**Замени текущий блок:**
```csharp
var json = JsonSerializer.Serialize(requestBody);
using var content = new StringContent(json, Encoding.UTF8, "application/json");

if (!string.IsNullOrEmpty(_options.ApiKey))
{
    content.Headers.Add("Authorization", $"Bearer {_options.ApiKey}");
}

var response = await _httpClient.PostAsync($"{_options.BaseUrl.TrimEnd('/')}/chat/completions", content);
```

**На:**
```csharp
var json = JsonSerializer.Serialize(requestBody);
using var request = new HttpRequestMessage(HttpMethod.Post, $"{_options.BaseUrl.TrimEnd('/')}/chat/completions");
request.Content = new StringContent(json, Encoding.UTF8, "application/json");

if (!string.IsNullOrEmpty(_options.ApiKey) && _options.ApiKey != "not-needed")
{
    request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _options.ApiKey);
}

using var response = await _httpClient.SendAsync(request);
```

### 2. Добавь `using System.Net.Http.Headers;`

Добавь `using System.Net.Http.Headers;` в начало файла (необходимо для `AuthenticationHeaderValue`).

### 3. Добавь логирование ошибки HTTP перед выбросом исключения

**Замени текущий блок:**
```csharp
if (!response.IsSuccessStatusCode)
{
    var errorBody = await response.Content.ReadAsStringAsync();
    throw new HttpRequestException(
        $"OpenAI-compatible API returned {(int)response.StatusCode} {response.ReasonPhrase}: {errorBody}");
}
```

**На:**
```csharp
if (!response.IsSuccessStatusCode)
{
    var errorBody = await response.Content.ReadAsStringAsync();
    _logger.LogError("OpenAI-compatible API error: {StatusCode} {ReasonPhrase}: {Body}", (int)response.StatusCode, response.ReasonPhrase, errorBody);
    throw new HttpRequestException(
        $"OpenAI-compatible API returned {(int)response.StatusCode} {response.ReasonPhrase}: {errorBody}");
}
```

---

## Файл: `Agent/appsettings.json`

### 4. Исправь значение `ApiKey` для `OpenAICompatible`

**Замени:**
```json
"ApiKey": "not-needed"
```

**На:**
```json
"ApiKey": ""
```

(пустая строка). Логика проверки `!string.IsNullOrEmpty` корректно отработает для локальных моделей без авторизации, и больше не будет отправляться мусорный заголовок `Bearer not-needed`.

---

## Ограничения

- Не трогай `ClaudeConversationManager`, `ConversationManagerBase`, `IConversationManager`, `Agent.cs`, `Program.cs` (кроме `appsettings.json`).
- Не меняй логику DI, endpoint'ов, схему SQLite и работу конечного автомата.
- Убедись, что проект компилируется.

## Критерий завершения

- `OpenAICompatibleConversationManager` корректно устанавливает заголовок `Authorization` при наличии реального `ApiKey`.
- При пустом `ApiKey` заголовок `Authorization` не отправляется.
- `HttpResponseMessage` освобождается через `using`.
- Ошибки HTTP логируются перед выбросом исключения.
- Проект компилируется без ошибок.
