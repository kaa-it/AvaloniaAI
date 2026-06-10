namespace Agent.Models;

public class MessageResponse
{
    public string Answer { get; set; } = string.Empty;
    public int HistoryTokens { get; set; }
    public int RequestTokens { get; set; }
    public int ResponseTokens { get; set; }
}