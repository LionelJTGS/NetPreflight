using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;
using System.Text;
using System.Text.RegularExpressions;

namespace NetPreflight.Core.Platform;

[SupportedOSPlatform("macos")]
public sealed partial class MacPlatform : IPlatform
{
    [GeneratedRegex(@"^(?<key>[A-Za-z0-9_]+)\s*:\s*(?<val>.+)$")]
    private static partial Regex ScutilLineRegex();

    public string DataDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        "Library", "Application Support", "NetPreflight");

    public (bool Enabled, string Raw) GetSystemProxy()
    {
        try
        {
            var output = RunCommand("/usr/sbin/scutil", ["--proxy"], 3000);
            if (string.IsNullOrWhiteSpace(output)) return (false, "");

            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in output.Split('\n'))
            {
                var m = ScutilLineRegex().Match(line.Trim());
                if (m.Success)
                    map[m.Groups["key"].Value] = m.Groups["val"].Value.Trim();
            }

            static bool IsOne(Dictionary<string, string> d, string key) =>
                d.TryGetValue(key, out var v) && v == "1";

            var parts = new List<string>();
            if (IsOne(map, "HTTPSEnable") && map.TryGetValue("HTTPSProxy", out var httpsHost) &&
                map.TryGetValue("HTTPSPort", out var httpsPort) && !string.IsNullOrWhiteSpace(httpsHost))
            {
                parts.Add($"https={httpsHost}:{httpsPort}");
            }
            if (IsOne(map, "HTTPEnable") && map.TryGetValue("HTTPProxy", out var httpHost) &&
                map.TryGetValue("HTTPPort", out var httpPort) && !string.IsNullOrWhiteSpace(httpHost))
            {
                parts.Add($"http={httpHost}:{httpPort}");
            }
            if (IsOne(map, "SOCKSEnable") && map.TryGetValue("SOCKSProxy", out var socksHost) &&
                map.TryGetValue("SOCKSPort", out var socksPort) && !string.IsNullOrWhiteSpace(socksHost))
            {
                parts.Add($"socks={socksHost}:{socksPort}");
            }

            if (parts.Count > 0)
                return (true, string.Join(";", parts));
        }
        catch
        {
            // 忽略
        }
        return (false, "");
    }

    public LocaleSnapshot GetLocale()
    {
        var offsetSec = (int)Math.Round(TimeZoneInfo.Local.GetUtcOffset(DateTime.Now).TotalSeconds);
        var appleLocale = (RunCommand("/usr/bin/defaults", ["read", "-g", "AppleLocale"], 2000) ?? "").Trim();
        var appleLangs = (RunCommand("/usr/bin/defaults", ["read", "-g", "AppleLanguages"], 2000) ?? "").Trim();

        var region = "";
        if (!string.IsNullOrWhiteSpace(appleLocale))
        {
            var basePart = appleLocale.Split('@')[0];
            var underIdx = basePart.LastIndexOf('_');
            if (underIdx >= 0 && underIdx < basePart.Length - 1)
                region = basePart[(underIdx + 1)..].Trim().ToUpperInvariant();
        }

        if (string.IsNullOrEmpty(region))
        {
            try
            {
                region = new RegionInfo(CultureInfo.CurrentCulture.Name).TwoLetterISORegionName;
            }
            catch
            {
                // 忽略
            }
        }

        var extra = $"AppleLocale: {appleLocale}\r\nAppleLanguages: {appleLangs.Replace('\n', ' ')}\r\n时区: {TimeZoneInfo.Local.Id}";
        return new LocaleSnapshot(offsetSec, region, region, extra);
    }

    public DesktopApp? FindClaudeDesktop(string? manualPath)
    {
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(manualPath))
            candidates.Add(manualPath.Trim());
        candidates.Add("/Applications/Claude.app");
        candidates.Add(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Applications", "Claude.app"));

        foreach (var path in candidates)
        {
            try
            {
                if (Directory.Exists(path) || File.Exists(path))
                    return new DesktopApp("app", path, path);
            }
            catch
            {
                // 继续
            }
        }
        return null;
    }

    public bool IsClaudeDesktopRunning()
    {
        try
        {
            var psi = new ProcessStartInfo("/usr/bin/pgrep")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("-x");
            psi.ArgumentList.Add("Claude");
            using var proc = Process.Start(psi);
            if (proc is null) return false;
            proc.WaitForExit(2000);
            return proc.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    public LaunchResult LaunchClaudeDesktop(DesktopApp app, bool restart)
    {
        if (restart)
        {
            RunCommand("/usr/bin/osascript", ["-e", "quit app \"Claude\""], 3000);
            Thread.Sleep(2000);
            if (IsClaudeDesktopRunning())
                RunCommand("/usr/bin/pkill", ["-x", "Claude"], 2000);
        }

        try
        {
            var psi = new ProcessStartInfo("/usr/bin/open")
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("-a");
            psi.ArgumentList.Add(app.Value);
            Process.Start(psi);
            return new LaunchResult(true, $"已启动 Claude 桌面版（{app.Display}）");
        }
        catch (Exception ex)
        {
            return new LaunchResult(false, $"启动 Claude 桌面版失败：{ex.Message}");
        }
    }

    public string? FindClaudeCode(string command)
    {
        var cmd = string.IsNullOrWhiteSpace(command) ? "claude" : command.Trim();
        if (cmd.Contains('/'))
            return File.Exists(cmd) ? cmd : null;

        var zshPath = RunCommand("/bin/zsh", ["-lc", $"command -v '{cmd.Replace("'", "'\\''")}'"], 3000)?.Trim();
        if (!string.IsNullOrWhiteSpace(zshPath) && File.Exists(zshPath))
            return zshPath;

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var fallbacks = new[]
        {
            Path.Combine(home, ".local", "bin", cmd),
            $"/opt/homebrew/bin/{cmd}",
            $"/usr/local/bin/{cmd}"
        };

        return fallbacks.FirstOrDefault(File.Exists);
    }

    public LaunchResult LaunchClaudeCode(
        string claudePath,
        string args,
        string workDir,
        string? injectProxy,
        bool useWindowsTerminal)
    {
        var effectiveDir = !string.IsNullOrWhiteSpace(workDir) && Directory.Exists(workDir)
            ? workDir
            : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        var shellParts = new List<string> { $"cd {EscapeSingleQuote(effectiveDir)}" };
        if (!string.IsNullOrWhiteSpace(injectProxy))
        {
            var safeProxy = EscapeSingleQuote(injectProxy.Trim());
            shellParts.Add($"export HTTPS_PROXY={safeProxy} HTTP_PROXY={safeProxy}");
        }

        var cmdInvocation = string.IsNullOrWhiteSpace(args)
            ? EscapeSingleQuote(claudePath)
            : $"{EscapeSingleQuote(claudePath)} {args.Trim()}";
        shellParts.Add(cmdInvocation);
        var shellCmd = string.Join(" && ", shellParts);

        var escapedForAppleScript = shellCmd.Replace("\\", "\\\\").Replace("\"", "\\\"");
        try
        {
            var psi = new ProcessStartInfo("/usr/bin/osascript")
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("-e");
            psi.ArgumentList.Add($"tell application \"Terminal\" to do script \"{escapedForAppleScript}\"");
            psi.ArgumentList.Add("-e");
            psi.ArgumentList.Add("tell application \"Terminal\" to activate");
            Process.Start(psi);
            return new LaunchResult(true, $"已在 Terminal 启动 Claude Code（工作目录：{effectiveDir}）");
        }
        catch (Exception ex)
        {
            return new LaunchResult(false, $"启动 Claude Code 失败：{ex.Message}");
        }
    }

    public void OpenFile(string path)
    {
        try
        {
            var psi = new ProcessStartInfo("/usr/bin/open") { UseShellExecute = false, CreateNoWindow = true };
            psi.ArgumentList.Add(path);
            Process.Start(psi);
        }
        catch
        {
            // 忽略
        }
    }

    public bool OpenSystemSettings(AdviceAction action)
    {
        var target = action switch
        {
            AdviceAction.OpenTimeSettings => "x-apple.systempreferences:com.apple.Date-Time-Settings.extension",
            AdviceAction.OpenRegionSettings => "x-apple.systempreferences:com.apple.Localization-Settings.extension",
            _ => null
        };
        if (string.IsNullOrEmpty(target)) return false;

        try
        {
            var psi = new ProcessStartInfo("/usr/bin/open") { UseShellExecute = false, CreateNoWindow = true };
            psi.ArgumentList.Add(target);
            Process.Start(psi);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string EscapeSingleQuote(string value) =>
        "'" + value.Replace("'", "'\\''") + "'";

    private static string? RunCommand(string fileName, IReadOnlyList<string> args, int timeoutMs)
    {
        try
        {
            var psi = new ProcessStartInfo(fileName)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8
            };
            foreach (var a in args) psi.ArgumentList.Add(a);

            using var proc = Process.Start(psi);
            if (proc is null) return null;
            var outTask = proc.StandardOutput.ReadToEndAsync();
            if (!proc.WaitForExit(timeoutMs))
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                return null;
            }
            return outTask.GetAwaiter().GetResult();
        }
        catch
        {
            return null;
        }
    }
}
