using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using NetPreflight.App.Views;

namespace NetPreflight.App;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var isSmokeTest = desktop.Args?.Any(a =>
                string.Equals(a, "--smoke-test", StringComparison.OrdinalIgnoreCase)) == true;

            var win = new MainWindow(skipAutoStart: isSmokeTest);
            desktop.MainWindow = win;

            if (isSmokeTest)
            {
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
                timer.Tick += (_, _) =>
                {
                    timer.Stop();
                    desktop.Shutdown(0);
                };
                win.Opened += (_, _) => timer.Start();
            }
        }

        base.OnFrameworkInitializationCompleted();
    }
}
