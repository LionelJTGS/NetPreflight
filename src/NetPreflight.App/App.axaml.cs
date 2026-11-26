using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Threading;
using NetPreflight.App.Views;

namespace NetPreflight.App;

public partial class App : Application
{
    private TrayIcon? _trayIcon;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var args = desktop.Args ?? [];
            var isSmokeTest = args.Any(a => string.Equals(a, "--smoke-test", StringComparison.OrdinalIgnoreCase));

            string? startTab = null;
            string? demoFlag = null;
            string? demoPrev = null;
            string? demoToast = null;
            int? demoScore = null;

            for (var i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], "--start-tab", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    startTab = args[++i];
                else if (string.Equals(args[i], "--demo-flag", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    demoFlag = args[++i];
                else if (string.Equals(args[i], "--demo-prev", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    demoPrev = args[++i];
                else if (string.Equals(args[i], "--demo-toast", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    demoToast = args[++i];
                else if (string.Equals(args[i], "--demo-score", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length &&
                         int.TryParse(args[++i], out var parsedScore))
                    demoScore = parsedScore;
            }

            var isDemoOrSmoke = isSmokeTest ||
                                !string.IsNullOrWhiteSpace(demoFlag) ||
                                !string.IsNullOrWhiteSpace(demoToast) ||
                                demoScore.HasValue;

            var options = new MainWindowOptions(
                SkipAutoStart: isDemoOrSmoke,
                StartTab: startTab,
                DemoFlag: demoFlag,
                DemoPrev: demoPrev,
                DemoToast: demoToast,
                DemoScore: demoScore);

            var win = new MainWindow(options);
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
            else if (!isDemoOrSmoke)
            {
                SetupTrayIcon(desktop, win);
                win.TrayTooltipChanged += tip =>
                {
                    if (_trayIcon is not null)
                        Dispatcher.UIThread.Post(() => _trayIcon.ToolTipText = tip);
                };
            }

            desktop.Exit += (_, _) =>
            {
                _trayIcon?.Dispose();
                _trayIcon = null;
            };
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void SetupTrayIcon(IClassicDesktopStyleApplicationLifetime desktop, MainWindow win)
    {
        try
        {
            var iconUri = new Uri("avares://NetPreflight.App/Assets/app.ico");
            using var stream = AssetLoader.Open(iconUri);
            var trayIcon = new TrayIcon
            {
                Icon = new WindowIcon(stream),
                ToolTipText = "AI 网络环境自检",
                IsVisible = true
            };
            trayIcon.Clicked += (_, _) => win.RestoreFromTray();

            var showItem = new NativeMenuItem("显示主窗口");
            showItem.Click += (_, _) => win.RestoreFromTray();

            var recheckItem = new NativeMenuItem("重新检测");
            recheckItem.Click += (_, _) => win.TriggerRecheck();

            var exitItem = new NativeMenuItem("退出");
            exitItem.Click += (_, _) => desktop.Shutdown(0);

            var menu = new NativeMenu();
            menu.Items.Add(showItem);
            menu.Items.Add(recheckItem);
            menu.Items.Add(new NativeMenuItemSeparator());
            menu.Items.Add(exitItem);
            trayIcon.Menu = menu;

            _trayIcon = trayIcon;
            TrayIcon.SetIcons(this, new TrayIcons { trayIcon });
        }
        catch
        {
            // 某些桌面环境托盘不可用时静默降级
        }
    }
}
