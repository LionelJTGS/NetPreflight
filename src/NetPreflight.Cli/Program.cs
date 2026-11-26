using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using NetPreflight.Core;
using NetPreflight.Core.Models;
using NetPreflight.Core.Platform;
using NetPreflight.Core.Storage;

Console.OutputEncoding = Encoding.UTF8;
Console.InputEncoding = Encoding.UTF8;

string? argTarget = null;
var noLaunch = false;
var jsonOut = false;
var findDesktopOnly = false;

for (var i = 0; i < args.Length; i++)
{
    var a = args[i];
    if (string.Equals(a, "--target", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
    {
        argTarget = args[++i];
    }
    else if (string.Equals(a, "--nolaunch", StringComparison.OrdinalIgnoreCase))
    {
        noLaunch = true;
    }
    else if (string.Equals(a, "--json", StringComparison.OrdinalIgnoreCase))
    {
        jsonOut = true;
    }
    else if (string.Equals(a, "--find-desktop", StringComparison.OrdinalIgnoreCase))
    {
        findDesktopOnly = true;
    }
}

var platform = PlatformFactory.CreateDefault();
var paths = new AppPaths(platform);
var cfg = ConfigStore.Load(paths);
var state = StateStore.Load(paths);

if (findDesktopOnly)
{
    var found = platform.FindClaudeDesktop(cfg.ClaudeDesktopPath);
    if (found is null)
        Console.WriteLine("FindClaudeDesktop: null");
    else
        Console.WriteLine($"FindClaudeDesktop: {JsonSerializer.Serialize(found)}");
    return 0;
}

var target = ResolveTarget(argTarget, state.LaunchTarget, cfg.LaunchTarget);
var targetDisplay = target == LaunchTarget.Code ? "Claude Code" : "Claude 桌面版";

if (!jsonOut)
{
    WriteColored($"检测目标：{targetDisplay}", ConsoleColor.Cyan);
    WriteColored("正在检测运行环境...", ConsoleColor.Cyan);
}

var ignoredIds = cfg.IgnoredChecks ?? [];
var sw = Stopwatch.StartNew();
var runner = new PreflightRunner(platform, paths);
var results = await runner.RunAsync(cfg, target, r =>
{
    if (jsonOut) return;
    var isIgnored = r.Status == CheckStatus.Warn &&
                    ignoredIds.Any(id => string.Equals(id, r.Id, StringComparison.OrdinalIgnoreCase));
    var color = isIgnored
        ? ConsoleColor.DarkGray
        : r.Status switch
        {
            CheckStatus.Pass => ConsoleColor.Green,
            CheckStatus.Warn => ConsoleColor.Yellow,
            CheckStatus.Fail => ConsoleColor.Red,
            _ => ConsoleColor.DarkGray
        };
    var label = isIgnored ? "Warn·已忽略" : r.Status.ToString();
    WriteColored($"[{label,-4}] {r.Name} : {r.Summary}", color);
    if (!isIgnored && r.Status is CheckStatus.Warn or CheckStatus.Fail)
    {
        var advice = Remediation.For(r);
        if (advice is not null)
            WriteColored($"  └ 建议：{advice.Summary}", ConsoleColor.DarkGray);
    }
});
sw.Stop();

var overall = Verdicts.GetOverall(results, ignoredIds);
var score = Verdicts.ComputeScore(results, ignoredIds);

if (jsonOut)
{
    var opts = new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };
    opts.Converters.Add(new JsonStringEnumConverter());
    Console.WriteLine(JsonSerializer.Serialize(results, opts));
}
else
{
    Console.WriteLine();
    WriteColored($"用时 {sw.Elapsed.TotalSeconds:F1} 秒 · 健康分：{score}/100", ConsoleColor.Cyan);
    switch (overall)
    {
        case Overall.Green:
            WriteColored("综合结论：✔ 环境良好", ConsoleColor.Green);
            break;
        case Overall.Yellow:
            WriteColored("综合结论：⚠ 存在风险", ConsoleColor.Yellow);
            break;
        case Overall.Red:
            WriteColored("综合结论：✖ 高风险", ConsoleColor.Red);
            break;
    }
}

if (!noLaunch && !jsonOut)
{
    var shouldLaunch = overall == Overall.Green;
    if (!shouldLaunch)
    {
        Console.Write($"检测到风险项，是否仍要启动 {targetDisplay}？(y/N) ");
        var ans = Console.ReadLine()?.Trim() ?? "";
        shouldLaunch = ans.Equals("y", StringComparison.OrdinalIgnoreCase) ||
                       ans.Equals("yes", StringComparison.OrdinalIgnoreCase);
    }

    if (shouldLaunch)
    {
        var restartDesktop = false;
        if (target == LaunchTarget.Desktop && platform.IsClaudeDesktopRunning())
        {
            Console.Write("桌面版已在运行，是否重启以应用当前网络环境？(y/N) ");
            var rAns = Console.ReadLine()?.Trim() ?? "";
            restartDesktop = rAns.Equals("y", StringComparison.OrdinalIgnoreCase) ||
                             rAns.Equals("yes", StringComparison.OrdinalIgnoreCase);
        }

        var workDir = ResolveWorkDir(cfg, state);
        var proxyInfo = runner.GetProxyInfo(cfg, target);
        var launchRes = Launcher.LaunchTarget(platform, cfg, target, workDir, proxyInfo, restartDesktop);
        WriteColored(launchRes.Message, launchRes.Ok ? ConsoleColor.Green : ConsoleColor.Red);
    }
}

return overall switch
{
    Overall.Green => 0,
    Overall.Yellow => 1,
    _ => 2
};

static LaunchTarget ResolveTarget(string? arg, string? stateTarget, string? cfgTarget)
{
    var raw = !string.IsNullOrWhiteSpace(arg) ? arg
        : !string.IsNullOrWhiteSpace(stateTarget) ? stateTarget
        : cfgTarget;
    return string.Equals(raw?.Trim(), "code", StringComparison.OrdinalIgnoreCase)
        ? LaunchTarget.Code
        : LaunchTarget.Desktop;
}

static string ResolveWorkDir(AppConfig cfg, AppState state)
{
    if (!string.IsNullOrWhiteSpace(cfg.WorkDir) && Directory.Exists(cfg.WorkDir))
        return cfg.WorkDir;
    if (!string.IsNullOrWhiteSpace(state.WorkDir) && Directory.Exists(state.WorkDir))
        return state.WorkDir;
    return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
}

static void WriteColored(string text, ConsoleColor color)
{
    var prev = Console.ForegroundColor;
    Console.ForegroundColor = color;
    Console.WriteLine(text);
    Console.ForegroundColor = prev;
}
