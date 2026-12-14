using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace GitVisualizer.App;

public sealed class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow(SettingsStore.CreateDefault());
            desktop.MainWindow = window;
            if (desktop.Args is [var path, ..]) _ = window.OpenAsync(path);
        }
        base.OnFrameworkInitializationCompleted();
    }
}
