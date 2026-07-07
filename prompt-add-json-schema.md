# Промпт для OpenCode: Добавление JSON-схемы плана в OpenAICompatibleConversationManager

Исправь следующую логическую ошибку: в `OpenAICompatibleConversationManager` при `requiresJsonOutput == true` передаётся только `response_format: { "type": "json_object" }` без описания структуры ожидаемого JSON. В `ClaudeConversationManager` для того же случая передаётся полная схема с описанием полей `stages`, `name`, `steps` и т.д. Нужно вынести схему плана в общий класс и использовать её в обоих провайдерах.

---

## 1. Создай `Agent/Services/PlanJsonSchema.cs`

```csharp
using System.Text.Json;

namespace Agent.Services;

public static class PlanJsonSchema
{
    public static readonly JsonElement Schema = JsonSerializer.SerializeToElement(new
    {
        type = "object",
        properties = new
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
        },
        required = new[] { "stages" },
        additionalProperties = false
    });
}
```

---

## 2. Обнови `Agent/Services/ClaudeConversationManager.cs`

Замени inline-определение схемы в `OutputConfig` на использование `PlanJsonSchema.Schema`.

**Найди и замени этот блок:**
```csharp
            OutputConfig = requiresJsonOutput ? new OutputConfig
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
                        }),
                        ["required"] = JsonSerializer.SerializeToElement(new[] { "stages" }),
                        ["additionalProperties"] = JsonSerializer.SerializeToElement(false)
                    }
                }
            } : null,
```

**На:**
```csharp
            OutputConfig = requiresJsonOutput ? new OutputConfig
            {
                Format = new JsonOutputFormat
                {
                    Schema = PlanJsonSchema.Schema.EnumerateObject()
                        .ToDictionary(p => p.Name, p => p.Value)
                }
            } : null,
```

Убедись, что `using System.Linq;` присутствует (для `.ToDictionary`). Если нет — добавь.

---

## 3. Обнови `Agent/Services/OpenAICompatibleConversationManager.cs`

Замени блок формирования `response_format` при `requiresJsonOutput`.

**Найди и замени этот блок:**
```csharp
        if (requiresJsonOutput)
        {
            requestBody["response_format"] = new JsonObject
            {
                ["type"] = "json_object"
            };
        }
```

**На:**
```csharp
        if (requiresJsonOutput)
        {
            var schemaNode = JsonNode.Parse(PlanJsonSchema.Schema.GetRawText());
            requestBody["response_format"] = new JsonObject
            {
                ["type"] = "json_schema",
                ["json_schema"] = new JsonObject
                {
                    ["name"] = "plan",
                    ["strict"] = true,
                    ["schema"] = schemaNode
                }
            };
        }
```

`JsonNode` уже доступен благодаря `using System.Text.Json.Nodes;` в этом файле.

---

## Ограничения

- Не трогай `ConversationManagerBase`, `IConversationManager`, `Agent.cs`, `Program.cs`, `appsettings.json`.
- Не меняй сигнатуру метода `CompleteAsync` и логику DI.
- Убедись, что проект компилируется без ошибок.

## Критерий завершения

- `ClaudeConversationManager` использует `PlanJsonSchema.Schema` вместо inline-схемы.
- `OpenAICompatibleConversationManager` при `requiresJsonOutput == true` передаёт полноценную JSON-схему через `response_format.type = "json_schema"`.
- Дублирование описания схемы устранено — единый источник правды в `PlanJsonSchema.cs`.
- Проект компилируется.
