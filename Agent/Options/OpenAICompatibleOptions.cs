namespace Agent.Options;

public class OpenAICompatibleOptions
{
    public const string OpenAICompatible = "OpenAICompatible";

    public string BaseUrl { get; set; } = "http://localhost:1234/v1";
    public string Model { get; set; } = string.Empty;
    public string ApiKey { get; set; } = string.Empty;
}
