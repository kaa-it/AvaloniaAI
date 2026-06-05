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
    
    [ObservableProperty] private double _temperature;
    
    public Effort[] Efforts { get; } = Enum.GetValues<Effort>();
    
    [ObservableProperty] private Effort _selectedEffort;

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

    [RelayCommand]
    private async Task SendWithOptionsAsync()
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

            ResponseText = await _aiService.SendRequestWithOptionsAsync(RequestText);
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

    [RelayCommand]
    private async Task SendWithTemperatureAsync()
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

            ResponseText = await _aiService.SendRequestWithTemperatureAsync(RequestText, Temperature);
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
    
    [RelayCommand]
    private async Task SendWithEffortAsync()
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

            ResponseText = await _aiService.SendRequestWithEffortAsync(RequestText, SelectedEffort);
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