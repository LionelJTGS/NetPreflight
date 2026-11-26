using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using NetPreflight.App.Services;
using NetPreflight.App.Views;

namespace NetPreflight.App;

public partial class App : Application
{
    public static readonly ThemeVariant CyberVariant = new("Cyber", ThemeVariant.Dark);
    public static readonly ThemeVariant TerminalVariant = new("Terminal", ThemeVariant.Dark);

    private TrayIcon? _trayIcon;
    private WindowIcon? _fallbackTrayIcon;
    private DispatcherTimer? _blinkTimer;
    private int _blinkTicksLeft;
    private string _blinkState = "none";

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        RegisterCustomSkins();
    }

    public static void ApplySkin(string? skin)
    {
        if (Current is null) return;
        var norm = skin?.Trim().ToLowerInvariant();
        Current.RequestedThemeVariant = norm switch
        {
            "light" => ThemeVariant.Light,
            "dark" => ThemeVariant.Dark,
            "cyber" => CyberVariant,
            "terminal" => TerminalVariant,
            _ => ThemeVariant.Default
        };
    }

    private void RegisterCustomSkins()
    {
        Resources.ThemeDictionaries[CyberVariant] = BuildPalette(
            appBackground: "#0B0F1A",
            cardBackground: "#111827",
            cardBorder: "#2A2F55",
            subtleSurface: "#1A2040",
            textPrimary: "#E6F1FF",
            textSecondary: "#8FA3C7",
            accent: "#00E5FF",
            accentSoft: "#0E2E3A",
            passBrush: "#39FF88",
            passSoft: "#0F2E22",
            warnBrush: "#FFD23F",
            warnSoft: "#33290E",
            failBrush: "#FF3D7F",
            failSoft: "#3A1024",
            skipBrush: "#7C87A6",
            skipSoft: "#1B2036",
            runningBrush: "#00E5FF",
            runningSoft: "#0E2E3A",
            mapLand: "#1F2A4A");

        Resources.ThemeDictionaries[TerminalVariant] = BuildPalette(
            appBackground: "#050805",
            cardBackground: "#0A120A",
            cardBorder: "#1F4D1F",
            subtleSurface: "#0F1F0F",
            textPrimary: "#7CFF7C",
            textSecondary: "#4FBF4F",
            accent: "#33FF33",
            accentSoft: "#0F2A0F",
            passBrush: "#33FF33",
            passSoft: "#0F2A0F",
            warnBrush: "#FFB000",
            warnSoft: "#2A2000",
            failBrush: "#FF5555",
            failSoft: "#2A0F0F",
            skipBrush: "#3F7F3F",
            skipSoft: "#0D1A0D",
            runningBrush: "#33FF33",
            runningSoft: "#0F2A0F",
            mapLand: "#143014");
    }

    private static ResourceDictionary BuildPalette(
        string appBackground,
        string cardBackground,
        string cardBorder,
        string subtleSurface,
        string textPrimary,
        string textSecondary,
        string accent,
        string accentSoft,
        string passBrush,
        string passSoft,
        string warnBrush,
        string warnSoft,
        string failBrush,
        string failSoft,
        string skipBrush,
        string skipSoft,
        string runningBrush,
        string runningSoft,
        string mapLand)
    {
        return new ResourceDictionary
        {
            ["AppBackground"] = new SolidColorBrush(Color.Parse(appBackground)),
            ["CardBackground"] = new SolidColorBrush(Color.Parse(cardBackground)),
            ["CardBorder"] = new SolidColorBrush(Color.Parse(cardBorder)),
            ["SubtleSurface"] = new SolidColorBrush(Color.Parse(subtleSurface)),
            ["TextPrimary"] = new SolidColorBrush(Color.Parse(textPrimary)),
            ["TextSecondary"] = new SolidColorBrush(Color.Parse(textSecondary)),
            ["Accent"] = new SolidColorBrush(Color.Parse(accent)),
            ["AccentSoft"] = new SolidColorBrush(Color.Parse(accentSoft)),
            ["PassBrush"] = new SolidColorBrush(Color.Parse(passBrush)),
            ["PassSoft"] = new SolidColorBrush(Color.Parse(passSoft)),
            ["WarnBrush"] = new SolidColorBrush(Color.Parse(warnBrush)),
            ["WarnSoft"] = new SolidColorBrush(Color.Parse(warnSoft)),
            ["FailBrush"] = new SolidColorBrush(Color.Parse(failBrush)),
            ["FailSoft"] = new SolidColorBrush(Color.Parse(failSoft)),
            ["SkipBrush"] = new SolidColorBrush(Color.Parse(skipBrush)),
            ["SkipSoft"] = new SolidColorBrush(Color.Parse(skipSoft)),
            ["RunningBrush"] = new SolidColorBrush(Color.Parse(runningBrush)),
            ["RunningSoft"] = new SolidColorBrush(Color.Parse(runningSoft)),
            ["MapLand"] = new SolidColorBrush(Color.Parse(mapLand))
        };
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
            string? skinOverride = null;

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
                else if (string.Equals(args[i], "--skin", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    skinOverride = args[++i];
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
                DemoScore: demoScore,
                SkinOverride: skinOverride);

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
                win.TrayStatusChanged += (state, blink) =>
                {
                    Dispatcher.UIThread.Post(() => SetTrayStatus(state, blink));
                };
            }

            desktop.Exit += (_, _) =>
            {
                _blinkTimer?.Stop();
                _blinkTimer = null;
                _trayIcon?.Dispose();
                _trayIcon = null;
            };
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void SetTrayStatus(string state, bool blink)
    {
        if (_trayIcon is null) return;

        _blinkTimer?.Stop();
        _blinkTimer = null;

        var targetIcon = TrayIconRenderer.Create(state) ?? _fallbackTrayIcon;
        if (targetIcon is not null)
            _trayIcon.Icon = targetIcon;

        if (!blink) return;

        _blinkState = state;
        _blinkTicksLeft = 12;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        timer.Tick += (_, _) =>
        {
            if (_trayIcon is null)
            {
                timer.Stop();
                return;
            }

            _blinkTicksLeft--;
            if (_blinkTicksLeft <= 0)
            {
                timer.Stop();
                _blinkTimer = null;
                var endIcon = TrayIconRenderer.Create(_blinkState) ?? _fallbackTrayIcon;
                if (endIcon is not null) _trayIcon.Icon = endIcon;
                return;
            }

            var phase = (_blinkTicksLeft % 2 == 0) ? _blinkState : "none";
            var ico = TrayIconRenderer.Create(phase) ?? _fallbackTrayIcon;
            if (ico is not null) _trayIcon.Icon = ico;
        };
        _blinkTimer = timer;
        timer.Start();
    }

    private void SetupTrayIcon(IClassicDesktopStyleApplicationLifetime desktop, MainWindow win)
    {
        try
        {
            var iconUri = new Uri("avares://NetPreflight.App/Assets/app.ico");
            using var stream = AssetLoader.Open(iconUri);
            _fallbackTrayIcon = new WindowIcon(stream);

            var trayIcon = new TrayIcon
            {
                Icon = TrayIconRenderer.Create("none") ?? _fallbackTrayIcon,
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
