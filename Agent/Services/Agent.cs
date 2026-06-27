using System.Text.Json;
using System.Text.Json.Serialization;

namespace Agent.Services;

internal enum TaskState
{
    Start,
    Planning,
    Execution,
    Validation,
    Done
}

internal record TaskContext(
    TaskState state,
    int step,
    int total,
    int currentStage
);

record Stage
{
    [JsonPropertyName("name")] public string Name { get; init; }

    [JsonPropertyName("steps")] public string[] Steps { get; init; }

    public override string ToString()
    {
        var text = string.Empty;

        for (var i = 0; i < Steps.Length; i++)
        {
            text += $"{i + 1}. {Steps[i]}\n";
        }

        return text == "" ? "Нет шагов" : text;
    }
    
    public string DoneString(int currentStep)
    {
        var text = string.Empty;
        
        for (var i = 0; i < currentStep - 1; i++)
        {
            text += $"{i + 1}. {Steps[i]}\n";
        }
        
        return text;
    }
}

record Plan
{
    [JsonPropertyName("stages")] public Stage[] Stages { get; init; }

    public override string ToString()
    {
        var text = string.Empty;

        for (var i = 0; i < Stages.Length; i++)
        {
            text += $"Этап {i + 1}. {Stages[i].Name}\nШаги:\n{Stages[i]}\n";
        }

        return text;
    }

    public string DoneString(int currentStage, int currentStep)
    {
        if (Stages.Length == 0 || (currentStage == 1 && currentStep == 1))
        {
            return string.Empty;
        }

        var stage = currentStep == 1 ? currentStage - 1 : currentStage;
        var step = currentStep == 1 ? Stages[stage - 1].Steps.Length : currentStep;

        var text = string.Empty;
        
        for (var i = 0; i < stage; i++)
        {
            text += $"Этап {i + 1}. {Stages[i].Name}\nШаги:\n{Stages[i].DoneString(step)}\n";
        }

        return text;
    }
}

internal class Agent
{
    private readonly ClaudeConversationManager _conversationManager;
    private readonly AsyncLazy<NormaMcpClient.NormaMcpClient> _mcpClientLazy;
    private readonly AsyncLazy<FilesMcpClient.FilesMcpClient> _filesMcpClientLazy;
    private readonly ILogger<Agent> _logger;
    private readonly List<IInvariant> _invariants;
    
    private readonly Dictionary<TaskState, List<TaskState>> _transitions = new()
    {
        { TaskState.Start, [ TaskState.Planning ] },
        { TaskState.Planning, [ TaskState.Execution ] },
        { TaskState.Execution, [ TaskState.Validation, TaskState.Planning ] },
        { TaskState.Validation, [TaskState.Done, TaskState.Execution] },
        { TaskState.Done, [ TaskState.Planning ] } // Для следующей задачи
    };

    private TaskContext _context = new(
        TaskState.Planning,
        1,
        1,
        1);

    private bool IsPlanning => _context.state == TaskState.Planning;

    private Plan? _plan;
    
    public Agent(
        ClaudeConversationManager conversationManager,
        AsyncLazy<NormaMcpClient.NormaMcpClient> mcpClientLazy,
        AsyncLazy<FilesMcpClient.FilesMcpClient> filesMcpClientLazy,
        ILogger<Agent> logger)
    {
        _conversationManager = conversationManager;
        _mcpClientLazy = mcpClientLazy;
        _filesMcpClientLazy = filesMcpClientLazy;
        _logger = logger;
        _invariants = [  ];
    }

    private string LoadProfile()
    {
        try
        {
            var profile = File.ReadAllText("profile.md");
            return profile;
        }
        catch (Exception)
        {
            _logger.LogError("Failed to load profile.md");
            return "";
        }
    }

    private string BuildPrompt(string profile, string message, bool isPlanning) =>
        $"""
         [STATE] {_context.state}, step {_context.step}/{_context.total}
         [CURRENT] {(_context.state == TaskState.Execution ? _plan!.Stages[_context.currentStage - 1].Name : string.Empty)}
         [PLAN] {(_context.state == TaskState.Execution ? _plan!.ToString() : string.Empty)}
         [DONE] {(_context.state == TaskState.Execution ? _plan!.DoneString(_context.currentStage, _context.step) : string.Empty)}
         [PROFILE] {profile}
         [INVARIANTS] {string.Join(", ", _invariants.Select(invariant => invariant.Description))}
         [QUERY] {message}

         Rules:
         - Работай только в рамках current step
         - Не перепрыгивай этапы и шаги
         - Если step завершён - верни next step
         - Нарушение любого инварианта запрещено
         """ + (isPlanning ? "Разбей план на этапы, а каждый этап на шаги" : "");


    public async Task<string> ProcessMessageAsync(string message)
    {
        var query = message;
        
        do
        {
            GoAhead(query);

            var profile = LoadProfile();
            var prompt = BuildPrompt(profile, message, IsPlanning);

        var mcpClient = await _mcpClientLazy.Value;
        var filesMcpClient = await _filesMcpClientLazy.Value;
        string response = await _conversationManager.SendMessageWithToolsAsync(
            prompt,
            McpToolDefinitions.GetTools(),
            async (toolName, args) =>
            {
                try
                {
                    List<string> results = toolName switch
                    {
                        "get_ingredients" => await mcpClient.Ingredients(),
                        "get_orders" => await mcpClient.Orders(),
                        "get_orders_by_status" => await mcpClient.OrdersByStatus(
                            args.GetValueOrDefault("status")?.ToString() ?? ""),
                        "write_string_to_file" =>
                        [
                            await filesMcpClient.WriteStringToFileAsync(
                                args.GetValueOrDefault("content")?.ToString() ?? "",
                                args.GetValueOrDefault("filePath")?.ToString() ?? "")
                        ],
                        _ => [ $"Неизвестный инструмент: {toolName}" ]
                    };
                    return string.Join("\n", results);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error executing tool {ToolName}", toolName);
                    return $"Ошибка выполнения инструмента {toolName}: {ex.Message}";
                }
            },
            isPlanning: IsPlanning);

            if (IsPlanning)
            {
                _plan = LoadPlan(response);
                return _plan.ToString();
            }

            var state = _context.state;

            if (!ValidateResponse(response))
            {
                _logger.LogWarning("Нарушение инварианта");
                _context = NextStage(_context, state);
                query = "Был нарушен инвариант. Исправь";
            }
            else
            {
                if (!DoneIfNeeded())
                {
                    _context = NextStage(_context, state);
                }
                
                return response;
            }
        } while (true);
    }

    private Plan LoadPlan(string message)
    {
        return JsonSerializer.Deserialize<Plan>(message)!;
    }

    private TaskContext NextStage(TaskContext ctx, TaskState target)
    {
        var allowed = _transitions[ctx.state];
        return !allowed.Contains(target)
            ? throw new InvalidOperationException($"Invalid transition from {ctx.state} to {target}")
            : ctx with { state = target };
    }

    private void GoAhead(string message)
    {
        switch (_context.state)
        {
            case TaskState.Start or TaskState.Done:
                _context = NextStage(_context, TaskState.Planning);
                return;
            case TaskState.Planning when message.ToLower().Contains("продолжай"):
                StartPlan();
                return;
            case TaskState.Execution when message.ToLower().Contains("продолжай"):
                ContinuePlan();
                return;
        }
    }

    private void StartPlan()
    {
        _context = _context with { currentStage = 1, step = 1, total = _plan.Stages.First().Steps.Length };
        _context = NextStage(_context, TaskState.Execution);
    }
    
    private void ContinuePlan()
    {
        if (_context.step < _context.total)
        {
            _context = _context with { step = _context.step + 1 };
            return;
        }
        
        if (_context.currentStage >= _plan.Stages.Length)
            return;
        
        _context = _context with { currentStage = _context.currentStage + 1, step = 1, total = _plan.Stages[_context.currentStage].Steps.Length };
    }

    private bool DoneIfNeeded()
    {
        if (_context.currentStage == _plan.Stages.Length && _context.step == _plan.Stages.Last().Steps.Length)
        {
            _context = NextStage(_context, TaskState.Done);
            return true;
        }
        
        return false;
    }
    
    private bool ValidateResponse(string message)
    {
        _context = NextStage(_context, TaskState.Validation);
        return _invariants.All(invariant => invariant.Check(message));
    }
}