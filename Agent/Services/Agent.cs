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

internal class Agent
{
    private TaskContext _context;
    private readonly ILogger<Agent> _logger;
    private readonly ClaudeConversationManager _conversationManager;

    public Agent(ClaudeConversationManager conversationManager, ILogger<Agent> logger)
    {
        _context = new TaskContext(
            "",
            TaskState.Planning,
            1,
            1,
            ["Составить план"],
            [],
            "Составить план");
        
        _logger = logger;
        _conversationManager = conversationManager;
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

    private string BuildPrompt(string profile, string message) =>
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
         """;
  
    
    public async Task<string> ProcessMessageAsync(string message)
    {
        var profile = LoadProfile();
        var prompt = BuildPrompt(profile, message);
        var response = await _conversationManager.SendMessageAsync(prompt);
        return response;
    }
}