using System;
using System.Threading.Tasks;
using AvaloniaAI.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AvaloniaAI.ViewModels;

public partial class MainWindowViewModel : ViewModelBase
{
    private readonly AiService? _aiService;

    [ObservableProperty] private string _requestText = string.Empty;

    [ObservableProperty] private string _responseText = string.Empty;

    [ObservableProperty] private bool _isLoading;
    
    [ObservableProperty] private string _history = string.Empty;

    public MainWindowViewModel()
    {
    }

    public MainWindowViewModel(AiService aiService)
    {
        _aiService = aiService;
        
        InitializeAsync().ConfigureAwait(false);
    }

    private async Task InitializeAsync()
    {
        if (_aiService is not null)
        {
            var historySize = await _aiService.GetHistorySizeAsync();
            History = $"История: {historySize}   Запрос: 0   Ответ: 0";
        }
    }

    [RelayCommand]
    private async Task SendAsync()
    {
        if (_aiService is null)
        {
            ResponseText = "AIService is not available.";
            return;
        }

        try
        {
            IsLoading = true;
            ResponseText = string.Empty;

            var response = await _aiService.SendRequestAsync(RequestText);
            ResponseText = response.Answer;
            History = $"История: {response.HistoryTokens}   Запрос: {response.RequestTokens}   Ответ: {response.ResponseTokens}";
        }
        catch (Exception exception)
        {
            ResponseText = $"Request failed: {exception.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }
}