using System;
using System.Net.Http;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using AvaloniaAI.Services;
using AvaloniaAI.ViewModels;
using AvaloniaAI.Views;
using Microsoft.Extensions.DependencyInjection;

namespace AvaloniaAI;

public partial class App : Application
{
    private ServiceProvider? _serviceProvider;
    
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        var services = new ServiceCollection();
        
        if (Avalonia.Controls.Design.IsDesignMode)
        {
            // Explicitly set variables for the previewer background process
            Environment.SetEnvironmentVariable("ANTHROPIC_API_KEY", "your_value_here");
        }
        
        var apiKey = Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY")
                     ?? throw new InvalidOperationException("ANTHROPIC_API_KEY environment variable is not set.");
        
        
        services.AddTransient(_ => new AiService(apiKey));
        services.AddTransient<MainWindowViewModel>();

        _serviceProvider = services.BuildServiceProvider();
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var mainWindowViewModel = _serviceProvider.GetRequiredService<MainWindowViewModel>();
            var viewLocator = new ViewLocator();

            if (viewLocator.Build(mainWindowViewModel) is not Window mainWindow)
            {
                throw new InvalidOperationException("MainWindow could not be located.");
            }

            mainWindow.DataContext = mainWindowViewModel;
            desktop.MainWindow = mainWindow;

        }

        base.OnFrameworkInitializationCompleted();
    }
}
