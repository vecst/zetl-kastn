using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;

namespace ZETL;

public partial class App : Application
{
    private ZetlAvaloniaHost? host;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        // Zetl's keyboard hook treats its own windows, and Kastn's, differently
        // from other apps; popups also stop holds from opening another popup.
        ZetlWindowTag.TagAllWindows(window => window is ZetlPopupWindow);
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            if (ZetlPreviewRunner.TryCreate(this, Program.StartupArgs) is { } preview)
            {
                desktop.Exit += (_, _) => preview.Dispose();
                desktop.MainWindow = preview.MainWindow;
            }
            else
            {
                var dataDirectory = Program.StartupArgs
                    .FirstOrDefault(arg => arg.StartsWith("--data-dir=", StringComparison.OrdinalIgnoreCase))
                    ?["--data-dir=".Length..];
                host = new ZetlAvaloniaHost(this, desktop, dataDirectory);
                desktop.Exit += (_, _) =>
                {
                    host?.Dispose();
                    host = null;
                };
                if (Program.StartupArgs.Contains("--open-board", StringComparer.OrdinalIgnoreCase))
                {
                    Dispatcher.UIThread.Post(() => host?.OpenBoard());
                }
            }
        }
        base.OnFrameworkInitializationCompleted();
    }
}
