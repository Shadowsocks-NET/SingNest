using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using SingboxGui.Services;
using SingboxGui.Views;
using SingboxGui.Views.Pages;

namespace SingboxGui;

public class App : Application
{
    public static string[] Args { get; set; } = [];

    public static Window? MainWindow =>
        (Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;

    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var cleanedProxy = SystemProxyService.CleanupIfOwned();
            var services = new AppServices();
            if (cleanedProxy && services.Settings.Current.SystemProxy)
                services.Settings.Update(s => s.SystemProxy = false);
            ApplyTheme(services.Settings.Current.Theme);
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            desktop.MainWindow = new MainWindow(services);
        }

        base.OnFrameworkInitializationCompleted();
    }

    public static void ApplyTheme(string theme)
    {
        if (Current is null) return;
        Current.RequestedThemeVariant = theme?.ToLowerInvariant() switch
        {
            "light" => ThemeVariant.Light,
            "dark" => ThemeVariant.Dark,
            _ => ThemeVariant.Default
        };
    }
}
