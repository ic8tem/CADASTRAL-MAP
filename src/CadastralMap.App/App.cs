using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using CadastralMap.App.Views;

namespace CadastralMap.App;

public sealed class App : Application
{
    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = ThemeVariant.Light;
        Name = "CADASTRAL-MAP";
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            AppServices.Init();
            Rotella.SoloDopoClic();
            desktop.MainWindow = new MainWindow();
            desktop.ShutdownRequested += (_, _) => AppServices.Shutdown();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
