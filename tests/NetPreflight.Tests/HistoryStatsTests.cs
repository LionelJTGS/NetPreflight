using NetPreflight.Core.Storage;
using Xunit;

namespace NetPreflight.Tests;

public class HistoryStatsTests
{
    [Fact]
    public void Compute_EmptyList_ReturnsZeroes()
    {
        var stats = HistoryStats.Compute([], DateTimeOffset.Now);
        Assert.Equal(0, stats.Total);
        Assert.Equal(0, stats.CountriesIn7d);
        Assert.Equal(0, stats.IpChangesIn7d);
        Assert.Null(stats.LastChangeAt);
    }

    [Fact]
    public void Compute_SameIp_NoChanges()
    {
        var now = DateTimeOffset.Now;
        var entries = new[]
        {
            new HistoryEntry(now.AddHours(-5).ToString("o"), "1.2.3.4", "US", "AS100"),
            new HistoryEntry(now.AddHours(-1).ToString("o"), "1.2.3.4", "US", "AS100")
        };

        var stats = HistoryStats.Compute(entries, now);
        Assert.Equal(2, stats.Total);
        Assert.Equal(1, stats.CountriesIn7d);
        Assert.Equal(0, stats.IpChangesIn7d);
        Assert.Null(stats.LastChangeAt);
    }

    [Fact]
    public void Compute_ThreeCountriesIn7d_TracksLastChangeAt()
    {
        var now = DateTimeOffset.Now;
        var lastChange = now.AddHours(-2);
        var entries = new[]
        {
            new HistoryEntry(now.AddDays(-10).ToString("o"), "1.1.1.1", "DE", "AS1"),
            new HistoryEntry(now.AddDays(-5).ToString("o"), "2.2.2.2", "US", "AS2"),
            new HistoryEntry(now.AddDays(-2).ToString("o"), "3.3.3.3", "JP", "AS3"),
            new HistoryEntry(lastChange.ToString("o"), "4.4.4.4", "SG", "AS4"),
            new HistoryEntry(now.AddMinutes(-10).ToString("o"), "4.4.4.4", "SG", "AS4")
        };

        var stats = HistoryStats.Compute(entries, now);
        Assert.Equal(5, stats.Total);
        Assert.Equal(3, stats.CountriesIn7d);
        Assert.Equal(3, stats.IpChangesIn7d);
        Assert.NotNull(stats.LastChangeAt);
        Assert.Equal(lastChange.ToUnixTimeSeconds(), stats.LastChangeAt.Value.ToUnixTimeSeconds());
    }
}
