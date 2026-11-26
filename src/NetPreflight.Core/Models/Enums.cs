namespace NetPreflight.Core.Models;

public enum CheckStatus
{
    Pass,
    Warn,
    Fail,
    Skip
}

public enum Overall
{
    Green,
    Yellow,
    Red
}

public enum LaunchTarget
{
    Desktop,
    Code
}
