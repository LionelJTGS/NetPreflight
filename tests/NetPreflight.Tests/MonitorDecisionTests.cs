using NetPreflight.Core;
using NetPreflight.Core.Net;
using Xunit;

namespace NetPreflight.Tests;

public class MonitorDecisionTests
{
    private static readonly string[] Unsupported = ["CN", "HK", "RU"];

    [Fact]
    public void Evaluate_FirstBaselineOrUnchanged_ReturnsNull()
    {
        var okUs = new QuickProbeResult(true, "1.1.1.1", "US", "claude.ai/cdn-cgi/trace", 120, "");
        Assert.Null(MonitorDecision.Evaluate(okUs, null, null, Unsupported));
        Assert.Null(MonitorDecision.Evaluate(okUs, "1.1.1.1", "US", Unsupported));
    }

    [Fact]
    public void Evaluate_DetectsCountryIpUnsupportedAndLost()
    {
        var countryChange = new QuickProbeResult(true, "2.2.2.2", "JP", "trace", 110, "");
        var a1 = MonitorDecision.Evaluate(countryChange, "1.1.1.1", "US", Unsupported);
        Assert.NotNull(a1);
        Assert.Equal(MonitorAlertKind.CountryChanged, a1.Kind);
        Assert.False(a1.IsSevere);

        var ipChange = new QuickProbeResult(true, "3.3.3.3", "US", "trace", 100, "");
        var a2 = MonitorDecision.Evaluate(ipChange, "1.1.1.1", "US", Unsupported);
        Assert.NotNull(a2);
        Assert.Equal(MonitorAlertKind.IpChanged, a2.Kind);
        Assert.False(a2.IsSevere);

        var unsupportedHit = new QuickProbeResult(true, "4.4.4.4", "CN", "trace", 95, "");
        var a3 = MonitorDecision.Evaluate(unsupportedHit, "1.1.1.1", "US", Unsupported);
        Assert.NotNull(a3);
        Assert.Equal(MonitorAlertKind.UnsupportedCountry, a3.Kind);
        Assert.True(a3.IsSevere);

        var lost = new QuickProbeResult(false, "", "", "trace", 8000, "timeout");
        var a4 = MonitorDecision.Evaluate(lost, "1.1.1.1", "US", Unsupported);
        Assert.NotNull(a4);
        Assert.Equal(MonitorAlertKind.ConnectionLost, a4.Kind);
        Assert.True(a4.IsSevere);
    }
}
