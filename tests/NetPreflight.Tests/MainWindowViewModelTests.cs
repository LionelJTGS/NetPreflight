using NetPreflight.App.ViewModels;
using NetPreflight.Core.Models;
using Xunit;

namespace NetPreflight.Tests;

public class MainWindowViewModelTests
{
    [Fact]
    public void ResetAndApplyResults_UpdatesProgressCountsAndColumns()
    {
        var vm = new MainWindowViewModel();
        vm.ResetForRun(previousIp: "1.1.1.1", previousCountry: "US");

        Assert.Equal(10, vm.Items.Count);
        Assert.Equal(5, vm.LeftItems.Count);
        Assert.Equal(5, vm.RightItems.Count);
        Assert.All(vm.Items, item => Assert.Equal(CheckItemState.Running, item.State));

        vm.ApplyResult(CheckResult.Create("proxy", "代理配置", CheckStatus.Pass, "ok"));
        Assert.Equal(CheckItemState.Done, vm.Items[0].State);
        Assert.Equal(CheckItemState.Running, vm.Items[1].State);
        Assert.Equal(1, vm.CompletedCount);
        Assert.Equal(1, vm.PassCount);

        var ipMeta = new Dictionary<string, string>
        {
            ["ip"] = "2.2.2.2",
            ["countryCode"] = "US",
            ["country"] = "United States",
            ["city"] = "Los Angeles",
            ["isp"] = "Test ISP"
        };
        vm.ApplyResult(CheckResult.Create("ip", "出口 IP", CheckStatus.Pass, "2.2.2.2") with { Meta = ipMeta },
            countryNameResolver: cc => cc == "US" ? "美国" : cc,
            flagResolver: _ => null);

        Assert.Equal("2.2.2.2", vm.ExitIp);
        Assert.Equal("美国 · Los Angeles", vm.ExitLocation);
        Assert.Equal("Test ISP", vm.ExitIsp);
        Assert.True(vm.ShouldShowFlagOverlay);

        vm.ApplyResult(CheckResult.Create("region", "地区支持", CheckStatus.Pass, "ok"));
        vm.ApplyResult(CheckResult.Create("iptype", "IP 类型", CheckStatus.Warn, "warn"));
        vm.ApplyResult(CheckResult.Create("risk", "IP 风险评分", CheckStatus.Pass, "ok"));
        vm.ApplyResult(CheckResult.Create("locale", "时区与语言", CheckStatus.Warn, "warn"));
        vm.ApplyResult(CheckResult.Create("dns", "DNS 泄漏", CheckStatus.Pass, "ok"));
        vm.ApplyResult(CheckResult.Create("history", "IP 变更历史", CheckStatus.Pass, "ok"));
        vm.ApplyResult(CheckResult.Create("conn", "服务连通性", CheckStatus.Pass, "ok"));
        vm.ApplyResult(CheckResult.Create("webrtc", "WebRTC/UDP 泄漏", CheckStatus.Skip, "skip"));

        vm.FinishRun(Overall.Yellow);

        Assert.Equal(10, vm.CompletedCount);
        Assert.Equal(7, vm.PassCount);
        Assert.Equal(2, vm.WarnCount);
        Assert.Equal(0, vm.FailCount);
        Assert.Equal(1, vm.SkipCount);
        Assert.Contains("存在风险", vm.OverallText);
        Assert.False(vm.IsScanning);
    }

    [Fact]
    public void ApplyIpMeta_DetectsCountryChange_SameIp_AndUnsupportedRegion()
    {
        var vm = new MainWindowViewModel();

        // 国家变更 JP -> US
        vm.ResetForRun(previousIp: "9.9.9.9", previousCountry: "JP", unsupportedCountries: ["CN", "HK"]);
        vm.ApplyResult(
            CheckResult.Create("ip", "出口 IP", CheckStatus.Pass, "ok") with
            {
                Meta = new Dictionary<string, string>
                {
                    ["ip"] = "2.2.2.2",
                    ["countryCode"] = "US",
                    ["city"] = "Los Angeles",
                    ["isp"] = "Test"
                }
            },
            countryNameResolver: cc => cc switch { "JP" => "日本", "US" => "美国", _ => cc },
            flagResolver: _ => null);

        Assert.True(vm.IsCountryChanged);
        Assert.Contains("→", vm.CountryChangeText);
        Assert.False(string.IsNullOrWhiteSpace(vm.ExitCountryName));
        Assert.True(vm.ShouldShowFlagOverlay);
        Assert.False(vm.IsUnsupportedRegion);

        // 与上次相同 IP：每次检测也弹出全屏国旗浮层并提示（与上次相同）
        vm.ResetForRun(previousIp: "2.2.2.2", previousCountry: "US", unsupportedCountries: ["CN", "HK"]);
        vm.ApplyResult(
            CheckResult.Create("ip", "出口 IP", CheckStatus.Pass, "ok") with
            {
                Meta = new Dictionary<string, string>
                {
                    ["ip"] = "2.2.2.2",
                    ["countryCode"] = "US",
                    ["city"] = "Los Angeles",
                    ["isp"] = "Test"
                }
            },
            countryNameResolver: _ => "美国",
            flagResolver: _ => null);

        Assert.True(vm.ShouldShowFlagOverlay);
        Assert.Contains("与上次相同", vm.OverlaySubtitle);

        // 不支持地区
        vm.ResetForRun(previousIp: "1.1.1.1", previousCountry: "US", unsupportedCountries: ["CN", "HK"]);
        vm.ApplyResult(
            CheckResult.Create("ip", "出口 IP", CheckStatus.Pass, "ok") with
            {
                Meta = new Dictionary<string, string>
                {
                    ["ip"] = "8.8.8.8",
                    ["countryCode"] = "CN",
                    ["city"] = "Beijing",
                    ["isp"] = "Test"
                }
            },
            countryNameResolver: _ => "中国",
            flagResolver: _ => null);

        Assert.True(vm.IsUnsupportedRegion);
    }

    [Fact]
    public void RecomputeOverall_AndScoreDelta_HandleIgnoredWarnsAndConsecutiveHistory()
    {
        var vm = new MainWindowViewModel();
        vm.ResetForRun(enableAnimations: false, previousScore: 95);
        foreach (var item in vm.Items)
        {
            var status = item.Id == "iptype" ? CheckStatus.Warn : CheckStatus.Pass;
            vm.ApplyResult(CheckResult.Create(item.Id, item.Title, status, "summary"));
        }

        vm.FinishRun(Overall.Yellow, previousScore: 95);
        Assert.Equal(89, vm.Score);
        Assert.Equal("较上次 -6", vm.ScoreDeltaText);
        Assert.True(vm.HasScoreDelta);
        Assert.True(vm.Items.First(x => x.Id == "iptype").HasAdvice);

        var next = vm.RecomputeOverall(["iptype"]);
        Assert.Equal(Overall.Green, next);
        Assert.Equal(100, vm.Score);
        Assert.Equal("较上次 +5", vm.ScoreDeltaText);
        Assert.Equal("已忽略", vm.Items.First(x => x.Id == "iptype").StatusText);
        Assert.False(vm.Items.First(x => x.Id == "iptype").HasAdvice);

        var now = DateTimeOffset.Now;
        vm.LoadHistory(
            [
                new NetPreflight.Core.Storage.HistoryEntry(now.AddMinutes(-20).ToString("o"), "1.1.1.1", "US", "AS100"),
                new NetPreflight.Core.Storage.HistoryEntry(now.AddMinutes(-10).ToString("o"), "1.1.1.1", "US", "AS100"),
                new NetPreflight.Core.Storage.HistoryEntry(now.AddMinutes(-2).ToString("o"), "2.2.2.2", "JP", "AS200")
            ],
            now,
            cc => cc,
            _ => null);

        Assert.Equal(2, vm.HistoryRows.Count);
        Assert.Equal(1, vm.HistoryRows[0].Count);
        Assert.True(vm.HistoryRows[0].IsCountryChange);
        Assert.Equal(2, vm.HistoryRows[1].Count);
        Assert.True(vm.HistoryRows[1].IsGrouped);
        Assert.Contains("首次", vm.HistoryRows[1].RangeText);
    }

    [Fact]
    public void ConfigureDemoScore_SetsScoreDeltaAndState()
    {
        var vm = new MainWindowViewModel();
        vm.ConfigureDemoScore(74, 80);

        Assert.Equal(74, vm.Score);
        Assert.Equal("74", vm.ScoreText);
        Assert.Equal("较上次 -6", vm.ScoreDeltaText);
        Assert.Equal("B", vm.GradeText);
        Assert.Equal("评级 B", vm.GradeLabel);
        Assert.True(vm.HasGrade);
        Assert.True(vm.IsOverallYellow);
        Assert.False(vm.IsScanning);
    }

    [Fact]
    public void LoadPassport_PopulatesStampsAndMarksRestricted()
    {
        var vm = new MainWindowViewModel();
        var t1 = new DateTimeOffset(2026, 11, 20, 8, 0, 0, TimeSpan.Zero);
        var entries = new[]
        {
            new NetPreflight.Core.Storage.HistoryEntry(t1.ToString("o"), "1.1.1.1", "US", "AS100"),
            new NetPreflight.Core.Storage.HistoryEntry(t1.AddHours(1).ToString("o"), "2.2.2.2", "CN", "AS200")
        };

        vm.LoadPassport(entries, ["CN"], cc => cc, _ => null);

        Assert.False(vm.IsPassportEmpty);
        Assert.Equal(2, vm.PassportStamps.Count);
        var cn = vm.PassportStamps.First(x => x.CountryCode == "CN");
        Assert.True(cn.IsRestricted);
        Assert.Equal("受限地区", cn.StampLabel);
    }
}
