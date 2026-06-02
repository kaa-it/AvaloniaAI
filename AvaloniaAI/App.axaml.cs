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
using Microsoft.Extensions.Http;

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

        services.AddHttpClient("authClient", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(30);
        });
        services.AddTransient<AiService>();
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
