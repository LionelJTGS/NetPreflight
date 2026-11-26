using Avalonia.Headless.XUnit;
using NetPreflight.App.Services;
using Xunit;

namespace NetPreflight.Tests;

public class FlagServiceTests
{
    [AvaloniaFact]
    public void GetFlag_And_GetCountryName_WorkForValidAndInvalidCodes()
    {
        Assert.NotNull(FlagService.GetFlag("us"));
        Assert.NotNull(FlagService.GetFlag("CN"));
        Assert.Null(FlagService.GetFlag("zz"));

        var usName = FlagService.GetCountryName("us");
        Assert.False(string.IsNullOrWhiteSpace(usName));
    }
}
