using System.ComponentModel;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;

namespace FilesMcpServer.Tools;

[McpServerToolType]
internal class WriteFileTool
{
    private readonly ILogger<WriteFileTool> _logger;

    public WriteFileTool(ILogger<WriteFileTool> logger)
    {
        _logger = logger;
    }

    [McpServerTool, Description("Записывает строку в указанный файл. Если файл существует — перезаписывает его.")]
    public async Task<string> WriteStringToFileAsync(
        [Description("Содержимое для записи в файл")] string content,
        [Description("Полный путь к файлу, в который нужно записать данные")] string filePath,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(filePath))
            return "Ошибка: путь к файлу не может быть пустым.";

        if (content == null)
            return "Ошибка: содержимое не может быть null.";

        _logger.LogInformation("Writing to file: {FilePath}", filePath);

        try
        {
            var directory = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            await File.WriteAllTextAsync(filePath, content, cancellationToken);

            var fileInfo = new FileInfo(filePath);
            _logger.LogInformation("Successfully wrote {Size} bytes to {FilePath}", fileInfo.Length, filePath);

            return $"Файл успешно записан: {filePath} ({fileInfo.Length} байт)";
        }
        catch (UnauthorizedAccessException ex)
        {
            _logger.LogError(ex, "Access denied writing to {FilePath}", filePath);
            return $"Ошибка: нет прав на запись в файл '{filePath}'.";
        }
        catch (DirectoryNotFoundException ex)
        {
            _logger.LogError(ex, "Directory not found for {FilePath}", filePath);
            return $"Ошибка: директория для файла '{filePath}' не найдена.";
        }
        catch (IOException ex)
        {
            _logger.LogError(ex, "IO error writing to {FilePath}", filePath);
            return $"Ошибка ввода-вывода при записи в '{filePath}': {ex.Message}";
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning("Write to {FilePath} was cancelled", filePath);
            return "Запись была отменена.";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error writing to {FilePath}", filePath);
            return $"Неожиданная ошибка: {ex.Message}";
        }
    }
}
