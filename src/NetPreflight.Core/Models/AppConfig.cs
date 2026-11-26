namespace NetPreflight.Core.Models;

public sealed class AppConfig
{
    public static readonly string[] DefaultUnsupportedCountries =
        ["CN", "HK", "MO", "RU", "BY", "IR", "KP", "SY", "CU", "VE", "AF"];

    public static readonly string[] DefaultStunServers =
        ["stun.l.google.com:19302", "stun.cloudflare.com:3478"];

    public string? LaunchTarget { get; set; } = "desktop";
    public string? ClaudeDesktopPath { get; set; } = "";
    public List<string>? UnsupportedCountries { get; set; } = [.. DefaultUnsupportedCountries];
    public bool? AutoLaunchOnPass { get; set; } = true;
    public int? AutoLaunchCountdownSec { get; set; } = 3;
    public bool? InjectSystemProxy { get; set; } = true;
    public bool? UseWindowsTerminal { get; set; } = true;
    public string? ClaudeCommand { get; set; } = "claude";
    public string? ClaudeArgs { get; set; } = "";
    public string? WorkDir { get; set; } = "";
    public int? TimeoutSec { get; set; } = 8;
    public int? RiskWarn { get; set; } = 34;
    public int? RiskFail { get; set; } = 67;
    public int? LatencyWarnMs { get; set; } = 1500;
    public List<string>? StunServers { get; set; } = [.. DefaultStunServers];
    public bool? WebrtcFailOnUnsupported { get; set; } = true;
    public bool? MinimizeToTray { get; set; } = true;
    public bool? EnableAnimations { get; set; } = true;
    public List<string>? IgnoredChecks { get; set; } = [];
    public bool? EnableMonitor { get; set; } = true;
    public int? MonitorIntervalMin { get; set; } = 5;
    public string? Theme { get; set; } = "system";

    public static AppConfig CreateDefault() => new();

    public AppConfig EnsureDefaults()
    {
        LaunchTarget = string.Equals(LaunchTarget?.Trim(), "code", StringComparison.OrdinalIgnoreCase)
            ? "code"
            : "desktop";
        ClaudeDesktopPath ??= "";
        UnsupportedCountries ??= [.. DefaultUnsupportedCountries];
        AutoLaunchOnPass ??= true;
        AutoLaunchCountdownSec ??= 3;
        InjectSystemProxy ??= true;
        UseWindowsTerminal ??= true;
        ClaudeCommand = string.IsNullOrWhiteSpace(ClaudeCommand) ? "claude" : ClaudeCommand.Trim();
        ClaudeArgs ??= "";
        WorkDir ??= "";
        TimeoutSec = TimeoutSec is > 0 ? TimeoutSec : 8;
        RiskWarn ??= 34;
        RiskFail ??= 67;
        LatencyWarnMs = LatencyWarnMs is > 0 ? LatencyWarnMs : 1500;
        StunServers = StunServers is { Count: > 0 } ? StunServers : [.. DefaultStunServers];
        WebrtcFailOnUnsupported ??= true;
        MinimizeToTray ??= true;
        EnableAnimations ??= true;
        IgnoredChecks = IgnoredChecks?
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList() ?? [];
        EnableMonitor ??= true;
        MonitorIntervalMin = MonitorIntervalMin is >= 1 ? MonitorIntervalMin : 5;
        var normTheme = Theme?.Trim().ToLowerInvariant();
        Theme = normTheme is "system" or "light" or "dark" or "cyber" or "terminal" ? normTheme : "system";
        return this;
    }

    public Models.LaunchTarget GetLaunchTarget() =>
        string.Equals(LaunchTarget, "code", StringComparison.OrdinalIgnoreCase)
            ? Models.LaunchTarget.Code
            : Models.LaunchTarget.Desktop;
}
