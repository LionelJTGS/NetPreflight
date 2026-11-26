using NetPreflight.Core.Storage;
using Xunit;

namespace NetPreflight.Tests;

public class ConfigTests
{
    [Fact]
    public void ConfigStore_ParseJson_ToleratesPartialAndDifferentCasing()
    {
        const string partialJson = """
        {
          "LAUNCHTARGET": "code",
          "RiskWarn": 40,
          "timeoutSec": 0
        }
        """;

        var cfg = ConfigStore.ParseJson(partialJson);

        Assert.Equal("code", cfg.LaunchTarget);
        Assert.Equal(40, cfg.RiskWarn);
        Assert.Equal(67, cfg.RiskFail);
        Assert.Equal(8, cfg.TimeoutSec);
        Assert.True(cfg.AutoLaunchOnPass);
        Assert.NotNull(cfg.UnsupportedCountries);
        Assert.Contains("CN", cfg.UnsupportedCountries);
        Assert.NotNull(cfg.StunServers);
        Assert.Equal(2, cfg.StunServers.Count);
        Assert.True(cfg.WebrtcFailOnUnsupported);
        Assert.True(cfg.EnableMonitor);
        Assert.Equal(5, cfg.MonitorIntervalMin);
        Assert.NotNull(cfg.IgnoredChecks);
        Assert.Empty(cfg.IgnoredChecks);
        Assert.Equal("system", cfg.Theme);

        var custom = ConfigStore.ParseJson("""{"theme":"Cyber"}""");
        Assert.Equal("cyber", custom.Theme);

        var fallback = ConfigStore.ParseJson("""{"theme":"FOO"}""");
        Assert.Equal("system", fallback.Theme);
    }
}
