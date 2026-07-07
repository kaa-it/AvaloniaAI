namespace Agent.Services;

public interface IConversationManager
{
    Task InitializeAsync();
    Task<string> SendMessageAsync(string userPrompt, bool isPlanning);
    int CalculateHistorySize();
}
