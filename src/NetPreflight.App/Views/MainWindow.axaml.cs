using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using NetPreflight.App.ViewModels;
using NetPreflight.Core;
using NetPreflight.Core.Models;
using NetPreflight.Core.Platform;
using NetPreflight.Core.Storage;

namespace NetPreflight.App.Views;

public partial class MainWindow : Window
{
    public static bool SkipAutoStartForTests { get; set; }

    private readonly MainWindowViewModel _vm;
    private readonly IPlatform _platform;
    private readonly AppPaths _paths;
    private readonly PreflightRunner _runner;
    private readonly bool _skipAutoStart;

    private AppConfig _cfg;
    private LaunchTarget _target;
    private Overall _overall = Overall.Green;
    private ProxyInfo? _lastProxyInfo;
    private bool _initializing = true;
    private bool _autoCancelled;
    private CancellationTokenSource? _checkCts;
    private DispatcherTimer? _countdownTimer;
    private int _countdownLeft;

    public MainWindow() : this(SkipAutoStartForTests)
    {
    }

    public MainWindow(bool skipAutoStart)
    {
        InitializeComponent();

        _skipAutoStart = skipAutoStart;
        _vm = new MainWindowViewModel();
        DataContext = _vm;

        _platform = PlatformFactory.CreateDefault();
        _paths = new AppPaths(_platform);
        _runner = new PreflightRunner(_platform, _paths);
        _cfg = ConfigStore.Load(_paths);
        var state = StateStore.Load(_paths);

        _target = ResolveInitialTarget(_cfg, state);
        _vm.WorkDir = ResolveInitialWorkDir(_cfg, state);
        _vm.SyncTarget(_target);
        TargetBox.SelectedIndex = _target == LaunchTarget.Code ? 1 : 0;
        _initializing = false;

        WireEvents();
    }

    private void WireEvents()
    {
        TargetBox.SelectionChanged += async (_, _) =>
        {
            if (_initializing) return;
            if (TargetBox.SelectedItem is ComboBoxItem item && item.Tag is string tagStr)
            {
                var next = string.Equals(tagStr, "code", StringComparison.OrdinalIgnoreCase)
                    ? LaunchTarget.Code
                    : LaunchTarget.Desktop;
                if (next != _target)
                {
                    _target = next;
                    StateStore.SaveMerge(_paths, launchTarget: tagStr);
                    _vm.SyncTarget(_target);
                    if (!_skipAutoStart)
                        await StartChecksAsync();
                }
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
            var report = Report.Format(_vm.Results, _overall);
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard is not null)
            {
                await clipboard.SetTextAsync(report);
                _vm.CountdownText = "已复制报告到剪贴板";
            }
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

        Opened += async (_, _) =>
        {
            if (!_skipAutoStart)
                await StartChecksAsync();
        };

        Closing += (_, _) =>
        {
            CancelChecks();
            StopCountdown();
            var targetStr = _target == LaunchTarget.Code ? "code" : "desktop";
            StateStore.SaveMerge(_paths, workDir: _vm.WorkDir?.Trim(), launchTarget: targetStr);
        };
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

        var cts = new CancellationTokenSource();
        _checkCts = cts;
        _autoCancelled = false;

        _vm.Results.Clear();
        _vm.DetailText = "正在执行环境自检，请稍候…";
        _vm.IsBusy = true;
        _vm.SetRunningBanner();

        var targetSnapshot = _target;
        var cfgSnapshot = _cfg;

        try
        {
            _lastProxyInfo = _runner.GetProxyInfo(cfgSnapshot, targetSnapshot);
            var list = await Task.Run(() => _runner.RunAsync(
                cfgSnapshot,
                targetSnapshot,
                res => Dispatcher.UIThread.Post(() =>
                {
                    if (cts.IsCancellationRequested) return;
                    _vm.Results.Add(res);
                    if (_vm.Results.Count == 1)
                        _vm.SelectedResult = res;
                }),
                cts.Token), cts.Token);

            if (cts.IsCancellationRequested) return;

            _overall = Verdicts.GetOverall(list);
            _vm.SetOverallBanner(_overall);
            _vm.IsBusy = false;

            if (_overall == Overall.Green && (cfgSnapshot.AutoLaunchOnPass ?? true) && !_autoCancelled)
            {
                var sec = cfgSnapshot.AutoLaunchCountdownSec ?? 3;
                if (sec <= 0)
                {
                    await LaunchAsync();
                }
                else
                {
                    StartCountdown(sec);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // 切换目标或重新检测时忽略取消
        }
        catch (Exception ex)
        {
            if (cts.IsCancellationRequested) return;
            var errRes = CheckResult.Create("fatal", "检测异常", CheckStatus.Fail,
                $"后台检测发生异常：{ex.Message}", ex.ToString());
            _vm.Results.Add(errRes);
            _overall = Overall.Red;
            _vm.SetOverallBanner(_overall);
            _vm.IsBusy = false;
        }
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
            var warns = _vm.Results
                .Where(r => r.Status == CheckStatus.Warn)
                .Select(r => $"• {r.Name}: {r.Summary}");
            var msg = $"检测到以下风险提示：\r\n\r\n{string.Join("\r\n", warns)}\r\n\r\n是否仍要启动 {targetDisplay}？";
            var choice = await MessageDialog.ShowAsync(
                this, "存在风险提示", msg, "仍要启动", cancelText: "取消", defaultCancel: true);
            if (choice != DialogChoice.Primary) return;
        }
        else if (_overall == Overall.Red)
        {
            var bads = _vm.Results
                .Where(r => r.Status is CheckStatus.Fail or CheckStatus.Warn)
                .Select(r => $"• [{r.Status}] {r.Name}: {r.Summary}");
            var msg = $"检测到高风险项：\r\n\r\n{string.Join("\r\n", bads)}\r\n\r\n继续使用可能导致账号受限或封禁，确定仍要启动 {targetDisplay} 吗？";
            var choice = await MessageDialog.ShowAsync(
                this, "高风险警告 — 二次确认", msg, "确定启动", cancelText: "取消", defaultCancel: true);
            if (choice != DialogChoice.Primary) return;
        }

        var restartDesktop = false;
        if (activeTarget == LaunchTarget.Desktop && _platform.IsClaudeDesktopRunning())
        {
            var runMsg = "Claude 桌面版已在运行。\r\n是 = 重启以应用当前网络环境\r\n否 = 仅切换到已打开的窗口";
            var runChoice = await MessageDialog.ShowAsync(
                this, "桌面版已在运行", runMsg,
                primaryText: "是（重启）", secondaryText: "否（切换窗口）", cancelText: "取消");
            if (runChoice == DialogChoice.Cancel) return;
            if (runChoice == DialogChoice.Primary) restartDesktop = true;
        }

        var proxyInfo = _lastProxyInfo ?? _runner.GetProxyInfo(_cfg, activeTarget);
        var launchRes = await Task.Run(() =>
            NetPreflight.Core.Launcher.LaunchTarget(_platform, _cfg, activeTarget, workDir, proxyInfo, restartDesktop));

        if (launchRes.Ok)
            _vm.CountdownText = launchRes.Message;
        else
            await MessageDialog.ShowAsync(this, "启动提示", launchRes.Message, "确定");
    }
}
