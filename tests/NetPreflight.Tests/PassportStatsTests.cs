using NetPreflight.Core.Storage;
using Xunit;

namespace NetPreflight.Tests;

public class PassportStatsTests
{
    [Fact]
    public void Compute_TracksVisitsAndFirstSeenChronologically()
    {
        var t1 = new DateTimeOffset(2026, 11, 20, 8, 0, 0, TimeSpan.Zero);
        var t2 = t1.AddHours(2);
        var t3 = t1.AddDays(1);
        var t4 = t1.AddDays(2);

        var entries = new[]
        {
            new HistoryEntry(t1.ToString("o"), "1.1.1.1", "US", "AS100"),
            new HistoryEntry(t2.ToString("o"), "1.1.1.2", "US", "AS100"),
            new HistoryEntry(t2.AddMinutes(5).ToString("o"), "9.9.9.9", "", "AS0"),
            new HistoryEntry(t3.ToString("o"), "2.2.2.2", "JP", "AS200"),
            new HistoryEntry(t4.ToString("o"), "1.1.1.3", "US", "AS100")
        };

        var stamps = PassportStats.Compute(entries);
        Assert.Equal(2, stamps.Count);

        Assert.Equal("US", stamps[0].Country);
        Assert.Equal(2, stamps[0].Visits);
        Assert.Equal(t1, stamps[0].FirstSeen);

        Assert.Equal("JP", stamps[1].Country);
        Assert.Equal(1, stamps[1].Visits);
    }
}
