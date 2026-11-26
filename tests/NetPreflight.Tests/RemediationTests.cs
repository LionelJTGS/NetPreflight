using NetPreflight.Core;
using NetPreflight.Core.Models;
using Xunit;

namespace NetPreflight.Tests;

public class RemediationTests
{
    [Fact]
    public void For_PassOrSkip_ReturnsNull()
    {
        Assert.Null(Remediation.For(CheckResult.Create("proxy", "代理配置", CheckStatus.Pass, "ok")));
        Assert.Null(Remediation.For(CheckResult.Create("webrtc", "WebRTC/UDP 泄漏", CheckStatus.Skip, "skip")));
    }

    [Theory]
    [InlineData("proxy")]
    [InlineData("ip")]
    [InlineData("region")]
    [InlineData("iptype")]
    [InlineData("risk")]
    [InlineData("locale")]
    [InlineData("dns")]
    [InlineData("history")]
    [InlineData("conn")]
    [InlineData("webrtc")]
    public void For_AllCheckIds_ReturnsAdviceWhenWarnOrFail(string id)
    {
        var advice = Remediation.For(CheckResult.Create(id, id, CheckStatus.Warn, "提示信息"));
        Assert.NotNull(advice);
        Assert.False(string.IsNullOrWhiteSpace(advice.Summary));
    }

    [Fact]
    public void For_LocaleAndConfigChecks_ProvideExpectedActions()
    {
        var tzAdvice = Remediation.For(CheckResult.Create("locale", "时区与语言", CheckStatus.Warn, "系统时区与出口 IP 不一致"));
        Assert.NotNull(tzAdvice);
        Assert.Equal(AdviceAction.OpenTimeSettings, tzAdvice.Action);

        var regionAdvice = Remediation.For(CheckResult.Create("locale", "时区与语言", CheckStatus.Warn, "系统区域为 CN"));
        Assert.NotNull(regionAdvice);
        Assert.Equal(AdviceAction.OpenRegionSettings, regionAdvice.Action);

        var cfgAdvice = Remediation.For(CheckResult.Create("region", "地区支持", CheckStatus.Fail, "CN 不支持"));
        Assert.NotNull(cfgAdvice);
        Assert.Equal(AdviceAction.OpenConfig, cfgAdvice.Action);
    }
}
