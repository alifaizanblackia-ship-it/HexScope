using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace HexScope;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // A file path on the command line is opened straight away.
            desktop.MainWindow = new MainWindow(desktop.Args?.FirstOrDefault());
        }
        base.OnFrameworkInitializationCompleted();
    }
}
