using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using NetPreflight.Core.Models;

namespace NetPreflight.App.ViewModels;

public partial class MainWindowViewModel : ObservableObject
{
    public ObservableCollection<CheckResult> Results { get; } = [];

    [ObservableProperty]
    private CheckResult? _selectedResult;

    [ObservableProperty]
    private string _detailText = "点击上方检测项可查看详细诊断信息。";

    [ObservableProperty]
    private string _overallText = "检测中…";

    [ObservableProperty]
    private string _countdownText = "";

    [ObservableProperty]
    private IBrush _bannerBackground = Brush.Parse("#ECEFF1");

    [ObservableProperty]
    private IBrush _bannerBorder = Brush.Parse("#CFD8DC");

    [ObservableProperty]
    private IBrush _bannerForeground = Brush.Parse("#37474F");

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

    public bool CanLaunchOrRecheck => !IsBusy;

    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(CanLaunchOrRecheck));
    }

    partial void OnSelectedResultChanged(CheckResult? value)
    {
        if (value is null) return;
        var text = $"【{value.Name}】 ({value.Status})\r\n{value.Summary}";
        if (!string.IsNullOrWhiteSpace(value.Detail))
            text += $"\r\n\r\n{value.Detail}";
        DetailText = text;
    }

    public void SetRunningBanner()
    {
        BannerBackground = Brush.Parse("#ECEFF1");
        BannerBorder = Brush.Parse("#CFD8DC");
        BannerForeground = Brush.Parse("#37474F");
        OverallText = "检测中…";
    }

    public void SetOverallBanner(Overall overall)
    {
        switch (overall)
        {
            case Overall.Green:
                BannerBackground = Brush.Parse("#E8F5E9");
                BannerBorder = Brush.Parse("#A5D6A7");
                BannerForeground = Brush.Parse("#1B5E20");
                OverallText = "✔ 环境良好";
                break;
            case Overall.Yellow:
                BannerBackground = Brush.Parse("#FFF8E1");
                BannerBorder = Brush.Parse("#FFE082");
                BannerForeground = Brush.Parse("#E65100");
                OverallText = "⚠ 存在风险";
                break;
            default:
                BannerBackground = Brush.Parse("#FFEBEE");
                BannerBorder = Brush.Parse("#EF9A9A");
                BannerForeground = Brush.Parse("#B71C1C");
                OverallText = "✖ 高风险";
                break;
        }
    }

    public void SyncTarget(LaunchTarget target)
    {
        IsCodeTarget = target == LaunchTarget.Code;
        LaunchButtonText = IsCodeTarget ? "启动 Claude Code" : "启动 Claude 桌面版";
    }
}
