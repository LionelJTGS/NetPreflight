using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using Material.Icons;
using NetPreflight.App.Services;
using NetPreflight.Core;
using NetPreflight.Core.Models;
using NetPreflight.Core.Storage;

namespace NetPreflight.App.ViewModels;

public partial class MainWindowViewModel : ObservableObject
{
    private Action<string>? _copyItemHandler;
    private Action<string, bool>? _ignoreToggleHandler;
    private Action<AdviceAction>? _adviceActionHandler;

    public ObservableCollection<CheckItemViewModel> Items { get; } = [];
    public ObservableCollection<CheckItemViewModel> LeftItems { get; } = [];
    public ObservableCollection<CheckItemViewModel> RightItems { get; } = [];
    public ObservableCollection<HistoryRowViewModel> HistoryRows { get; } = [];
    public ObservableCollection<PassportStampViewModel> PassportStamps { get; } = [];

    [ObservableProperty]
    private string _overallText = "正在检测…";

    [ObservableProperty]
    private string _overallSubtitle = "正在全面体检网络出口与环境风险…";

    [ObservableProperty]
    private MaterialIconKind _overallIconKind = MaterialIconKind.Loading;

    [ObservableProperty]
    private string _overallState = "Running";

    [ObservableProperty]
    private string _gradeText = "";

    [ObservableProperty]
    private bool _hasGrade;

    public string GradeLabel => $"评级 {GradeText}";

    [ObservableProperty]
    private string _passportSummaryText = "暂无入境记录，完成一次检测后自动盖章";

    [ObservableProperty]
    private bool _isPassportEmpty = true;

    [ObservableProperty]
    private int _score;

    [ObservableProperty]
    private double _scoreSweep = 90;

    [ObservableProperty]
    private string _scoreText = "…";

    [ObservableProperty]
    private string _scoreDeltaText = "";

    [ObservableProperty]
    private bool _hasScoreDelta;

    [ObservableProperty]
    private bool _isScoreDeltaUp;

    [ObservableProperty]
    private bool _isScoreDeltaDown;

    [ObservableProperty]
    private string _countdownText = "";

    [ObservableProperty]
    private int _completedCount;

    [ObservableProperty]
    private int _totalCount = 10;

    [ObservableProperty]
    private double _progressValue;

    [ObservableProperty]
    private string _progressText = "正在检测 0/10";

    [ObservableProperty]
    private bool _isScanning;

    [ObservableProperty]
    private int _passCount;

    [ObservableProperty]
    private int _warnCount;

    [ObservableProperty]
    private int _ignoredCount;

    [ObservableProperty]
    private int _failCount;

    [ObservableProperty]
    private int _skipCount;

    [ObservableProperty]
    private string _exitIp = "—";

    [ObservableProperty]
    private string _exitCountryCode = "";

    [ObservableProperty]
    private string _exitCountryName = "";

    [ObservableProperty]
    private string _exitCity = "";

    [ObservableProperty]
    private string _exitLocation = "—";

    [ObservableProperty]
    private string _exitIsp = "—";

    [ObservableProperty]
    private Bitmap? _exitFlag;

    [ObservableProperty]
    private bool _hasExitFlag;

    [ObservableProperty]
    private Bitmap? _previousFlag;

    [ObservableProperty]
    private bool _isCountryChanged;

    [ObservableProperty]
    private string _countryChangeText = "";

    [ObservableProperty]
    private bool _shouldShowFlagOverlay;

    [ObservableProperty]
    private bool _isUnsupportedRegion;

    [ObservableProperty]
    private bool _isOverlayVisible;

    [ObservableProperty]
    private string _overlayTitle = "";

    [ObservableProperty]
    private string _overlaySubtitle = "";

    [ObservableProperty]
    private bool _enableAnimations = true;

    [ObservableProperty]
    private string _workDir = "";

    [ObservableProperty]
    private bool _isCodeTarget;

    [ObservableProperty]
    private string _launchButtonText = "启动 Claude 桌面版";

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private bool _isCountdownVisible;

    [ObservableProperty]
    private string _historyStatsText = "暂无历史记录";

    [ObservableProperty]
    private bool _isHistoryEmpty = true;

    [ObservableProperty]
    private bool _isMonitorEnabled = true;

    [ObservableProperty]
    private int _monitorIntervalMin = 5;

    [ObservableProperty]
    private string _monitorLastProbeText = "尚未探测";

    [ObservableProperty]
    private string _monitorStatusText = "监测待命中";

    public string PreviousIp { get; private set; } = "";
    public string PreviousCountry { get; private set; } = "";
    public int? PreviousScore { get; private set; }
    public IReadOnlyList<string> UnsupportedCountries { get; set; } = AppConfig.DefaultUnsupportedCountries;
    public List<string> IgnoredCheckIds { get; private set; } = [];

    public bool IsOverallRunning => OverallState == "Running";
    public bool IsOverallGreen => OverallState == "Green";
    public bool IsOverallYellow => OverallState == "Yellow";
    public bool IsOverallRed => OverallState == "Red";
    public bool CanLaunchOrRecheck => !IsBusy;

    public string MonitorPillText => IsMonitorEnabled
        ? $"后台监测中 ({MonitorIntervalMin}分钟)"
        : "后台监测已暂停";

    public string MonitorPillTooltip => IsMonitorEnabled
        ? $"{MonitorStatusText} · 上次：{MonitorLastProbeText}（点击暂停或恢复）"
        : "后台监测已暂停，点击重新开启";

    public MainWindowViewModel() : this(null)
    {
    }

    public MainWindowViewModel(Action<string>? copyItemHandler)
    {
        _copyItemHandler = copyItemHandler;
        InitializeFixedItems();
    }

    public void SetCopyItemHandler(Action<string> handler)
    {
        _copyItemHandler = handler;
    }

    public void SetActionHandlers(Action<string, bool> ignoreToggleHandler, Action<AdviceAction> adviceActionHandler)
    {
        _ignoreToggleHandler = ignoreToggleHandler;
        _adviceActionHandler = adviceActionHandler;
    }

    private void InitializeFixedItems()
    {
        (string Id, string Title, MaterialIconKind Icon)[] defs =
        [
            ("proxy", "代理配置", MaterialIconKind.LanConnect),
            ("ip", "出口 IP", MaterialIconKind.Web),
            ("region", "地区支持", MaterialIconKind.MapMarkerRadius),
            ("iptype", "IP 类型", MaterialIconKind.ServerNetwork),
            ("risk", "IP 风险评分", MaterialIconKind.Speedometer),
            ("locale", "时区与语言", MaterialIconKind.ClockTimeFourOutline),
            ("dns", "DNS 泄漏", MaterialIconKind.Dns),
            ("history", "IP 变更历史", MaterialIconKind.History),
            ("conn", "服务连通性", MaterialIconKind.AccessPointNetwork),
            ("webrtc", "WebRTC/UDP 泄漏", MaterialIconKind.Webcam)
        ];

        for (var i = 0; i < defs.Length; i++)
        {
            var (id, title, icon) = defs[i];
            var vm = new CheckItemViewModel(
                id,
                title,
                icon,
                txt => _copyItemHandler?.Invoke(txt),
                (itemId, ignored) => _ignoreToggleHandler?.Invoke(itemId, ignored),
                action => _adviceActionHandler?.Invoke(action));
            Items.Add(vm);
            if (i % 2 == 0)
                LeftItems.Add(vm);
            else
                RightItems.Add(vm);
        }
        TotalCount = Items.Count;
    }

    partial void OnOverallStateChanged(string value)
    {
        OnPropertyChanged(nameof(IsOverallRunning));
        OnPropertyChanged(nameof(IsOverallGreen));
        OnPropertyChanged(nameof(IsOverallYellow));
        OnPropertyChanged(nameof(IsOverallRed));
    }

    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(CanLaunchOrRecheck));
    }

    partial void OnEnableAnimationsChanged(bool value)
    {
        foreach (var item in Items)
            item.EnableAnimations = value;
    }

    partial void OnIsMonitorEnabledChanged(bool value)
    {
        OnPropertyChanged(nameof(MonitorPillText));
        OnPropertyChanged(nameof(MonitorPillTooltip));
    }

    partial void OnMonitorIntervalMinChanged(int value)
    {
        OnPropertyChanged(nameof(MonitorPillText));
        OnPropertyChanged(nameof(MonitorPillTooltip));
    }

    partial void OnMonitorLastProbeTextChanged(string value) => OnPropertyChanged(nameof(MonitorPillTooltip));
    partial void OnMonitorStatusTextChanged(string value) => OnPropertyChanged(nameof(MonitorPillTooltip));
    partial void OnGradeTextChanged(string value) => OnPropertyChanged(nameof(GradeLabel));

    public void ResetForRun(
        string previousIp = "",
        string previousCountry = "",
        IReadOnlyList<string>? unsupportedCountries = null,
        bool enableAnimations = true,
        IReadOnlyCollection<string>? ignoredChecks = null,
        int? previousScore = null)
    {
        PreviousIp = previousIp?.Trim() ?? "";
        PreviousCountry = previousCountry?.Trim().ToUpperInvariant() ?? "";
        PreviousScore = previousScore;
        if (unsupportedCountries is not null)
            UnsupportedCountries = unsupportedCountries;
        IgnoredCheckIds = ignoredChecks is { Count: > 0 }
            ? ignoredChecks.Distinct(StringComparer.OrdinalIgnoreCase).ToList()
            : [];
        EnableAnimations = enableAnimations;

        foreach (var item in Items)
        {
            item.Result = null;
            item.IsExpanded = false;
            item.EnableAnimations = enableAnimations;
            item.IsIgnored = IgnoredCheckIds.Contains(item.Id, StringComparer.OrdinalIgnoreCase);
            item.State = CheckItemState.Running;
        }

        CompletedCount = 0;
        ProgressValue = 0;
        ProgressText = $"正在检测 0/{TotalCount}";
        IsScanning = true;
        IsBusy = true;

        PassCount = 0;
        WarnCount = 0;
        IgnoredCount = 0;
        FailCount = 0;
        SkipCount = 0;

        OverallState = "Running";
        OverallText = "正在检测…";
        OverallSubtitle = "正在并发体检网络出口与环境风险…";
        OverallIconKind = MaterialIconKind.Loading;
        GradeText = "";
        HasGrade = false;

        Score = 0;
        ScoreSweep = 90;
        ScoreText = "…";
        ScoreDeltaText = "";
        HasScoreDelta = false;
        IsScoreDeltaUp = false;
        IsScoreDeltaDown = false;

        ExitIp = "—";
        ExitCountryCode = "";
        ExitCountryName = "";
        ExitCity = "";
        ExitLocation = "—";
        ExitIsp = "—";
        ExitFlag = null;
        HasExitFlag = false;
        PreviousFlag = null;
        IsCountryChanged = false;
        CountryChangeText = "";
        ShouldShowFlagOverlay = false;
        IsUnsupportedRegion = false;
        IsOverlayVisible = false;
        OverlayTitle = "";
        OverlaySubtitle = "";
    }

    public void ApplyResult(
        CheckResult r,
        Func<string, string>? countryNameResolver = null,
        Func<string, Bitmap?>? flagResolver = null)
    {
        if (string.Equals(r.Id, "fatal", StringComparison.OrdinalIgnoreCase))
        {
            IsScanning = false;
            IsBusy = false;
            OverallState = "Red";
            OverallText = "✖ 检测异常";
            OverallSubtitle = r.Summary;
            OverallIconKind = MaterialIconKind.CloseCircle;
            Score = 0;
            ScoreSweep = 0;
            ScoreText = "0";
            return;
        }

        var item = Items.FirstOrDefault(x => string.Equals(x.Id, r.Id, StringComparison.OrdinalIgnoreCase));
        if (item is not null)
        {
            item.Result = r;
            item.IsIgnored = r.Status == CheckStatus.Warn &&
                             IgnoredCheckIds.Contains(r.Id, StringComparer.OrdinalIgnoreCase);
            item.State = CheckItemState.Done;
        }

        UpdateCounters();

        if (string.Equals(r.Id, "ip", StringComparison.OrdinalIgnoreCase) && r.Meta is not null)
        {
            ApplyExitIpMeta(r.Meta, countryNameResolver, flagResolver);
        }
    }

    private void UpdateCounters()
    {
        CompletedCount = Items.Count(x => x.IsDone);
        ProgressValue = TotalCount > 0 ? CompletedCount * 100.0 / TotalCount : 100.0;
        ProgressText = IsScanning
            ? $"正在检测 {CompletedCount}/{TotalCount}"
            : $"已完成 {CompletedCount}/{TotalCount}";

        PassCount = Items.Count(x => x.IsPass);
        WarnCount = Items.Count(x => x.IsUnignoredWarn);
        IgnoredCount = Items.Count(x => x.IsEffectiveIgnored);
        FailCount = Items.Count(x => x.IsFail);
        SkipCount = Items.Count(x => x.IsSkip);
    }

    private void ApplyExitIpMeta(
        IReadOnlyDictionary<string, string> meta,
        Func<string, string>? countryNameResolver,
        Func<string, Bitmap?>? flagResolver)
    {
        meta.TryGetValue("ip", out var ip);
        meta.TryGetValue("countryCode", out var ccRaw);
        meta.TryGetValue("country", out var countryFallback);
        meta.TryGetValue("city", out var city);
        meta.TryGetValue("isp", out var isp);

        var cc = (ccRaw ?? "").Trim().ToUpperInvariant();
        var resolveName = countryNameResolver ?? FlagService.GetCountryName;
        var resolveFlag = flagResolver ?? FlagService.GetFlag;

        var countryName = !string.IsNullOrEmpty(cc) ? resolveName(cc) : (countryFallback ?? "");
        if (string.IsNullOrWhiteSpace(countryName))
            countryName = !string.IsNullOrWhiteSpace(countryFallback) ? countryFallback : cc;

        ExitIp = string.IsNullOrWhiteSpace(ip) ? "—" : ip.Trim();
        ExitCountryCode = cc;
        ExitCountryName = countryName;
        ExitCity = city?.Trim() ?? "";

        var locParts = new[] { countryName, ExitCity }.Where(x => !string.IsNullOrWhiteSpace(x));
        ExitLocation = locParts.Any() ? string.Join(" · ", locParts) : "—";
        ExitIsp = string.IsNullOrWhiteSpace(isp) ? "—" : isp.Trim();

        ExitFlag = !string.IsNullOrEmpty(cc) ? resolveFlag(cc) : null;
        HasExitFlag = ExitFlag is not null || !string.IsNullOrEmpty(cc);

        IsUnsupportedRegion = !string.IsNullOrEmpty(cc) &&
            UnsupportedCountries.Any(u => string.Equals(u?.Trim(), cc, StringComparison.OrdinalIgnoreCase));

        IsCountryChanged = !string.IsNullOrWhiteSpace(PreviousCountry) &&
            !string.IsNullOrEmpty(cc) &&
            !string.Equals(PreviousCountry.Trim(), cc, StringComparison.OrdinalIgnoreCase);

        if (IsCountryChanged)
        {
            var prevName = resolveName(PreviousCountry);
            if (string.IsNullOrWhiteSpace(prevName)) prevName = PreviousCountry;
            PreviousFlag = resolveFlag(PreviousCountry);
            CountryChangeText = $"{prevName} → {countryName}";
        }
        else
        {
            PreviousFlag = null;
            CountryChangeText = "";
        }

        var sameIp = !string.IsNullOrWhiteSpace(PreviousIp) &&
            !string.IsNullOrWhiteSpace(ip) &&
            string.Equals(PreviousIp.Trim(), ip.Trim(), StringComparison.OrdinalIgnoreCase);

        ShouldShowFlagOverlay = !string.IsNullOrEmpty(cc);

        OverlayTitle = IsCountryChanged
            ? $"出口国家已变更：{CountryChangeText}"
            : $"已连接到 {ExitLocation}";

        OverlaySubtitle = IsUnsupportedRegion
            ? $"出口 IP：{ExitIp} · 该地区不在支持列表中"
            : sameIp && !IsCountryChanged
                ? $"出口 IP：{ExitIp}（与上次相同）"
                : $"出口 IP：{ExitIp}";
    }

    public void ConfigureDemoOverlay(string countryCode, string? prevCountryCode = null)
    {
        var prevCc = prevCountryCode?.Trim().ToUpperInvariant() ?? "";
        ResetForRun(previousIp: "0.0.0.0", previousCountry: prevCc, enableAnimations: true);
        IsScanning = false;
        IsBusy = false;

        var cc = countryCode.Trim().ToUpperInvariant();
        var meta = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["ip"] = "162.218.65.161",
            ["countryCode"] = cc,
            ["country"] = FlagService.GetCountryName(cc),
            ["city"] = cc == "US" ? "Los Angeles" : "Demo City",
            ["isp"] = "Comcast Cable Communications, LLC"
        };
        var demoIpResult = CheckResult.Create("ip", "出口 IP", CheckStatus.Pass, "162.218.65.161 · 示例节点");
        ApplyResult(demoIpResult with { Meta = meta });
        FinishRun(IsUnsupportedRegion ? Overall.Red : (IsCountryChanged ? Overall.Yellow : Overall.Green), previousScore: 88);
    }

    public void ConfigureDemoScore(int score, int previousScore)
    {
        ResetForRun(enableAnimations: true, previousScore: previousScore);
        IsScanning = false;
        IsBusy = false;
        score = Math.Clamp(score, 0, 100);
        Score = score;
        ScoreText = score.ToString();
        ScoreSweep = score >= 100 ? 359.9 : score * 3.6;
        GradeText = Verdicts.GradeFor(score);
        HasGrade = true;
        SetScoreDelta(score, previousScore);
        if (score >= 90)
        {
            OverallState = "Green";
            OverallText = "环境良好";
            OverallIconKind = MaterialIconKind.CheckCircle;
        }
        else if (score >= 60)
        {
            OverallState = "Yellow";
            OverallText = "存在风险";
            OverallIconKind = MaterialIconKind.AlertCircle;
        }
        else
        {
            OverallState = "Red";
            OverallText = "高风险";
            OverallIconKind = MaterialIconKind.CloseCircle;
        }
        OverallSubtitle = "演示：健康分特效";
    }

    public void FinishRun(Overall overall, int? previousScore = null)
    {
        if (previousScore.HasValue)
            PreviousScore = previousScore;

        IsScanning = false;
        IsBusy = false;
        ProgressValue = 100;
        UpdateCounters();
        ApplyOverallSummary(overall, PreviousScore);
    }

    public Overall RecomputeOverall(IReadOnlyCollection<string> ignoredChecks)
    {
        IgnoredCheckIds = ignoredChecks.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var item in Items)
        {
            if (item.IsDone)
            {
                item.IsIgnored = item.Result?.Status == CheckStatus.Warn &&
                                 IgnoredCheckIds.Contains(item.Id, StringComparer.OrdinalIgnoreCase);
            }
        }

        UpdateCounters();
        var doneResults = Items.Where(x => x.Result is not null).Select(x => x.Result!).ToList();
        var overall = Verdicts.GetOverall(doneResults, IgnoredCheckIds);
        ApplyOverallSummary(overall, PreviousScore);
        return overall;
    }

    private void ApplyOverallSummary(Overall overall, int? previousScore)
    {
        var doneResults = Items.Where(x => x.Result is not null).Select(x => x.Result!).ToList();
        var score = doneResults.Count > 0 ? Verdicts.ComputeScore(doneResults, IgnoredCheckIds) : 100;
        Score = score;
        ScoreSweep = score >= 100 ? 359.9 : Math.Clamp(score * 3.6, 0, 359.9);
        ScoreText = score.ToString();
        GradeText = Verdicts.GradeFor(score);
        HasGrade = true;
        SetScoreDelta(score, previousScore);

        var extraParts = new List<string>();
        if (IgnoredCount > 0) extraParts.Add($"已忽略 {IgnoredCount} 项");
        if (SkipCount > 0) extraParts.Add($"{SkipCount} 项已跳过");
        var extraSuffix = extraParts.Count > 0 ? $"（{string.Join("，", extraParts)}）" : "";

        switch (overall)
        {
            case Overall.Green:
                OverallState = "Green";
                OverallText = "环境良好";
                OverallSubtitle = extraParts.Count > 0
                    ? $"通过 {PassCount} 项{extraSuffix}，可以放心启动"
                    : "全部检测通过，可以放心启动";
                OverallIconKind = MaterialIconKind.CheckCircle;
                break;
            case Overall.Yellow:
                OverallState = "Yellow";
                OverallText = "存在风险";
                OverallSubtitle = $"{TotalCount} 项检测中 {WarnCount} 项需要注意{extraSuffix}";
                OverallIconKind = MaterialIconKind.AlertCircle;
                break;
            default:
                OverallState = "Red";
                OverallText = "高风险";
                OverallSubtitle = $"发现 {FailCount} 项高风险，建议先排查红色项" +
                                  (WarnCount > 0 ? $"（另有 {WarnCount} 项警告）" : "");
                OverallIconKind = MaterialIconKind.CloseCircle;
                break;
        }
    }

    private void SetScoreDelta(int score, int? previousScore)
    {
        if (previousScore.HasValue)
        {
            var delta = score - previousScore.Value;
            HasScoreDelta = true;
            IsScoreDeltaUp = delta > 0;
            IsScoreDeltaDown = delta < 0;
            ScoreDeltaText = delta switch
            {
                > 0 => $"较上次 +{delta}",
                < 0 => $"较上次 {delta}",
                _ => "与上次持平"
            };
        }
        else
        {
            HasScoreDelta = false;
            IsScoreDeltaUp = false;
            IsScoreDeltaDown = false;
            ScoreDeltaText = "";
        }
    }

    public void SyncTarget(LaunchTarget target)
    {
        IsCodeTarget = target == LaunchTarget.Code;
        LaunchButtonText = IsCodeTarget ? "启动 Claude Code" : "启动 Claude 桌面版";
    }

    public void LoadHistory(
        IReadOnlyList<HistoryEntry> entries,
        DateTimeOffset now,
        Func<string, string>? countryNameResolver = null,
        Func<string, Bitmap?>? flagResolver = null)
    {
        var stats = HistoryStats.Compute(entries, now);
        if (stats.Total == 0)
        {
            HistoryStatsText = "暂无记录，完成一次检测后会自动记录";
            IsHistoryEmpty = true;
            HistoryRows.Clear();
            return;
        }

        var lastChangeText = stats.LastChangeAt.HasValue
            ? $" · 最近一次变更 {FormatRelativeTime(stats.LastChangeAt.Value, now)}"
            : " · 出口 IP 一直稳定";
        HistoryStatsText = $"近 7 天：{stats.CountriesIn7d} 个国家/地区 · IP 变更 {stats.IpChangesIn7d} 次{lastChangeText}（共 {stats.Total} 条）";
        IsHistoryEmpty = false;

        var resolveName = countryNameResolver ?? FlagService.GetCountryName;
        var resolveFlag = flagResolver ?? FlagService.GetFlag;

        var chronological = entries
            .Where(e => !string.IsNullOrWhiteSpace(e.Ip))
            .OrderBy(e => DateTimeOffset.TryParse(e.Time, out var dt) ? dt : DateTimeOffset.MinValue)
            .ToList();

        var groups = HistoryStats.GroupConsecutive(chronological);

        var rowsChronological = new List<HistoryRowViewModel>(groups.Count);
        for (var i = 0; i < groups.Count; i++)
        {
            var g = groups[i];
            var isCountryChange = i > 0 &&
                !string.IsNullOrEmpty(g.Country) &&
                !string.IsNullOrEmpty(groups[i - 1].Country) &&
                !string.Equals(g.Country, groups[i - 1].Country, StringComparison.OrdinalIgnoreCase);

            var timeDisplay = g.LastTime != default
                ? g.LastTime.ToLocalTime().ToString("yyyy-MM-dd HH:mm")
                : g.LastTimeText;
            var rel = g.LastTime != default ? FormatRelativeTime(g.LastTime, now) : "";
            var rangeText = g.Count > 1
                ? $"首次 {FormatCompactTime(g.FirstTime, g.FirstTimeText)} → 最近 {FormatCompactTime(g.LastTime, g.LastTimeText)}"
                : timeDisplay;

            rowsChronological.Add(new HistoryRowViewModel
            {
                TimeDisplay = timeDisplay,
                RelativeTime = rel,
                RangeText = rangeText,
                Count = g.Count,
                Ip = g.Ip,
                CountryCode = g.Country,
                CountryName = !string.IsNullOrEmpty(g.Country) ? resolveName(g.Country) : "",
                Asn = g.Asn,
                IsCountryChange = isCountryChange,
                CountryFlag = !string.IsNullOrEmpty(g.Country) ? resolveFlag(g.Country) : null
            });
        }

        HistoryRows.Clear();
        for (var i = rowsChronological.Count - 1; i >= 0; i--)
        {
            var row = rowsChronological[i];
            HistoryRows.Add(new HistoryRowViewModel
            {
                TimeDisplay = row.TimeDisplay,
                RelativeTime = row.RelativeTime,
                RangeText = row.RangeText,
                Count = row.Count,
                Ip = row.Ip,
                CountryCode = row.CountryCode,
                CountryName = row.CountryName,
                Asn = row.Asn,
                IsCountryChange = row.IsCountryChange,
                ShowLine = i > 0,
                CountryFlag = row.CountryFlag
            });
        }
    }

    private static string FormatCompactTime(DateTimeOffset dt, string fallback) =>
        dt != default ? dt.ToLocalTime().ToString("MM-dd HH:mm") : fallback;

    public static string FormatRelativeTime(DateTimeOffset time, DateTimeOffset now)
    {
        var span = now - time;
        if (span.TotalMinutes < 1) return "刚刚";
        if (span.TotalHours < 1) return $"{(int)span.TotalMinutes} 分钟前";
        if (span.TotalDays < 1) return $"{(int)span.TotalHours} 小时前";
        return $"{(int)span.TotalDays} 天前";
    }

    public void LoadPassport(
        IReadOnlyList<HistoryEntry> entries,
        IReadOnlyCollection<string> unsupportedCountries,
        Func<string, string>? nameResolver = null,
        Func<string, Bitmap?>? flagResolver = null)
    {
        var stamps = PassportStats.Compute(entries);
        PassportStamps.Clear();

        if (stamps.Count == 0)
        {
            IsPassportEmpty = true;
            PassportSummaryText = "暂无入境记录，完成一次检测后自动盖章";
            return;
        }

        var resolveName = nameResolver ?? FlagService.GetCountryName;
        var resolveFlag = flagResolver ?? FlagService.GetFlag;

        var totalVisits = stamps.Sum(s => s.Visits);
        var earliest = stamps[0].FirstSeen;
        var earliestStr = earliest != default ? earliest.ToLocalTime().ToString("yyyy-MM-dd") : "—";
        PassportSummaryText = $"已到访 {stamps.Count} 个国家/地区 · 共入境 {totalVisits} 次 · 首次记录 {earliestStr}";
        IsPassportEmpty = false;

        foreach (var s in stamps)
        {
            var name = resolveName(s.Country);
            if (string.IsNullOrWhiteSpace(name))
                name = s.Country;

            var restricted = unsupportedCountries.Any(u =>
                string.Equals(u?.Trim(), s.Country, StringComparison.OrdinalIgnoreCase));
            var asciiSum = s.Country.Sum(c => (int)c);
            var angle = (asciiSum % 17) - 8;

            PassportStamps.Add(new PassportStampViewModel
            {
                CountryCode = s.Country,
                CountryName = name,
                Flag = resolveFlag(s.Country),
                FirstSeenText = s.FirstSeen != default
                    ? $"首次入境 {s.FirstSeen.ToLocalTime():yyyy-MM-dd}"
                    : "首次入境 —",
                LastSeenText = s.LastSeen != default
                    ? $"最近 {s.LastSeen.ToLocalTime():MM-dd HH:mm}"
                    : "最近 —",
                VisitsText = $"入境 {s.Visits} 次",
                IsRestricted = restricted,
                StampTransform = new RotateTransform(angle)
            });
        }
    }
}
