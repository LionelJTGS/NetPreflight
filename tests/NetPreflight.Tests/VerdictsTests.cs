using NetPreflight.Core;
using NetPreflight.Core.Models;
using NetPreflight.Core.Net;
using NetPreflight.Core.Storage;
using Xunit;

namespace NetPreflight.Tests;

public class VerdictsTests
{
    private static readonly string[] Unsupported =
        ["CN", "HK", "MO", "RU", "BY", "IR", "KP", "SY", "CU", "VE", "AF"];

    // 1. Proxy parsing (4 cases)
    [Theory]
    [InlineData("127.0.0.1:7890", "http://127.0.0.1:7890")]
    [InlineData("http=a:1;https=b:2", "http://b:2")]
    [InlineData("socks=c:3", null)]
    [InlineData("http://x:1", "http://x:1")]
    public void NormalizeProxyServer_ParsesExpected(string input, string? expected)
    {
        Assert.Equal(expected, Verdicts.NormalizeProxyServer(input));
    }

    // 2. Region verdict (4 cases)
    [Theory]
    [InlineData("US", "US", "US", CheckStatus.Pass)]
    [InlineData("CN", "CN", "CN", CheckStatus.Fail)]
    [InlineData("US", "HK", "US", CheckStatus.Fail)]
    [InlineData("US", "JP", "US", CheckStatus.Warn)]
    public void RegionVerdict_EvaluatesExpected(string trace, string ipApi, string ipapiIs, CheckStatus expected)
    {
        var result = Verdicts.RegionVerdict(trace, ipApi, ipapiIs, null, Unsupported);
        Assert.Equal(expected, result.Status);
    }

    // 3. Risk verdict (3 cases)
    [Theory]
    [InlineData(10.0, CheckStatus.Pass)]
    [InlineData(50.0, CheckStatus.Warn)]
    [InlineData(80.0, CheckStatus.Fail)]
    public void RiskVerdict_EvaluatesExpected(double risk, CheckStatus expected)
    {
        var result = Verdicts.RiskVerdict(risk, riskWarn: 34, riskFail: 67);
        Assert.Equal(expected, result.Status);
    }

    // 4. IP type verdict (3 cases)
    [Fact]
    public void IpTypeVerdict_Tor_IsFail()
    {
        Assert.Equal(CheckStatus.Fail, Verdicts.IpTypeVerdict(isTor: true).Status);
    }

    [Fact]
    public void IpTypeVerdict_Datacenter_IsWarn()
    {
        Assert.Equal(CheckStatus.Warn, Verdicts.IpTypeVerdict(isDatacenter: true).Status);
    }

    [Fact]
    public void IpTypeVerdict_IspResidential_IsPass()
    {
        Assert.Equal(CheckStatus.Pass, Verdicts.IpTypeVerdict(companyType: "isp", asnType: "isp").Status);
    }

    // 5. Locale verdict (3 cases)
    [Theory]
    [InlineData(28800, -18000, "US", "US", CheckStatus.Warn)]
    [InlineData(28800, 28800, "CN", "US", CheckStatus.Warn)]
    [InlineData(-18000, -18000, "US", "US", CheckStatus.Pass)]
    public void LocaleVerdict_EvaluatesExpected(
        int sysOffset, int ipOffset, string cultureRegion, string homeRegion, CheckStatus expected)
    {
        var result = Verdicts.LocaleVerdict(sysOffset, ipOffset, cultureRegion, homeRegion, Unsupported);
        Assert.Equal(expected, result.Status);
    }

    // 6. DNS verdict (3 cases)
    [Fact]
    public void DnsVerdict_FakeIp_IsPass()
    {
        var result = Verdicts.DnsVerdict(["198.18.0.5"], [], "US", Unsupported);
        Assert.Equal(CheckStatus.Pass, result.Status);
    }

    [Fact]
    public void DnsVerdict_ResolverCn_IsWarn()
    {
        var result = Verdicts.DnsVerdict(["223.5.5.5"], ["CN"], "US", Unsupported);
        Assert.Equal(CheckStatus.Warn, result.Status);
    }

    [Fact]
    public void DnsVerdict_ResolverMatchesExit_IsPass()
    {
        var result = Verdicts.DnsVerdict(["1.1.1.1"], ["US"], "US", Unsupported);
        Assert.Equal(CheckStatus.Pass, result.Status);
    }

    // 7. History verdict (5 cases)
    [Fact]
    public void HistoryVerdict_SameIp_IsPass()
    {
        var now = DateTimeOffset.Now;
        var curr = new HistoryEntry(now.ToString("o"), "1.2.3.4", "US", "AS100");
        var hist = new[] { new HistoryEntry(now.AddHours(-1).ToString("o"), "1.2.3.4", "US", "AS100") };
        Assert.Equal(CheckStatus.Pass, Verdicts.HistoryVerdict(curr, hist).Status);
    }

    [Fact]
    public void HistoryVerdict_CountryChanged2hAgo_IsWarn()
    {
        var now = DateTimeOffset.Now;
        var curr = new HistoryEntry(now.ToString("o"), "5.6.7.8", "JP", "AS200");
        var hist = new[] { new HistoryEntry(now.AddHours(-2).ToString("o"), "1.2.3.4", "US", "AS100") };
        Assert.Equal(CheckStatus.Warn, Verdicts.HistoryVerdict(curr, hist).Status);
    }

    [Fact]
    public void HistoryVerdict_CountryChanged3dAgo_TwoCountries_IsPass()
    {
        var now = DateTimeOffset.Now;
        var curr = new HistoryEntry(now.ToString("o"), "5.6.7.8", "JP", "AS200");
        var hist = new[] { new HistoryEntry(now.AddDays(-3).ToString("o"), "1.2.3.4", "US", "AS100") };
        Assert.Equal(CheckStatus.Pass, Verdicts.HistoryVerdict(curr, hist).Status);
    }

    [Fact]
    public void HistoryVerdict_ThreeCountriesIn7d_IsWarn()
    {
        var now = DateTimeOffset.Now;
        var curr = new HistoryEntry(now.ToString("o"), "9.9.9.9", "SG", "AS300");
        var hist = new[]
        {
            new HistoryEntry(now.AddDays(-5).ToString("o"), "1.2.3.4", "US", "AS100"),
            new HistoryEntry(now.AddDays(-2).ToString("o"), "5.6.7.8", "JP", "AS200")
        };
        Assert.Equal(CheckStatus.Warn, Verdicts.HistoryVerdict(curr, hist).Status);
    }

    [Fact]
    public void HistoryVerdict_Empty_IsPass()
    {
        var curr = new HistoryEntry(DateTimeOffset.Now.ToString("o"), "1.2.3.4", "US", "AS100");
        Assert.Equal(CheckStatus.Pass, Verdicts.HistoryVerdict(curr, []).Status);
    }

    // 8. API verdict (4 cases)
    [Theory]
    [InlineData(401, 250, CheckStatus.Pass)]
    [InlineData(403, 250, CheckStatus.Fail)]
    [InlineData(401, 3000, CheckStatus.Warn)]
    [InlineData(0, 8000, CheckStatus.Fail)]
    public void ApiVerdict_EvaluatesExpected(int statusCode, int elapsedMs, CheckStatus expected)
    {
        Assert.Equal(expected, Verdicts.ApiVerdict(statusCode, elapsedMs, latencyWarnMs: 1500).Status);
    }

    // 9. Overall aggregation (3 cases)
    [Fact]
    public void GetOverall_AggregatesCorrectly()
    {
        var rPass = CheckResult.Create("a", "a", CheckStatus.Pass, "ok");
        var rSkip = CheckResult.Create("b", "b", CheckStatus.Skip, "skip");
        var rWarn = CheckResult.Create("c", "c", CheckStatus.Warn, "warn");
        var rFail = CheckResult.Create("d", "d", CheckStatus.Fail, "fail");

        Assert.Equal(Overall.Green, Verdicts.GetOverall([rPass, rSkip]));
        Assert.Equal(Overall.Yellow, Verdicts.GetOverall([rPass, rWarn, rSkip]));
        Assert.Equal(Overall.Red, Verdicts.GetOverall([rPass, rWarn, rFail]));
    }

    // 10. Fake-IP test (2 cases)
    [Theory]
    [InlineData("198.19.255.1", true)]
    [InlineData("198.20.0.1", false)]
    public void IsFakeIp_EvaluatesExpected(string ip, bool expected)
    {
        Assert.Equal(expected, Verdicts.IsFakeIp(ip));
    }

    // 11. Dotted IP key lookup & proxycheck response parsing (4 cases)
    [Fact]
    public void ParseProxyCheckNode_ReadsDottedIpAndRisk()
    {
        const string json = """{"status":"ok","162.218.65.161":{"asn":"AS33651","isocode":"US","proxy":"no","type":"Business","risk":12}}""";
        var node = Verdicts.ParseProxyCheckNode(json, "162.218.65.161");

        Assert.NotNull(node);
        Assert.Equal(12.0, node.Risk);
        Assert.Equal("US", node.IsoCode);
        Assert.Equal(CheckStatus.Pass, Verdicts.RiskVerdict(node.Risk, 34, 67).Status);

        // 缺少或字段异常的 JSON 不崩溃
        Assert.Null(Verdicts.ParseProxyCheckNode("""{"ip":"162.218.65.161","company":"Comcast"}""", "162.218.65.161"));
    }

    // 12. WebRTC / STUN parsing & verdict (13 cases)
    [Fact]
    public void Stun_NewRequest_And_ParseResponse_WorkCorrectly()
    {
        var req = Stun.NewRequest();
        Assert.Equal(20, req.Bytes.Length);
        Assert.Equal(0x00, req.Bytes[0]);
        Assert.Equal(0x01, req.Bytes[1]);
        Assert.Equal(0x21, req.Bytes[4]);

        byte[] txId = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12];
        byte[] xorResp =
        [
            0x01, 0x01, 0x00, 0x0C, 0x21, 0x12, 0xA4, 0x42,
            1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12,
            0x00, 0x20, 0x00, 0x08, 0x00, 0x01, 0x11, 0x2B,
            (byte)(203 ^ 0x21), (byte)(0 ^ 0x12), (byte)(113 ^ 0xA4), (byte)(5 ^ 0x42)
        ];
        Assert.Equal("203.0.113.5", Stun.ParseResponse(xorResp, txId));

        byte[] badTxId = [9, 9, 9, 9, 5, 6, 7, 8, 9, 10, 11, 12];
        Assert.Null(Stun.ParseResponse(xorResp, badTxId));
        Assert.Null(Stun.ParseResponse([1, 2, 3], txId));

        byte[] mappedResp =
        [
            0x01, 0x01, 0x00, 0x0C, 0x21, 0x12, 0xA4, 0x42,
            1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12,
            0x00, 0x01, 0x00, 0x08, 0x00, 0x01, 0x11, 0x2B,
            198, 51, 100, 7
        ];
        Assert.Equal("198.51.100.7", Stun.ParseResponse(mappedResp, txId));
    }

    [Theory]
    [InlineData(new[] { "1.2.3.4" }, "1.2.3.4", "", true, CheckStatus.Pass)]
    [InlineData(new[] { "9.9.9.9" }, "1.2.3.4", "CN", true, CheckStatus.Fail)]
    [InlineData(new[] { "9.9.9.9" }, "1.2.3.4", "CN", false, CheckStatus.Warn)]
    [InlineData(new[] { "5.6.7.8" }, "1.2.3.4", "US", true, CheckStatus.Warn)]
    [InlineData(new string[0], "1.2.3.4", "", true, CheckStatus.Skip)]
    [InlineData(new[] { "1.2.3.4" }, "", "", true, CheckStatus.Skip)]
    public void WebRtcVerdict_EvaluatesExpected(
        string[] stunIps, string httpExitIp, string leakCountry, bool failOnUnsupported, CheckStatus expected)
    {
        var result = Verdicts.WebRtcVerdict(stunIps, httpExitIp, leakCountry, Unsupported, failOnUnsupported);
        Assert.Equal(expected, result.Status);
    }

    // 13. Desktop vs Code proxy resolution & verdict (11 cases)
    [Fact]
    public void ProxyResolution_DesktopAndCode_MatchRules()
    {
        var pxDesktopSys = Verdicts.ResolveEffectiveProxy("desktop", "http://x:1", true, "127.0.0.1:7897", true);
        Assert.Equal("http://127.0.0.1:7897", pxDesktopSys.Effective);
        Assert.False(pxDesktopSys.Inject);
        Assert.Equal(CheckStatus.Pass, Verdicts.ProxyVerdict(pxDesktopSys).Status);

        var pxDesktopEnvOnly = Verdicts.ResolveEffectiveProxy("desktop", "http://x:1", false, "", true);
        Assert.Null(pxDesktopEnvOnly.Effective);
        Assert.Equal("none", pxDesktopEnvOnly.Source);
        Assert.Equal(CheckStatus.Warn, Verdicts.ProxyVerdict(pxDesktopEnvOnly).Status);

        var pxDesktopSocks = Verdicts.ResolveEffectiveProxy("desktop", "", true, "socks=127.0.0.1:1080", true);
        Assert.True(pxDesktopSocks.SocksUnsupported);

        var pxCodeSysInject = Verdicts.ResolveEffectiveProxy("code", "", true, "127.0.0.1:7897", true);
        Assert.Equal("http://127.0.0.1:7897", pxCodeSysInject.Effective);
        Assert.True(pxCodeSysInject.Inject);

        var pxCodeEnv = Verdicts.ResolveEffectiveProxy("code", "http://x:1", true, "127.0.0.1:7897", true);
        Assert.Equal("http://x:1", pxCodeEnv.Effective);
        Assert.Equal("env", pxCodeEnv.Source);
    }

    // 14. Ignored checks & health score (5 cases)
    [Fact]
    public void GetOverall_IgnoresOnlyWarn_NeverIgnoresFail()
    {
        var rPass = CheckResult.Create("proxy", "代理配置", CheckStatus.Pass, "ok");
        var rWarn = CheckResult.Create("iptype", "IP 类型", CheckStatus.Warn, "datacenter");
        var rFail = CheckResult.Create("region", "地区支持", CheckStatus.Fail, "CN");

        Assert.Equal(Overall.Yellow, Verdicts.GetOverall([rPass, rWarn]));
        Assert.Equal(Overall.Green, Verdicts.GetOverall([rPass, rWarn], ["iptype"]));
        Assert.Equal(Overall.Red, Verdicts.GetOverall([rPass, rWarn, rFail], ["iptype", "region"]));
    }

    [Fact]
    public void ComputeScore_AppliesPenaltiesCapsFloorAndIgnores()
    {
        var allPass = Enumerable.Range(0, 10)
            .Select(i => CheckResult.Create($"p{i}", "n", CheckStatus.Pass, "ok"))
            .ToList();
        Assert.Equal(100, Verdicts.ComputeScore(allPass));

        var sixSkips = Enumerable.Range(0, 6)
            .Select(i => CheckResult.Create($"s{i}", "n", CheckStatus.Skip, "skip"))
            .Concat(Enumerable.Range(0, 4).Select(i => CheckResult.Create($"p{i}", "n", CheckStatus.Pass, "ok")));
        Assert.Equal(90, Verdicts.ComputeScore(sixSkips));

        var oneWarn = allPass.Skip(1)
            .Append(CheckResult.Create("iptype", "IP 类型", CheckStatus.Warn, "warn"))
            .ToList();
        Assert.Equal(89, Verdicts.ComputeScore(oneWarn));
        Assert.Equal(100, Verdicts.ComputeScore(oneWarn, ["iptype"]));

        var oneFail = allPass.Skip(1)
            .Append(CheckResult.Create("region", "地区支持", CheckStatus.Fail, "fail"))
            .ToList();
        Assert.Equal(59, Verdicts.ComputeScore(oneFail, ["region"]));

        var fiveFails = Enumerable.Range(0, 5)
            .Select(i => CheckResult.Create($"f{i}", "n", CheckStatus.Fail, "fail"));
        Assert.Equal(0, Verdicts.ComputeScore(fiveFails));
    }

    // 15. Score GradeFor mapping (10 cases)
    [Theory]
    [InlineData(100, "S")]
    [InlineData(95, "S")]
    [InlineData(94, "A")]
    [InlineData(85, "A")]
    [InlineData(84, "B")]
    [InlineData(70, "B")]
    [InlineData(69, "C")]
    [InlineData(60, "C")]
    [InlineData(59, "D")]
    [InlineData(0, "D")]
    public void GradeFor_ReturnsExpectedGrade(int score, string expected)
    {
        Assert.Equal(expected, Verdicts.GradeFor(score));
    }
}
