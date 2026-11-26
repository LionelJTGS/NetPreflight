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
        Assert.Equal(CheckItemState.Running, vm.Items[0].State);
        Assert.All(vm.Items.Skip(1), item => Assert.Equal(CheckItemState.Pending, item.State));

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

        // 与上次相同 IP：不弹出全屏浮层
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

        Assert.False(vm.ShouldShowFlagOverlay);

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
}
