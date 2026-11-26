using Avalonia.Headless.XUnit;
using NetPreflight.App.Services;
using Xunit;

namespace NetPreflight.Tests;

public class WorldMapDataTests
{
    [AvaloniaFact]
    public void WorldMapData_LoadsShapesAndRequiredPoints()
    {
        Assert.True(WorldMapData.Shapes.Count >= 150);
        Assert.True(WorldMapData.TryGetPoint("US", out _));
        Assert.True(WorldMapData.TryGetPoint("JP", out _));
        Assert.True(WorldMapData.TryGetPoint("SG", out _));
        Assert.True(WorldMapData.TryGetPoint("HK", out _));
        Assert.False(WorldMapData.TryGetPoint("ZZ", out _));
    }
}
