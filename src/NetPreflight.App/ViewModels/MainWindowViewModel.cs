using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using Material.Icons;
using NetPreflight.App.Services;
using NetPreflight.Core.Models;
using NetPreflight.Core.Storage;

namespace NetPreflight.App.ViewModels;

public partial class MainWindowViewModel : ObservableObject
{
    private Action<string>? _copyItemHandler;

    public ObservableCollection<CheckItemViewModel> Items { get; } = [];
    public ObservableCollection<CheckItemViewModel> LeftItems { get; } = [];
    public ObservableCollection<CheckItemViewModel> RightItems { get; } = [];
    public ObservableCollection<HistoryRowViewModel> HistoryRows { get; } = [];

    [ObservableProperty]
    private string _overallText = "正在检测…";

    [ObservableProperty]
    private string _overallSubtitle = "正在全面体检网络出口与环境风险…";

    [ObservableProperty]
    private MaterialIconKind _overallIconKind = MaterialIconKind.Loading;

    [ObservableProperty]
    private string _overallState = "Running";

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

    public string PreviousIp { get; private set; } = "";
    public string PreviousCountry { get; private set; } = "";
    public IReadOnlyList<string> UnsupportedCountries { get; set; } = AppConfig.DefaultUnsupportedCountries;

    public bool IsOverallRunning => OverallState == "Running";
    public bool IsOverallGreen => OverallState == "Green";
    public bool IsOverallYellow => OverallState == "Yellow";
    public bool IsOverallRed => OverallState == "Red";
    public bool CanLaunchOrRecheck => !IsBusy;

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
            var vm = new CheckItemViewModel(id, title, icon, txt => _copyItemHandler?.Invoke(txt));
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

    public void ResetForRun(
        string previousIp = "",
        string previousCountry = "",
        IReadOnlyList<string>? unsupportedCountries = null,
        bool enableAnimations = true)
    {
        PreviousIp = previousIp?.Trim() ?? "";
        PreviousCountry = previousCountry?.Trim().ToUpperInvariant() ?? "";
        if (unsupportedCountries is not null)
            UnsupportedCountries = unsupportedCountries;
        EnableAnimations = enableAnimations;

        foreach (var item in Items)
        {
            item.Result = null;
            item.IsExpanded = false;
            item.EnableAnimations = enableAnimations;
            item.State = CheckItemState.Pending;
        }
        if (Items.Count > 0)
            Items[0].State = CheckItemState.Running;

        CompletedCount = 0;
        ProgressValue = 0;
        ProgressText = $"正在检测 0/{TotalCount}";
        IsScanning = true;
        IsBusy = true;

        PassCount = 0;
        WarnCount = 0;
        FailCount = 0;
        SkipCount = 0;

        OverallState = "Running";
        OverallText = "正在检测…";
        OverallSubtitle = "正在全面体检网络出口与环境风险…";
        OverallIconKind = MaterialIconKind.Loading;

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
            return;
        }

        var item = Items.FirstOrDefault(x => string.Equals(x.Id, r.Id, StringComparison.OrdinalIgnoreCase));
        if (item is not null)
        {
            item.Result = r;
            item.State = CheckItemState.Done;
        }

        var nextPending = Items.FirstOrDefault(x => x.State == CheckItemState.Pending);
        if (nextPending is not null && Items.All(x => x.State != CheckItemState.Running))
        {
            nextPending.State = CheckItemState.Running;
        }

        CompletedCount = Items.Count(x => x.IsDone);
        ProgressValue = TotalCount > 0 ? CompletedCount * 100.0 / TotalCount : 100.0;
        ProgressText = $"正在检测 {CompletedCount}/{TotalCount}";

        PassCount = Items.Count(x => x.IsPass);
        WarnCount = Items.Count(x => x.IsWarn);
        FailCount = Items.Count(x => x.IsFail);
        SkipCount = Items.Count(x => x.IsSkip);

        if (string.Equals(r.Id, "ip", StringComparison.OrdinalIgnoreCase) && r.Meta is not null)
        {
            ApplyExitIpMeta(r.Meta, countryNameResolver, flagResolver);
        }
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

        ShouldShowFlagOverlay = !string.IsNullOrEmpty(cc) && !sameIp;

        OverlayTitle = IsCountryChanged
            ? $"出口国家已变更：{CountryChangeText}"
            : $"已连接到 {ExitLocation}";

        OverlaySubtitle = IsUnsupportedRegion
            ? $"出口 IP：{ExitIp} · 该地区不在支持列表中"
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
        FinishRun(IsUnsupportedRegion ? Overall.Red : (IsCountryChanged ? Overall.Yellow : Overall.Green));
    }

    public void FinishRun(Overall overall)
    {
        IsScanning = false;
        IsBusy = false;
        ProgressValue = 100;
        ProgressText = $"已完成 {CompletedCount}/{TotalCount}";

        switch (overall)
        {
            case Overall.Green:
                OverallState = "Green";
                OverallText = "环境良好";
                OverallSubtitle = SkipCount > 0
                    ? $"通过 {PassCount} 项（{SkipCount} 项已跳过），可以放心启动"
                    : "全部检测通过，可以放心启动";
                OverallIconKind = MaterialIconKind.CheckCircle;
                break;
            case Overall.Yellow:
                OverallState = "Yellow";
                OverallText = "存在风险";
                OverallSubtitle = $"{TotalCount} 项检测中 {WarnCount} 项需要注意" +
                                  (SkipCount > 0 ? $"，{SkipCount} 项已跳过" : "");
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

        var parsed = entries
            .Where(e => !string.IsNullOrWhiteSpace(e.Ip))
            .Select(e =>
            {
                _ = DateTimeOffset.TryParse(e.Time, out var dt);
                return (Time: dt, Ip: e.Ip.Trim(), Country: (e.Country ?? "").Trim().ToUpperInvariant(), Asn: e.Asn ?? "");
            })
            .OrderBy(x => x.Time)
            .ToList();

        var rowsChronological = new List<HistoryRowViewModel>(parsed.Count);
        for (var i = 0; i < parsed.Count; i++)
        {
            var cur = parsed[i];
            var isCountryChange = i > 0 &&
                !string.IsNullOrEmpty(cur.Country) &&
                !string.IsNullOrEmpty(parsed[i - 1].Country) &&
                !string.Equals(cur.Country, parsed[i - 1].Country, StringComparison.OrdinalIgnoreCase);

            rowsChronological.Add(new HistoryRowViewModel
            {
                TimeDisplay = cur.Time.ToLocalTime().ToString("yyyy-MM-dd HH:mm"),
                RelativeTime = FormatRelativeTime(cur.Time, now),
                Ip = cur.Ip,
                CountryCode = cur.Country,
                CountryName = !string.IsNullOrEmpty(cur.Country) ? resolveName(cur.Country) : "",
                Asn = cur.Asn,
                IsCountryChange = isCountryChange,
                CountryFlag = !string.IsNullOrEmpty(cur.Country) ? resolveFlag(cur.Country) : null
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

    public static string FormatRelativeTime(DateTimeOffset time, DateTimeOffset now)
    {
        var span = now - time;
        if (span.TotalMinutes < 1) return "刚刚";
        if (span.TotalHours < 1) return $"{(int)span.TotalMinutes} 分钟前";
        if (span.TotalDays < 1) return $"{(int)span.TotalHours} 小时前";
        return $"{(int)span.TotalDays} 天前";
    }
}
