using System.Globalization;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NetPreflight.App.Services;
using NetPreflight.App.ViewModels;
using NetPreflight.Core;
using NetPreflight.Core.Models;
using NetPreflight.Core.Platform;
using NetPreflight.Core.Storage;

namespace NetPreflight.App.Views;

public sealed record MainWindowOptions(
    bool SkipAutoStart = false,
    string? StartTab = null,
    string? DemoFlag = null,
    string? DemoPrev = null,
    string? DemoToast = null,
    int? DemoScore = null,
    string? SkinOverride = null);

public partial class MainWindow : Window
{
    public static bool SkipAutoStartForTests { get; set; }

    private readonly MainWindowViewModel _vm;
    private readonly IPlatform _platform;
    private readonly AppPaths _paths;
    private readonly PreflightRunner _runner;
    private readonly MainWindowOptions _options;
    private readonly MonitorService _monitor;

    private AppConfig _cfg;
    private LaunchTarget _target;
    private Overall _overall = Overall.Green;
    private ProxyInfo? _lastProxyInfo;
    private bool _initializing = true;
    private bool _autoCancelled;
    private CancellationTokenSource? _checkCts;
    private CancellationTokenSource? _animCts;
    private Task? _flagOverlayTask;
    private readonly List<Task> _pendingReveals = [];
    private DispatcherTimer? _countdownTimer;
    private ToastWindow? _activeToast;
    private int _countdownLeft;
    private string _lastTrayState = "none";

    public event Action<string>? TrayTooltipChanged;
    public event Action<string, bool>? TrayStatusChanged;

    public MainWindow() : this(new MainWindowOptions(SkipAutoStart: SkipAutoStartForTests))
    {
    }

    public MainWindow(bool skipAutoStart) : this(new MainWindowOptions(SkipAutoStart: skipAutoStart))
    {
    }

    public MainWindow(MainWindowOptions options)
    {
        InitializeComponent();

        _options = options;
        _vm = new MainWindowViewModel();
        _vm.SetCopyItemHandler(CopyTextToClipboard);
        _vm.SetActionHandlers(OnIgnoreToggled, OnAdviceAction);
        DataContext = _vm;

        _platform = PlatformFactory.CreateDefault();
        _paths = new AppPaths(_platform);
        _runner = new PreflightRunner(_platform, _paths);
        _cfg = ConfigStore.Load(_paths);
        var state = StateStore.Load(_paths);

        _target = ResolveInitialTarget(_cfg, state);
        _vm.WorkDir = ResolveInitialWorkDir(_cfg, state);
        _vm.SyncTarget(_target);
        _vm.IsMonitorEnabled = _cfg.EnableMonitor ?? true;
        _vm.MonitorIntervalMin = _cfg.MonitorIntervalMin ?? 5;
        TargetDesktopBtn.IsChecked = _target == LaunchTarget.Desktop;
        TargetCodeBtn.IsChecked = _target == LaunchTarget.Code;

        _monitor = new MonitorService(_paths, () => (_cfg, _runner.GetProxyInfo(_cfg, _target).Effective));
        _monitor.StateChanged += () => Dispatcher.UIThread.Post(SyncMonitorUiState);
        _monitor.AlertTriggered += alert => Dispatcher.UIThread.Post(() =>
        {
            RefreshHistoryView();
            RefreshPassportView();
            RaiseTray(alert.IsSevere ? "red" : _lastTrayState, true);
            ShowToastAlert(alert);
        });

        RefreshHistoryView();
        RefreshPassportView();
        ApplySkinVisuals(_options.SkinOverride ?? _cfg.Theme ?? "system");

        if (string.Equals(_options.StartTab, "history", StringComparison.OrdinalIgnoreCase))
            MainTabs.SelectedIndex = 1;
        else if (string.Equals(_options.StartTab, "passport", StringComparison.OrdinalIgnoreCase))
            MainTabs.SelectedIndex = 2;

        _initializing = false;

        WireEvents();
    }

    public void RestoreFromTray()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    public void TriggerRecheck()
    {
        RestoreFromTray();
        _cfg = ConfigStore.Load(_paths);
        _ = StartChecksAsync();
    }

    private void RaiseTray(string state, bool blink)
    {
        _lastTrayState = state;
        TrayStatusChanged?.Invoke(state, blink);
    }

    private void ApplySkinVisuals(string? skin)
    {
        var s = skin?.Trim().ToLowerInvariant() ?? "system";
        App.ApplySkin(s);
        Classes.Set("skin-cyber", s == "cyber");
        Classes.Set("skin-terminal", s == "terminal");
        FontFamily = s == "terminal"
            ? new FontFamily("Cascadia Mono, Consolas, Microsoft YaHei UI")
            : new FontFamily("Microsoft YaHei UI, PingFang SC, Segoe UI, Inter");
        ScanlineOverlay.IsVisible = s is "cyber" or "terminal";
        ScanlineOverlay.Opacity = s == "terminal" ? 0.08 : 0.05;
    }

    private void OnSkinMenuClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string skin })
        {
            _cfg.Theme = skin;
            ConfigStore.Save(_paths, _cfg);
            ApplySkinVisuals(skin);
        }
    }

    private void RefreshPassportView()
    {
        var entries = HistoryStore.Load(_paths);
        _vm.LoadPassport(entries, _cfg.UnsupportedCountries ?? []);
    }

    private void UpdateRadar()
    {
        var states = _vm.Items.Select(item =>
            item.IsPass ? "pass"
            : item.IsUnignoredWarn ? "warn"
            : item.IsEffectiveIgnored ? "ignored"
            : item.IsFail ? "fail"
            : item.IsSkip ? "skip"
            : "pending").ToList();
        HeroRadar.SetDotStates(states);
    }

    private void WireEvents()
    {
        TargetDesktopBtn.IsCheckedChanged += OnTargetRadioChanged;
        TargetCodeBtn.IsCheckedChanged += OnTargetRadioChanged;

        MainTabs.SelectionChanged += (_, e) =>
        {
            if (!ReferenceEquals(e.Source, MainTabs)) return;
            if (MainTabs.SelectedIndex == 1)
            {
                RefreshHistoryView();
                if (_cfg.EnableAnimations ?? true)
                    _ = AnimateHistoryRowsAsync();
            }
            else if (MainTabs.SelectedIndex == 2)
            {
                RefreshPassportView();
                if (_cfg.EnableAnimations ?? true)
                    _ = AnimatePassportStampsAsync();
            }
        };

        RefreshHistoryBtn.Click += (_, _) => RefreshHistoryView();

        ClearHistoryBtn.Click += async (_, _) =>
        {
            var choice = await MessageDialog.ShowAsync(
                this,
                "清空历史记录",
                "确定要清空全部本地出口 IP 变更历史记录吗？此操作不可恢复。",
                primaryText: "确认清空",
                cancelText: "取消",
                defaultCancel: true,
                kind: DialogKind.Warning);

            if (choice == DialogChoice.Primary)
            {
                HistoryStore.Clear(_paths);
                RefreshHistoryView();
            }
        };

        BrowseBtn.Click += async (_, _) =>
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "选择 Claude Code 启动工作目录",
                AllowMultiple = false
            });
            var picked = folders.FirstOrDefault()?.TryGetLocalPath();
            if (!string.IsNullOrWhiteSpace(picked))
            {
                _vm.WorkDir = picked;
                StateStore.SaveMerge(_paths, workDir: picked);
            }
        };

        RecheckBtn.Click += async (_, _) =>
        {
            _cfg = ConfigStore.Load(_paths);
            await StartChecksAsync();
        };

        CopyBtn.Click += async (_, _) =>
        {
            var items = _vm.Items.Where(x => x.Result is not null).Select(x => x.Result!);
            var report = Report.Format(items, _overall, _cfg.IgnoredChecks);
            await CopyTextToClipboardAsync(report);
            _vm.CountdownText = "已复制报告到剪贴板";
        };

        MonitorPill.Click += (_, _) =>
        {
            var next = !(_cfg.EnableMonitor ?? true);
            _cfg.EnableMonitor = next;
            ConfigStore.Save(_paths, _cfg);
            _monitor.Configure(next, _cfg.MonitorIntervalMin ?? 5);
        };

        ConfigBtn.Click += (_, _) =>
        {
            _cfg = ConfigStore.Load(_paths);
            _platform.OpenFile(_paths.ConfigPath);
        };

        AboutBtn.Click += async (_, _) =>
        {
            var dlg = new AboutDialog(_platform);
            await dlg.ShowDialog(this);
        };

        CancelAutoBtn.Click += (_, _) =>
        {
            _autoCancelled = true;
            StopCountdown();
            _vm.CountdownText = "已取消自动启动";
        };

        LaunchBtn.Click += async (_, _) => await LaunchAsync();

        PropertyChanged += (_, e) =>
        {
            if (e.Property == WindowStateProperty &&
                WindowState == WindowState.Minimized &&
                (_cfg.MinimizeToTray ?? true) &&
                !_options.SkipAutoStart)
            {
                Hide();
            }
        };

        Opened += async (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(_options.DemoFlag))
            {
                _vm.ConfigureDemoOverlay(_options.DemoFlag, _options.DemoPrev);
                await PlayFlagOverlayAsync(holdMs: 1800, CancellationToken.None);
                await PlayScoreOverlayAsync(holdMs: 1500, CancellationToken.None);
            }
            else if (!string.IsNullOrWhiteSpace(_options.DemoToast))
            {
                _vm.ConfigureDemoOverlay("JP", "US");
                ShowDemoToast(_options.DemoToast);
            }
            else if (_options.DemoScore.HasValue)
            {
                _vm.ConfigureDemoScore(_options.DemoScore.Value, previousScore: 80);
                await PlayScoreOverlayAsync(holdMs: 6000, CancellationToken.None);
            }
            else if (!_options.SkipAutoStart)
            {
                await StartChecksAsync();
            }
        };

        Closing += (_, _) =>
        {
            _monitor.Dispose();
            _activeToast?.Close();
            _activeToast = null;
            CancelChecks();
            CancelAnimations();
            StopCountdown();
            var targetStr = _target == LaunchTarget.Code ? "code" : "desktop";
            StateStore.SaveMerge(_paths, workDir: _vm.WorkDir?.Trim(), launchTarget: targetStr);
        };
    }

    private void SyncMonitorUiState()
    {
        _vm.IsMonitorEnabled = _monitor.IsEnabled;
        _vm.MonitorIntervalMin = _monitor.IntervalMinutes;
        _vm.MonitorLastProbeText = _monitor.LastProbeText;
        _vm.MonitorStatusText = _monitor.StatusSummary;
        TrayTooltipChanged?.Invoke($"AI 网络环境自检 · {_monitor.StatusSummary}");
    }

    private void OnIgnoreToggled(string checkId, bool ignored)
    {
        var list = _cfg.IgnoredChecks?.ToList() ?? [];
        if (ignored)
        {
            if (!list.Any(x => string.Equals(x, checkId, StringComparison.OrdinalIgnoreCase)))
                list.Add(checkId);
        }
        else
        {
            list.RemoveAll(x => string.Equals(x, checkId, StringComparison.OrdinalIgnoreCase));
        }

        _cfg.IgnoredChecks = list;
        ConfigStore.Save(_paths, _cfg);
        _overall = _vm.RecomputeOverall(list);
        UpdateRadar();
        RaiseTray(OverallToTrayState(_overall), false);
    }

    private void OnAdviceAction(AdviceAction action)
    {
        if (action == AdviceAction.OpenConfig)
        {
            _cfg = ConfigStore.Load(_paths);
            _platform.OpenFile(_paths.ConfigPath);
            return;
        }

        _platform.OpenSystemSettings(action);
    }

    private void ShowToastAlert(MonitorAlert alert, int autoCloseSec = 8)
    {
        try
        {
            _activeToast?.Close();
            var toast = new ToastWindow();
            toast.Configure(alert, () =>
            {
                RestoreFromTray();
                MainTabs.SelectedIndex = 0;
                RefreshHistoryView();
            }, autoCloseSec);
            toast.Closed += (_, _) =>
            {
                if (ReferenceEquals(_activeToast, toast))
                    _activeToast = null;
            };
            _activeToast = toast;
            toast.Show();
        }
        catch (Exception ex)
        {
            _paths.WriteLog($"显示监测弹窗失败：{ex.Message}");
        }
    }

    private void ShowDemoToast(string kind)
    {
        var alert = kind.Trim().ToLowerInvariant() switch
        {
            "ip" => new MonitorAlert(
                MonitorAlertKind.IpChanged,
                "出口 IP 已变更",
                "出口 IP 由 162.218.65.161 变更为 104.28.14.92（US）。",
                "US", "US", "162.218.65.161", "104.28.14.92",
                IsSevere: false),
            "lost" => new MonitorAlert(
                MonitorAlertKind.ConnectionLost,
                "网络连接中断",
                "后台监测检测到 Claude 服务当前不可达，请检查代理或节点连接。",
                "US", null, "162.218.65.161", null,
                IsSevere: true),
            "unsupported" => new MonitorAlert(
                MonitorAlertKind.UnsupportedCountry,
                "出口切换至不支持地区",
                "当前出口已变为 CN（114.114.114.114），该地区暂不受 Claude 支持，请立即切换节点。",
                "US", "CN", "162.218.65.161", "114.114.114.114",
                IsSevere: true),
            _ => new MonitorAlert(
                MonitorAlertKind.CountryChanged,
                "出口国家已切换",
                "节点出口由 美国 (US) 切换为 日本 (JP) · IP 103.21.244.18。",
                "US", "JP", "162.218.65.161", "103.21.244.18",
                IsSevere: false)
        };
        ShowToastAlert(alert, autoCloseSec: 25);
    }

    private async void OnTargetRadioChanged(object? sender, RoutedEventArgs e)
    {
        if (_initializing) return;
        var next = TargetCodeBtn.IsChecked == true ? LaunchTarget.Code : LaunchTarget.Desktop;
        if (next == _target) return;

        _target = next;
        var tagStr = _target == LaunchTarget.Code ? "code" : "desktop";
        StateStore.SaveMerge(_paths, launchTarget: tagStr);
        _vm.SyncTarget(_target);
        if (!_options.SkipAutoStart)
            await StartChecksAsync();
    }

    private void OnCheckCardPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source is Control ctrl && ctrl.FindAncestorOfType<Button>() is not null)
            return;

        if (sender is Border { DataContext: CheckItemViewModel itemVm })
            itemVm.ToggleExpandCommand.Execute(null);
    }

    private async void CopyTextToClipboard(string text)
    {
        await CopyTextToClipboardAsync(text);
        _vm.CountdownText = "已复制该检测项到剪贴板";
    }

    private async Task CopyTextToClipboardAsync(string text)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is not null)
            await clipboard.SetTextAsync(text);
    }

    private void RefreshHistoryView()
    {
        var entries = HistoryStore.Load(_paths);
        _vm.LoadHistory(entries, DateTimeOffset.Now);
    }

    private static LaunchTarget ResolveInitialTarget(AppConfig cfg, AppState state)
    {
        var raw = !string.IsNullOrWhiteSpace(state.LaunchTarget) ? state.LaunchTarget : cfg.LaunchTarget;
        return string.Equals(raw?.Trim(), "code", StringComparison.OrdinalIgnoreCase)
            ? LaunchTarget.Code
            : LaunchTarget.Desktop;
    }

    private static string ResolveInitialWorkDir(AppConfig cfg, AppState state)
    {
        if (!string.IsNullOrWhiteSpace(cfg.WorkDir) && Directory.Exists(cfg.WorkDir))
            return cfg.WorkDir;
        if (!string.IsNullOrWhiteSpace(state.WorkDir) && Directory.Exists(state.WorkDir))
            return state.WorkDir;
        return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    }

    private void CancelChecks()
    {
        _checkCts?.Cancel();
        _checkCts?.Dispose();
        _checkCts = null;
    }

    private void CancelAnimations()
    {
        _animCts?.Cancel();
        _animCts?.Dispose();
        _animCts = null;
        FlagOverlay.IsVisible = false;
        FlagOverlay.Opacity = 0;
        ScoreOverlay.IsVisible = false;
        ScoreOverlay.Opacity = 0;
    }

    private void StopCountdown()
    {
        if (_countdownTimer is not null)
        {
            _countdownTimer.Stop();
            _countdownTimer = null;
        }
        _vm.IsCountdownVisible = false;
        _vm.CountdownText = "";
    }

    private async Task StartChecksAsync()
    {
        StopCountdown();
        CancelChecks();
        CancelAnimations();
        _flagOverlayTask = null;
        _pendingReveals.Clear();

        var cts = new CancellationTokenSource();
        _checkCts = cts;
        _autoCancelled = false;

        // RunAsync 会追加新记录，所以必须先读取上次历史出口与评分
        var histBefore = HistoryStore.Load(_paths);
        var lastEntry = histBefore.Count > 0 ? histBefore[^1] : null;
        var prevIp = lastEntry?.Ip ?? "";
        var prevCountry = lastEntry?.Country ?? "";
        var stateBefore = StateStore.Load(_paths);
        var enableAnim = _cfg.EnableAnimations ?? true;

        _vm.ResetForRun(
            prevIp,
            prevCountry,
            _cfg.UnsupportedCountries,
            enableAnim,
            _cfg.IgnoredChecks,
            stateBefore.LastScore);
        UpdateRadar();
        RaiseTray("running", false);

        var targetSnapshot = _target;
        var cfgSnapshot = _cfg;
        var animCts = new CancellationTokenSource();
        _animCts = animCts;

        try
        {
            _lastProxyInfo = _runner.GetProxyInfo(cfgSnapshot, targetSnapshot);
            var list = await Task.Run(() => _runner.RunAsync(
                cfgSnapshot,
                targetSnapshot,
                res => Dispatcher.UIThread.Post(() =>
                {
                    if (cts.IsCancellationRequested) return;
                    if (!enableAnim || string.Equals(res.Id, "fatal", StringComparison.OrdinalIgnoreCase))
                        ApplyAndHandle(res, enableAnim, cts, animCts);
                    else
                        _pendingReveals.Add(RevealAsync(res, enableAnim, cts, animCts));
                }),
                cts.Token), cts.Token);

            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            try
            {
                await Task.WhenAll(_pendingReveals.ToArray());
            }
            catch
            {
                // 忽略翻牌动画被取消
            }

            if (cts.IsCancellationRequested) return;

            _overall = Verdicts.GetOverall(list, cfgSnapshot.IgnoredChecks);
            _vm.FinishRun(_overall, stateBefore.LastScore);
            RaiseTray(OverallToTrayState(_overall), false);
            StateStore.SaveMerge(_paths, lastScore: _vm.Score);
            RefreshHistoryView();
            RefreshPassportView();

            _monitor.SetBaseline(_vm.ExitIp == "—" ? null : _vm.ExitIp, _vm.ExitCountryCode);
            if (!_options.SkipAutoStart)
                _monitor.Configure(cfgSnapshot.EnableMonitor ?? true, cfgSnapshot.MonitorIntervalMin ?? 5);

            if (enableAnim)
            {
                var flagTask = _flagOverlayTask;
                if (flagTask is not null)
                {
                    try { await flagTask; } catch { }
                }
                if (cts.IsCancellationRequested) return;
                _ = PlayCompletionEffectAsync(_overall, animCts.Token);
                await PlayScoreOverlayAsync(holdMs: 1200, animCts.Token);
                if (cts.IsCancellationRequested) return;
            }

            if (_overall == Overall.Green && (cfgSnapshot.AutoLaunchOnPass ?? true) && !_autoCancelled)
            {
                // 自动启动倒计时开始时立即收起浮层避免遮挡
                FlagOverlay.IsVisible = false;
                ScoreOverlay.IsVisible = false;
                var sec = cfgSnapshot.AutoLaunchCountdownSec ?? 3;
                if (sec <= 0)
                    await LaunchAsync();
                else
                    StartCountdown(sec);
            }
        }
        catch (OperationCanceledException)
        {
            // 切换目标或重新检测时忽略取消
        }
        catch (Exception ex)
        {
            if (cts.IsCancellationRequested) return;
            _vm.ApplyResult(CheckResult.Create("fatal", "检测异常", CheckStatus.Fail,
                $"后台检测发生异常：{ex.Message}", ex.ToString()));
            _overall = Overall.Red;
            RaiseTray("red", false);
        }
    }

    private static string OverallToTrayState(Overall overall) => overall switch
    {
        Overall.Green => "green",
        Overall.Yellow => "yellow",
        _ => "red"
    };

    private void ApplyAndHandle(
        CheckResult res,
        bool enableAnim,
        CancellationTokenSource cts,
        CancellationTokenSource animCts)
    {
        if (cts.IsCancellationRequested) return;
        _vm.ApplyResult(res);
        UpdateRadar();

        if (string.Equals(res.Id, "ip", StringComparison.OrdinalIgnoreCase) && _vm.HasExitFlag && enableAnim)
        {
            _ = PlayHeroFlagPopAsync(animCts.Token);
            if (_vm.ShouldShowFlagOverlay)
                _flagOverlayTask = PlayFlagOverlayAsync(holdMs: 1200, animCts.Token);
        }
    }

    private async Task RevealAsync(
        CheckResult res,
        bool enableAnim,
        CancellationTokenSource cts,
        CancellationTokenSource animCts)
    {
        var item = _vm.Items.FirstOrDefault(x => string.Equals(x.Id, res.Id, StringComparison.OrdinalIgnoreCase));
        var card = item is not null ? FindCheckCard(item) : null;
        if (card is null)
        {
            ApplyAndHandle(res, enableAnim, cts, animCts);
            return;
        }

        try
        {
            card.RenderTransformOrigin = RelativePoint.Center;
            card.RenderTransform = new ScaleTransform(1.0, 1.0);

            var flipOut = new Animation
            {
                Duration = TimeSpan.FromMilliseconds(130),
                Easing = new CubicEaseIn(),
                FillMode = FillMode.Forward,
                Children =
                {
                    new KeyFrame { Cue = new Cue(0), Setters = { new Setter(ScaleTransform.ScaleXProperty, 1.0) } },
                    new KeyFrame { Cue = new Cue(1), Setters = { new Setter(ScaleTransform.ScaleXProperty, 0.0) } }
                }
            };
            await flipOut.RunAsync(card, animCts.Token);

            if (cts.IsCancellationRequested || animCts.IsCancellationRequested)
                return;

            ApplyAndHandle(res, enableAnim, cts, animCts);

            var flipIn = new Animation
            {
                Duration = TimeSpan.FromMilliseconds(220),
                Easing = new BackEaseOut(),
                FillMode = FillMode.Forward,
                Children =
                {
                    new KeyFrame { Cue = new Cue(0), Setters = { new Setter(ScaleTransform.ScaleXProperty, 0.0) } },
                    new KeyFrame { Cue = new Cue(1), Setters = { new Setter(ScaleTransform.ScaleXProperty, 1.0) } }
                }
            };
            await flipIn.RunAsync(card, animCts.Token);
        }
        catch
        {
            if (!cts.IsCancellationRequested && item is not null && !item.IsDone)
                ApplyAndHandle(res, enableAnim, cts, animCts);
        }
        finally
        {
            card.RenderTransform = new ScaleTransform(1.0, 1.0);
        }
    }

    private Border? FindCheckCard(CheckItemViewModel item)
    {
        Control? container = null;
        var leftIdx = _vm.LeftItems.IndexOf(item);
        if (leftIdx >= 0)
        {
            container = LeftChecks.ContainerFromIndex(leftIdx);
        }
        else
        {
            var rightIdx = _vm.RightItems.IndexOf(item);
            if (rightIdx >= 0)
                container = RightChecks.ContainerFromIndex(rightIdx);
        }

        if (container is null) return null;
        if (container is Border direct && direct.Classes.Contains("check-card"))
            return direct;
        return container.GetVisualDescendants()
            .OfType<Border>()
            .FirstOrDefault(b => b.Classes.Contains("check-card"));
    }

    private async Task PlayScoreOverlayAsync(int holdMs, CancellationToken ct)
    {
        try
        {
            var colorKey = _vm.IsOverallGreen ? "PassBrush"
                : _vm.IsOverallYellow ? "WarnBrush"
                : _vm.IsOverallRed ? "FailBrush"
                : "Accent";

            if (Application.Current is not null &&
                Application.Current.TryFindResource(colorKey, ActualThemeVariant, out var brushObj) &&
                brushObj is IBrush themeBrush)
            {
                ScoreOverlayArc.Stroke = themeBrush;
                ScoreOverlayNumber.Foreground = themeBrush;
                ScoreOverlayGlow.Stroke = themeBrush;
                ScoreOverlayTitle.Foreground = themeBrush;
                ScoreOverlayStamp.BorderBrush = themeBrush;
                ScoreOverlayStampText.Foreground = themeBrush;
            }

            var target = _vm.Score;
            ScoreOverlayArc.SweepAngle = 0;
            ScoreOverlayNumber.Text = "0";
            ScoreOverlay.Opacity = 0;
            ScoreOverlay.IsVisible = true;
            ScoreOverlayCard.Opacity = 0;
            ScoreOverlayCard.RenderTransform = new ScaleTransform(0.3, 0.3);
            ScoreOverlayShakeHost.RenderTransform = new TranslateTransform(0, 0);
            ScoreOverlayGlow.Opacity = 0;
            ScoreOverlayGlow.RenderTransform = new ScaleTransform(0.9, 0.9);
            ScoreOverlayNumber.RenderTransform = new ScaleTransform(1.0, 1.0);
            ScoreOverlayStampText.Text = string.IsNullOrEmpty(_vm.GradeText) ? Verdicts.GradeFor(target) : _vm.GradeText;
            ScoreOverlayStamp.Opacity = 0;
            ScoreOverlayStamp.RenderTransform = new ScaleTransform(2.6, 2.6);

            var bgFadeIn = new Animation
            {
                Duration = TimeSpan.FromMilliseconds(200),
                FillMode = FillMode.Forward,
                Children =
                {
                    new KeyFrame { Cue = new Cue(0), Setters = { new Setter(OpacityProperty, 0.0) } },
                    new KeyFrame { Cue = new Cue(1), Setters = { new Setter(OpacityProperty, 1.0) } }
                }
            };

            var cardPop = new Animation
            {
                Duration = TimeSpan.FromMilliseconds(550),
                Easing = new BackEaseOut(),
                FillMode = FillMode.Forward,
                Children =
                {
                    new KeyFrame { Cue = new Cue(0), Setters = { new Setter(ScaleTransform.ScaleXProperty, 0.3), new Setter(ScaleTransform.ScaleYProperty, 0.3), new Setter(OpacityProperty, 0.0) } },
                    new KeyFrame { Cue = new Cue(0.75), Setters = { new Setter(ScaleTransform.ScaleXProperty, 1.08), new Setter(ScaleTransform.ScaleYProperty, 1.08), new Setter(OpacityProperty, 1.0) } },
                    new KeyFrame { Cue = new Cue(1), Setters = { new Setter(ScaleTransform.ScaleXProperty, 1.0), new Setter(ScaleTransform.ScaleYProperty, 1.0), new Setter(OpacityProperty, 1.0) } }
                }
            };

            var bgFadeInTask = bgFadeIn.RunAsync(ScoreOverlay, ct);
            var cardPopTask = cardPop.RunAsync(ScoreOverlayCard, ct);

            var sw = System.Diagnostics.Stopwatch.StartNew();
            const double durationMs = 1100.0;
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                var t = Math.Min(1.0, sw.Elapsed.TotalMilliseconds / durationMs);
                var eased = 1.0 - Math.Pow(1.0 - t, 3);
                var v = target * eased;
                ScoreOverlayArc.SweepAngle = Math.Min(v * 3.6, 359.9);
                ScoreOverlayNumber.Text = ((int)Math.Round(v)).ToString();
                if (t >= 1.0) break;
                await Task.Delay(16, ct);
            }

            ScoreOverlayArc.SweepAngle = target >= 100 ? 359.9 : target * 3.6;
            ScoreOverlayNumber.Text = target.ToString();
            await Task.WhenAll(bgFadeInTask, cardPopTask);

            var glowSpread = new Animation
            {
                Duration = TimeSpan.FromMilliseconds(900),
                Easing = new CubicEaseOut(),
                FillMode = FillMode.Forward,
                Children =
                {
                    new KeyFrame { Cue = new Cue(0), Setters = { new Setter(ScaleTransform.ScaleXProperty, 0.9), new Setter(ScaleTransform.ScaleYProperty, 0.9), new Setter(OpacityProperty, 0.7) } },
                    new KeyFrame { Cue = new Cue(1), Setters = { new Setter(ScaleTransform.ScaleXProperty, 1.6), new Setter(ScaleTransform.ScaleYProperty, 1.6), new Setter(OpacityProperty, 0.0) } }
                }
            };

            var numBounce = new Animation
            {
                Duration = TimeSpan.FromMilliseconds(320),
                Easing = new BackEaseOut(),
                FillMode = FillMode.Forward,
                Children =
                {
                    new KeyFrame { Cue = new Cue(0), Setters = { new Setter(ScaleTransform.ScaleXProperty, 1.0), new Setter(ScaleTransform.ScaleYProperty, 1.0) } },
                    new KeyFrame { Cue = new Cue(0.5), Setters = { new Setter(ScaleTransform.ScaleXProperty, 1.25), new Setter(ScaleTransform.ScaleYProperty, 1.25) } },
                    new KeyFrame { Cue = new Cue(1), Setters = { new Setter(ScaleTransform.ScaleXProperty, 1.0), new Setter(ScaleTransform.ScaleYProperty, 1.0) } }
                }
            };

            var effectTasks = new List<Task>
            {
                glowSpread.RunAsync(ScoreOverlayGlow, ct),
                numBounce.RunAsync(ScoreOverlayNumber, ct)
            };
            if (_vm.IsOverallRed)
                effectTasks.Add(PlayShakeAsync(ScoreOverlayShakeHost, ct));

            await Task.WhenAll(effectTasks);

            var stampSlam = new Animation
            {
                Duration = TimeSpan.FromMilliseconds(280),
                Easing = new CubicEaseIn(),
                FillMode = FillMode.Forward,
                Children =
                {
                    new KeyFrame { Cue = new Cue(0.0), Setters = { new Setter(ScaleTransform.ScaleXProperty, 2.6), new Setter(ScaleTransform.ScaleYProperty, 2.6), new Setter(OpacityProperty, 0.0) } },
                    new KeyFrame { Cue = new Cue(0.8), Setters = { new Setter(ScaleTransform.ScaleXProperty, 0.92), new Setter(ScaleTransform.ScaleYProperty, 0.92), new Setter(OpacityProperty, 1.0) } },
                    new KeyFrame { Cue = new Cue(1.0), Setters = { new Setter(ScaleTransform.ScaleXProperty, 1.0), new Setter(ScaleTransform.ScaleYProperty, 1.0), new Setter(OpacityProperty, 1.0) } }
                }
            };
            await stampSlam.RunAsync(ScoreOverlayStamp, ct);

            ScoreOverlayShakeHost.RenderTransform = new TranslateTransform(0, 0);
            var thud = new Animation
            {
                Duration = TimeSpan.FromMilliseconds(140),
                FillMode = FillMode.Forward,
                Children =
                {
                    new KeyFrame { Cue = new Cue(0.0), Setters = { new Setter(TranslateTransform.YProperty, 0.0) } },
                    new KeyFrame { Cue = new Cue(0.4), Setters = { new Setter(TranslateTransform.YProperty, 4.0) } },
                    new KeyFrame { Cue = new Cue(1.0), Setters = { new Setter(TranslateTransform.YProperty, 0.0) } }
                }
            };
            await thud.RunAsync(ScoreOverlayShakeHost, ct);
            ScoreOverlayShakeHost.RenderTransform = new TranslateTransform(0, 0);

            await Task.Delay(holdMs, ct);

            var bgFadeOut = new Animation
            {
                Duration = TimeSpan.FromMilliseconds(300),
                FillMode = FillMode.Forward,
                Children =
                {
                    new KeyFrame { Cue = new Cue(0), Setters = { new Setter(OpacityProperty, 1.0) } },
                    new KeyFrame { Cue = new Cue(1), Setters = { new Setter(OpacityProperty, 0.0) } }
                }
            };
            await bgFadeOut.RunAsync(ScoreOverlay, ct);
        }
        catch
        {
            // 取消时直接隐藏
        }
        finally
        {
            ScoreOverlay.IsVisible = false;
            ScoreOverlay.Opacity = 0;
        }
    }

    private async Task PlayHeroFlagPopAsync(CancellationToken ct)
    {
        try
        {
            HeroFlagBox.RenderTransform = new ScaleTransform(0.1, 0.1);
            var anim = new Animation
            {
                Duration = TimeSpan.FromMilliseconds(350),
                Easing = new BackEaseOut(),
                FillMode = FillMode.Forward,
                Children =
                {
                    new KeyFrame { Cue = new Cue(0), Setters = { new Setter(ScaleTransform.ScaleXProperty, 0.1), new Setter(ScaleTransform.ScaleYProperty, 0.1) } },
                    new KeyFrame { Cue = new Cue(1), Setters = { new Setter(ScaleTransform.ScaleXProperty, 1.0), new Setter(ScaleTransform.ScaleYProperty, 1.0) } }
                }
            };
            await anim.RunAsync(HeroFlagBox, ct);
        }
        catch
        {
            // 动画被取消时恢复正常尺寸
        }
        finally
        {
            HeroFlagBox.RenderTransform = new ScaleTransform(1.0, 1.0);
        }
    }

    private static string LocalRegion()
    {
        try
        {
            return RegionInfo.CurrentRegion.TwoLetterISORegionName.Trim().ToUpperInvariant();
        }
        catch
        {
            return "";
        }
    }

    private async Task PlayFlagOverlayAsync(int holdMs, CancellationToken ct)
    {
        try
        {
            var colorKey = _vm.IsUnsupportedRegion ? "FailBrush"
                : _vm.IsCountryChanged ? "WarnBrush"
                : "Accent";

            if (Application.Current is not null &&
                Application.Current.TryFindResource(colorKey, ActualThemeVariant, out var brushObj) &&
                brushObj is IBrush accentBrush)
            {
                FlagOverlayRing.Stroke = accentBrush;
                FlagOverlayTitle.Foreground = _vm.IsUnsupportedRegion || _vm.IsCountryChanged
                    ? accentBrush
                    : (Application.Current.TryFindResource("TextPrimary", ActualThemeVariant, out var tp) && tp is IBrush tb
                        ? tb
                        : accentBrush);
                FlagOverlayCard.BorderBrush = _vm.IsUnsupportedRegion ? accentBrush : FlagOverlayCard.BorderBrush;
            }

            var dest = _vm.ExitCountryCode?.Trim().ToUpperInvariant() ?? "";
            var origin = _vm.IsCountryChanged ? _vm.PreviousCountry : LocalRegion();
            var showArc = !string.IsNullOrEmpty(origin) &&
                          !string.IsNullOrEmpty(dest) &&
                          !string.Equals(origin, dest, StringComparison.OrdinalIgnoreCase) &&
                          WorldMapData.TryGetPoint(origin, out _) &&
                          WorldMapData.TryGetPoint(dest, out _);

            FlagOverlayMap.OriginIso = origin;
            FlagOverlayMap.DestIso = dest;
            FlagOverlayMap.ShowArc = showArc;
            FlagOverlayMap.PinBrushKey = colorKey;
            FlagOverlayMap.ArcProgress = 0;
            FlagOverlayMap.PinPulse = 0;

            FlagOverlay.Opacity = 0;
            FlagOverlay.IsVisible = true;
            FlagOverlayCard.Opacity = 0;
            FlagOverlayCard.RenderTransform = new ScaleTransform(0.3, 0.3);
            FlagOverlayShakeHost.RenderTransform = new TranslateTransform(0, 0);
            FlagOverlayRing.Opacity = 0;
            FlagOverlayRing.RenderTransform = new ScaleTransform(0.8, 0.8);
            FlagNewBox.RenderTransform = new ScaleTransform(_vm.IsCountryChanged ? 0.2 : 1.0, _vm.IsCountryChanged ? 0.2 : 1.0);

            var bgFadeIn = new Animation
            {
                Duration = TimeSpan.FromMilliseconds(200),
                FillMode = FillMode.Forward,
                Children =
                {
                    new KeyFrame { Cue = new Cue(0), Setters = { new Setter(OpacityProperty, 0.0) } },
                    new KeyFrame { Cue = new Cue(1), Setters = { new Setter(OpacityProperty, 1.0) } }
                }
            };

            var cardPop = new Animation
            {
                Duration = TimeSpan.FromMilliseconds(550),
                Easing = new BackEaseOut(),
                FillMode = FillMode.Forward,
                Children =
                {
                    new KeyFrame { Cue = new Cue(0), Setters = { new Setter(ScaleTransform.ScaleXProperty, 0.3), new Setter(ScaleTransform.ScaleYProperty, 0.3), new Setter(OpacityProperty, 0.0) } },
                    new KeyFrame { Cue = new Cue(0.75), Setters = { new Setter(ScaleTransform.ScaleXProperty, 1.08), new Setter(ScaleTransform.ScaleYProperty, 1.08), new Setter(OpacityProperty, 1.0) } },
                    new KeyFrame { Cue = new Cue(1), Setters = { new Setter(ScaleTransform.ScaleXProperty, 1.0), new Setter(ScaleTransform.ScaleYProperty, 1.0), new Setter(OpacityProperty, 1.0) } }
                }
            };

            var ringSpread = new Animation
            {
                Duration = TimeSpan.FromMilliseconds(900),
                Easing = new CubicEaseOut(),
                FillMode = FillMode.Forward,
                Children =
                {
                    new KeyFrame { Cue = new Cue(0), Setters = { new Setter(ScaleTransform.ScaleXProperty, 0.8), new Setter(ScaleTransform.ScaleYProperty, 0.8), new Setter(OpacityProperty, 0.65) } },
                    new KeyFrame { Cue = new Cue(1), Setters = { new Setter(ScaleTransform.ScaleXProperty, 1.8), new Setter(ScaleTransform.ScaleYProperty, 1.8), new Setter(OpacityProperty, 0.0) } }
                }
            };

            var tasks = new List<Task>
            {
                bgFadeIn.RunAsync(FlagOverlay, ct),
                cardPop.RunAsync(FlagOverlayCard, ct),
                ringSpread.RunAsync(FlagOverlayRing, ct)
            };

            if (_vm.IsCountryChanged)
            {
                tasks.Add(Task.Run(async () =>
                {
                    await Task.Delay(200, ct);
                    await Dispatcher.UIThread.InvokeAsync(async () =>
                    {
                        var newFlagPop = new Animation
                        {
                            Duration = TimeSpan.FromMilliseconds(350),
                            Easing = new BackEaseOut(),
                            FillMode = FillMode.Forward,
                            Children =
                            {
                                new KeyFrame { Cue = new Cue(0), Setters = { new Setter(ScaleTransform.ScaleXProperty, 0.2), new Setter(ScaleTransform.ScaleYProperty, 0.2) } },
                                new KeyFrame { Cue = new Cue(1), Setters = { new Setter(ScaleTransform.ScaleXProperty, 1.0), new Setter(ScaleTransform.ScaleYProperty, 1.0) } }
                            }
                        };
                        await newFlagPop.RunAsync(FlagNewBox, ct);
                    });
                }, ct));
            }

            await Task.WhenAll(tasks);

            if (showArc)
            {
                var arcSw = System.Diagnostics.Stopwatch.StartNew();
                const double arcMs = 900.0;
                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    var t = Math.Min(1.0, arcSw.Elapsed.TotalMilliseconds / arcMs);
                    var eased = t < 0.5 ? 2.0 * t * t : 1.0 - Math.Pow(-2.0 * t + 2.0, 2) / 2.0;
                    FlagOverlayMap.ArcProgress = eased;
                    if (t >= 1.0) break;
                    await Task.Delay(16, ct);
                }
                FlagOverlayMap.ArcProgress = 1.0;
            }

            var pulseSw = System.Diagnostics.Stopwatch.StartNew();
            const double pulseMs = 700.0;
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                var t = Math.Min(1.0, pulseSw.Elapsed.TotalMilliseconds / pulseMs);
                FlagOverlayMap.PinPulse = t;
                if (t >= 1.0) break;
                await Task.Delay(16, ct);
            }
            FlagOverlayMap.PinPulse = 1.0;

            if (_vm.IsUnsupportedRegion)
                await PlayShakeAsync(FlagOverlayShakeHost, ct);

            await Task.Delay(holdMs, ct);

            var bgFadeOut = new Animation
            {
                Duration = TimeSpan.FromMilliseconds(300),
                FillMode = FillMode.Forward,
                Children =
                {
                    new KeyFrame { Cue = new Cue(0), Setters = { new Setter(OpacityProperty, 1.0) } },
                    new KeyFrame { Cue = new Cue(1), Setters = { new Setter(OpacityProperty, 0.0) } }
                }
            };
            await bgFadeOut.RunAsync(FlagOverlay, ct);
        }
        catch
        {
            // 取消时直接隐藏
        }
        finally
        {
            FlagOverlay.IsVisible = false;
            FlagOverlay.Opacity = 0;
        }
    }

    private async Task AnimateHistoryRowsAsync()
    {
        try
        {
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Loaded);
            var max = Math.Min(15, _vm.HistoryRows.Count);
            var targets = new List<(Control Row, HistoryRowViewModel Vm)>();
            for (var i = 0; i < max; i++)
            {
                var container = HistoryList.ContainerFromIndex(i);
                if (container is null) continue;
                container.Opacity = 0;
                container.RenderTransform = new TranslateTransform(-18, 0);
                targets.Add((container, _vm.HistoryRows[i]));
            }

            var tasks = new List<Task>();
            foreach (var (row, vm) in targets)
            {
                var anim = new Animation
                {
                    Duration = TimeSpan.FromMilliseconds(280),
                    Easing = new CubicEaseOut(),
                    FillMode = FillMode.Forward,
                    Children =
                    {
                        new KeyFrame { Cue = new Cue(0), Setters = { new Setter(OpacityProperty, 0.0), new Setter(TranslateTransform.XProperty, -18.0) } },
                        new KeyFrame { Cue = new Cue(1), Setters = { new Setter(OpacityProperty, 1.0), new Setter(TranslateTransform.XProperty, 0.0) } }
                    }
                };
                tasks.Add(anim.RunAsync(row, CancellationToken.None));

                if (vm.IsCountryChange)
                {
                    var captured = row;
                    tasks.Add(Task.Run(async () =>
                    {
                        await Task.Delay(150);
                        await Dispatcher.UIThread.InvokeAsync(async () =>
                        {
                            var flagBorder = captured.GetVisualDescendants()
                                .OfType<Border>()
                                .FirstOrDefault(b => b.Classes.Contains("history-flag"));
                            if (flagBorder is null) return;
                            flagBorder.RenderTransform = new ScaleTransform(1.0, 1.0);
                            var flash = new Animation
                            {
                                Duration = TimeSpan.FromMilliseconds(360),
                                FillMode = FillMode.Forward,
                                Children =
                                {
                                    new KeyFrame { Cue = new Cue(0.0), Setters = { new Setter(ScaleTransform.ScaleXProperty, 1.0), new Setter(ScaleTransform.ScaleYProperty, 1.0) } },
                                    new KeyFrame { Cue = new Cue(0.5), Setters = { new Setter(ScaleTransform.ScaleXProperty, 1.4), new Setter(ScaleTransform.ScaleYProperty, 1.4) } },
                                    new KeyFrame { Cue = new Cue(1.0), Setters = { new Setter(ScaleTransform.ScaleXProperty, 1.0), new Setter(ScaleTransform.ScaleYProperty, 1.0) } }
                                }
                            };
                            await flash.RunAsync(flagBorder, CancellationToken.None);
                            flagBorder.RenderTransform = new ScaleTransform(1.0, 1.0);
                        });
                    }));
                }

                await Task.Delay(45);
            }

            await Task.WhenAll(tasks);
            foreach (var (row, _) in targets)
            {
                row.Opacity = 1.0;
                row.RenderTransform = null;
            }
        }
        catch
        {
            // 忽略切页动画异常
        }
    }

    private async Task AnimatePassportStampsAsync()
    {
        try
        {
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Loaded);
            var max = Math.Min(24, _vm.PassportStamps.Count);
            var targets = new List<Control>();
            for (var i = 0; i < max; i++)
            {
                var container = PassportList.ContainerFromIndex(i);
                if (container is null) continue;
                container.RenderTransformOrigin = RelativePoint.Center;
                container.Opacity = 0;
                container.RenderTransform = new ScaleTransform(1.6, 1.6);
                targets.Add(container);
            }

            var tasks = new List<Task>();
            foreach (var stamp in targets)
            {
                var anim = new Animation
                {
                    Duration = TimeSpan.FromMilliseconds(260),
                    Easing = new CubicEaseIn(),
                    FillMode = FillMode.Forward,
                    Children =
                    {
                        new KeyFrame { Cue = new Cue(0), Setters = { new Setter(ScaleTransform.ScaleXProperty, 1.6), new Setter(ScaleTransform.ScaleYProperty, 1.6), new Setter(OpacityProperty, 0.0) } },
                        new KeyFrame { Cue = new Cue(1), Setters = { new Setter(ScaleTransform.ScaleXProperty, 1.0), new Setter(ScaleTransform.ScaleYProperty, 1.0), new Setter(OpacityProperty, 1.0) } }
                    }
                };
                tasks.Add(anim.RunAsync(stamp, CancellationToken.None));
                await Task.Delay(60);
            }

            await Task.WhenAll(tasks);
            foreach (var stamp in targets)
            {
                stamp.Opacity = 1.0;
                stamp.RenderTransform = null;
            }
        }
        catch
        {
            // 忽略切页动画异常
        }
    }

    private async Task PlayCompletionEffectAsync(Overall overall, CancellationToken ct)
    {
        try
        {
            HeroPulseRing.RenderTransform = new ScaleTransform(1.0, 1.0);
            var pulse = new Animation
            {
                Duration = TimeSpan.FromMilliseconds(700),
                IterationCount = new IterationCount(2),
                Easing = new CubicEaseOut(),
                FillMode = FillMode.Forward,
                Children =
                {
                    new KeyFrame { Cue = new Cue(0), Setters = { new Setter(ScaleTransform.ScaleXProperty, 1.0), new Setter(ScaleTransform.ScaleYProperty, 1.0), new Setter(OpacityProperty, 0.55) } },
                    new KeyFrame { Cue = new Cue(1), Setters = { new Setter(ScaleTransform.ScaleXProperty, 1.35), new Setter(ScaleTransform.ScaleYProperty, 1.35), new Setter(OpacityProperty, 0.0) } }
                }
            };
            var pulseTask = pulse.RunAsync(HeroPulseRing, ct);

            if (overall == Overall.Red)
                await Task.WhenAll(pulseTask, PlayShakeAsync(OverallBanner, ct));
            else
                await pulseTask;
        }
        catch
        {
            // 忽略取消
        }
        finally
        {
            HeroPulseRing.Opacity = 0;
            OverallBanner.RenderTransform = new TranslateTransform(0, 0);
        }
    }

    private static async Task PlayShakeAsync(Control target, CancellationToken ct)
    {
        target.RenderTransform = new TranslateTransform(0, 0);
        var shake = new Animation
        {
            Duration = TimeSpan.FromMilliseconds(400),
            FillMode = FillMode.Forward,
            Children =
            {
                new KeyFrame { Cue = new Cue(0.0), Setters = { new Setter(TranslateTransform.XProperty, 0.0) } },
                new KeyFrame { Cue = new Cue(0.2), Setters = { new Setter(TranslateTransform.XProperty, -10.0) } },
                new KeyFrame { Cue = new Cue(0.4), Setters = { new Setter(TranslateTransform.XProperty, 10.0) } },
                new KeyFrame { Cue = new Cue(0.6), Setters = { new Setter(TranslateTransform.XProperty, -6.0) } },
                new KeyFrame { Cue = new Cue(0.8), Setters = { new Setter(TranslateTransform.XProperty, 6.0) } },
                new KeyFrame { Cue = new Cue(1.0), Setters = { new Setter(TranslateTransform.XProperty, 0.0) } }
            }
        };
        await shake.RunAsync(target, ct);
        target.RenderTransform = new TranslateTransform(0, 0);
    }

    private void StartCountdown(int sec)
    {
        var targetDisplay = _target == LaunchTarget.Code ? "Claude Code" : "Claude 桌面版";
        _countdownLeft = sec;
        _vm.IsCountdownVisible = true;
        _vm.CountdownText = $"将在 {_countdownLeft} 秒后自动启动 {targetDisplay}...";

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += async (_, _) =>
        {
            _countdownLeft--;
            if (_countdownLeft <= 0)
            {
                StopCountdown();
                await LaunchAsync();
            }
            else
            {
                _vm.CountdownText = $"将在 {_countdownLeft} 秒后自动启动 {targetDisplay}...";
            }
        };
        _countdownTimer = timer;
        timer.Start();
    }

    private async Task LaunchAsync()
    {
        StopCountdown();

        var activeTarget = _target;
        var targetStr = activeTarget == LaunchTarget.Code ? "code" : "desktop";
        var targetDisplay = activeTarget == LaunchTarget.Code ? "Claude Code" : "Claude 桌面版";
        var workDir = string.IsNullOrWhiteSpace(_vm.WorkDir)
            ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            : _vm.WorkDir.Trim();
        StateStore.SaveMerge(_paths, workDir: workDir, launchTarget: targetStr);

        if (_overall == Overall.Yellow)
        {
            var warns = _vm.Items
                .Where(r => r.IsUnignoredWarn && r.Result is not null)
                .Select(r => $"• {r.Title}: {r.Summary}");
            var msg = $"检测到以下风险提示：\r\n\r\n{string.Join("\r\n", warns)}\r\n\r\n是否仍要启动 {targetDisplay}？";
            var choice = await MessageDialog.ShowAsync(
                this, "存在风险提示", msg, "仍要启动", cancelText: "取消", defaultCancel: true, kind: DialogKind.Warning);
            if (choice != DialogChoice.Primary) return;
        }
        else if (_overall == Overall.Red)
        {
            var bads = _vm.Items
                .Where(r => r.Result is not null && (r.IsFail || r.IsUnignoredWarn))
                .Select(r => $"• [{r.Result!.Status}] {r.Title}: {r.Summary}");
            var msg = $"检测到高风险项：\r\n\r\n{string.Join("\r\n", bads)}\r\n\r\n继续使用可能导致账号受限或封禁，确定仍要启动 {targetDisplay} 吗？";
            var choice = await MessageDialog.ShowAsync(
                this, "高风险警告 — 二次确认", msg, "确定启动", cancelText: "取消", defaultCancel: true, kind: DialogKind.Danger);
            if (choice != DialogChoice.Primary) return;
        }

        var restartDesktop = false;
        if (activeTarget == LaunchTarget.Desktop && _platform.IsClaudeDesktopRunning())
        {
            var runMsg = "Claude 桌面版已在运行。\r\n是 = 重启以应用当前网络环境\r\n否 = 仅切换到已打开的窗口";
            var runChoice = await MessageDialog.ShowAsync(
                this, "桌面版已在运行", runMsg,
                primaryText: "是（重启）", secondaryText: "否（切换窗口）", cancelText: "取消", kind: DialogKind.Question);
            if (runChoice == DialogChoice.Cancel) return;
            if (runChoice == DialogChoice.Primary) restartDesktop = true;
        }

        var proxyInfo = _lastProxyInfo ?? _runner.GetProxyInfo(_cfg, activeTarget);
        var launchRes = await Task.Run(() =>
            NetPreflight.Core.Launcher.LaunchTarget(_platform, _cfg, activeTarget, workDir, proxyInfo, restartDesktop));

        if (launchRes.Ok)
            _vm.CountdownText = launchRes.Message;
        else
            await MessageDialog.ShowAsync(this, "启动提示", launchRes.Message, "确定", kind: DialogKind.Info);
    }
}
