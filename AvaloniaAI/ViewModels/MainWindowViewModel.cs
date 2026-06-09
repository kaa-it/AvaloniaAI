using System;
using System.Threading.Tasks;
using Anthropic.Models.Messages;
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

    public MainWindowViewModel()
    {
    }

    public MainWindowViewModel(AiService aiService)
    {
        _aiService = aiService;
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

            ResponseText = await _aiService.SendRequestAsync(RequestText);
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