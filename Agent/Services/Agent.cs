using System.Text.Json;
using System.Text.Json.Serialization;

namespace Agent.Services;

internal enum TaskState
{
    Planning,
    Execution,
    Validation,
    Done
}

internal record TaskContext(
    string task,
    TaskState state,
    int step,
    int total,
    List<string> plan,
    List<string> done,
    string current
);

record Stage
{
    [JsonPropertyName( "name")]
    public string Name { get; init; }
    
    [JsonPropertyName( "steps")]
    public string[] Steps { get; init; }

    public override string ToString()
    {
        var text = "";
        
        for (var i = 0; i < Steps.Length; i++)
        {
            text += $"{i + 1}. {Steps[i]}\n";
        }

        return text == "" ? "Нет шагов" : text;
    }
}

record PlanResponse
{
    [JsonPropertyName( "stages")]
    public Stage[] Stages { get; init; }

    public override string ToString()
    {
        var text = "";

        for (var i = 0; i < Stages.Length; i++)
        {
            text += $"Этап {i + 1}. {Stages[i].Name}\nШаги:\n{Stages[i]}\n";
        }

        return text;
    }
}

internal class Agent(ClaudeConversationManager conversationManager, ILogger<Agent> logger)
{
    private TaskContext _context = new(
        "",
        TaskState.Planning,
        1,
        1,
        ["Составить план"],
        [],
        "Составить план");

    private bool IsPlanning => _context.state == TaskState.Planning;

    private string LoadProfile()
    {
        try
        {
            var profile = File.ReadAllText("profile.md");
            return profile;
        }
        catch (Exception)
        {
            logger.LogError("Failed to load profile.md");
            return "";
        }
    }

    private string BuildPrompt(string profile, string message, bool isPlanning) =>
        $"""
         [STATE] {_context.state}, step {_context.step}/{_context.total}
         [CURRENT] {_context.current}
         [PLAN] {string.Join(",", _context.plan)}
         [DONE] {string.Join(",", _context.done)}
         [PROFILE] {profile}
         [QUERY] {message}
         
         Rules:
         - Работай только в рамках current step
         - Не перепрыгивай этапы
         - Если step завершён - верни next step
         """ + (isPlanning ? "Разбей план на этапы, а каждый этап на шаги" : "");
  
    
    public async Task<string> ProcessMessageAsync(string message)
    {
        var profile = LoadProfile();
        var prompt = BuildPrompt(profile, message, IsPlanning);
        var response = await conversationManager.SendMessageAsync(prompt, IsPlanning);

        if (IsPlanning)
        {
            return LoadPlan(response).ToString();
        }
        
        return response;
    }

    private PlanResponse LoadPlan(string message)
    {
       return JsonSerializer.Deserialize<PlanResponse>(message)!;
    }
}