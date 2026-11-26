using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace NetPreflight.Core.Platform;

[SupportedOSPlatform("windows")]
public sealed partial class WindowsPlatform : IPlatform
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetUserDefaultGeoName(char[] geoName, int geoNameCount);

    [GeneratedRegex(@"AnthropicClaude|WindowsApps\\Claude|\\Claude\\", RegexOptions.IgnoreCase)]
    private static partial Regex DesktopPathRegex();

    [GeneratedRegex(@"^Claude(\s|$|-)", RegexOptions.IgnoreCase)]
    private static partial Regex DesktopWindowTitleRegex();

    public string DataDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "ClaudePreflight");

    public (bool Enabled, string Raw) GetSystemProxy()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Internet Settings");
            if (key is null) return (false, "");

            var enableVal = key.GetValue("ProxyEnable");
            var enabled = enableVal is int i && i == 1;
            var raw = key.GetValue("ProxyServer") as string ?? "";
            if (enabled && !string.IsNullOrWhiteSpace(raw))
                return (true, raw);
        }
        catch
        {
            // 忽略注册表读取异常
        }
        return (false, "");
    }

    public LocaleSnapshot GetLocale()
    {
        var offsetSec = (int)Math.Round(TimeZoneInfo.Local.GetUtcOffset(DateTime.Now).TotalSeconds);
        var cultureName = CultureInfo.CurrentCulture.Name;
        var uiCultureName = CultureInfo.CurrentUICulture.Name;

        var cultureRegion = "";
        try
        {
            cultureRegion = new RegionInfo(cultureName).TwoLetterISORegionName;
        }
        catch
        {
            var dash = cultureName.LastIndexOf('-');
            if (dash >= 0 && cultureName.Length - dash - 1 == 2)
                cultureRegion = cultureName[(dash + 1)..].ToUpperInvariant();
        }

        var homeRegion = "";
        try
        {
            var buf = new char[16];
            var len = GetUserDefaultGeoName(buf, buf.Length);
            if (len > 1)
            {
                var geo = new string(buf, 0, len - 1).Trim('\0').Trim();
                if (geo.Length == 2 && char.IsLetter(geo[0]) && char.IsLetter(geo[1]))
                    homeRegion = geo.ToUpperInvariant();
            }
        }
        catch
        {
            // 旧系统不支持 GetUserDefaultGeoName 时回退
        }

        if (string.IsNullOrEmpty(homeRegion))
        {
            try
            {
                homeRegion = RegionInfo.CurrentRegion.TwoLetterISORegionName;
            }
            catch
            {
                // 忽略
            }
        }

        var extra = $"CurrentCulture: {cultureName}\r\nCurrentUICulture: {uiCultureName}\r\n时区: {TimeZoneInfo.Local.Id}";
        return new LocaleSnapshot(offsetSec, cultureRegion, homeRegion, extra);
    }

    public DesktopApp? FindClaudeDesktop(string? manualPath)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(manualPath))
            {
                var p = manualPath.Trim();
                if (File.Exists(p))
                {
                    var kind = p.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? "lnk" : "exe";
                    return new DesktopApp(kind, p, p);
                }
            }
        }
        catch
        {
            // 继续尝试其他途径
        }

        try
        {
            var squirrel = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AnthropicClaude",
                "claude.exe");
            if (File.Exists(squirrel))
                return new DesktopApp("exe", squirrel, squirrel);
        }
        catch
        {
            // 继续
        }

        try
        {
            var app = FindStartAppViaPowerShell();
            if (app is not null) return app;
        }
        catch
        {
            // 继续
        }

        var startDirs = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                @"Microsoft\Windows\Start Menu\Programs"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                @"Microsoft\Windows\Start Menu\Programs")
        };

        foreach (var dir in startDirs)
        {
            var lnk = FindClaudeLnkSafe(dir);
            if (lnk is not null)
                return new DesktopApp("lnk", lnk, lnk);
        }

        return null;
    }

    private static DesktopApp? FindStartAppViaPowerShell()
    {
        const string script =
            "$apps = @(Get-StartApps -ErrorAction SilentlyContinue); " +
            "$a = $apps | Where-Object { $_.Name -eq 'Claude' } | Select-Object -First 1; " +
            "if (-not $a) { $a = $apps | Where-Object { $_.Name -like 'Claude*' -and $_.Name -notmatch '(?i)Code' } | Select-Object -First 1 }; " +
            "if ($a) { $a | Select-Object Name, AppID | ConvertTo-Json -Compress }";

        var psi = new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8
        };
        psi.ArgumentList.Add("-NoProfile");
        psi.ArgumentList.Add("-Command");
        psi.ArgumentList.Add(script);

        using var proc = Process.Start(psi);
        if (proc is null) return null;

        var stdoutTask = proc.StandardOutput.ReadToEndAsync();
        if (!proc.WaitForExit(5000))
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
            return null;
        }

        var json = stdoutTask.GetAwaiter().GetResult().Trim();
        if (string.IsNullOrWhiteSpace(json) || !json.StartsWith('{')) return null;

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var name = root.TryGetProperty("Name", out var nProp) ? nProp.GetString() : "Claude";
        var appId = root.TryGetProperty("AppID", out var idProp) ? idProp.GetString() : null;
        if (string.IsNullOrWhiteSpace(appId)) return null;

        return new DesktopApp("aumid", appId, $"{name} ({appId})");
    }

    private static string? FindClaudeLnkSafe(string rootDir)
    {
        if (!Directory.Exists(rootDir)) return null;
        var stack = new Stack<string>();
        stack.Push(rootDir);

        while (stack.Count > 0)
        {
            var current = stack.Pop();
            try
            {
                foreach (var file in Directory.EnumerateFiles(current, "Claude*.lnk"))
                {
                    var name = Path.GetFileName(file);
                    if (!name.Contains("Code", StringComparison.OrdinalIgnoreCase))
                        return file;
                }
            }
            catch
            {
                // 跳过无权访问的目录
            }

            try
            {
                foreach (var sub in Directory.EnumerateDirectories(current))
                    stack.Push(sub);
            }
            catch
            {
                // 跳过无权访问的子目录
            }
        }
        return null;
    }

    private static List<Process> GetDesktopProcesses()
    {
        var list = new List<Process>();
        foreach (var p in Process.GetProcessesByName("claude"))
        {
            var matched = false;
            try
            {
                var path = p.MainModule?.FileName;
                if (!string.IsNullOrWhiteSpace(path))
                {
                    if (DesktopPathRegex().IsMatch(path))
                        matched = true;
                }
                else if (DesktopWindowTitleRegex().IsMatch(p.MainWindowTitle))
                {
                    matched = true;
                }
            }
            catch
            {
                try
                {
                    if (DesktopWindowTitleRegex().IsMatch(p.MainWindowTitle))
                        matched = true;
                }
                catch
                {
                    // 忽略无权访问的进程
                }
            }

            if (matched)
                list.Add(p);
            else
                p.Dispose();
        }
        return list;
    }

    public bool IsClaudeDesktopRunning()
    {
        var procs = GetDesktopProcesses();
        var running = procs.Count > 0;
        foreach (var p in procs) p.Dispose();
        return running;
    }

    public LaunchResult LaunchClaudeDesktop(DesktopApp app, bool restart)
    {
        if (restart)
        {
            var procs = GetDesktopProcesses();
            foreach (var p in procs)
            {
                try { p.Kill(entireProcessTree: true); } catch { }
                finally { p.Dispose(); }
            }
            Thread.Sleep(1500);
        }

        try
        {
            if (app.Kind == "aumid")
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"shell:AppsFolder\\{app.Value}")
                {
                    UseShellExecute = true
                });
            }
            else
            {
                Process.Start(new ProcessStartInfo(app.Value)
                {
                    UseShellExecute = true
                });
            }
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
        if (cmd.Contains('\\') || cmd.Contains('/'))
            return File.Exists(cmd) ? Path.GetFullPath(cmd) : null;

        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        var pathExtRaw = Environment.GetEnvironmentVariable("PATHEXT") ?? ".COM;.EXE;.BAT;.CMD";
        var exts = pathExtRaw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var hasExt = Path.HasExtension(cmd);
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                if (!Directory.Exists(dir)) continue;
                if (hasExt)
                {
                    var candidate = Path.Combine(dir, cmd);
                    if (File.Exists(candidate)) return candidate;
                }
                else
                {
                    foreach (var ext in exts)
                    {
                        var candidate = Path.Combine(dir, cmd + ext);
                        if (File.Exists(candidate)) return candidate;
                    }
                    var plain = Path.Combine(dir, cmd);
                    if (File.Exists(plain)) return plain;
                }
            }
            catch
            {
                // 跳过无效 PATH 项
            }
        }

        var localFallback = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".local", "bin", "claude.exe");
        return File.Exists(localFallback) ? localFallback : null;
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

        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(injectProxy))
        {
            var safeProxy = injectProxy.Replace("\"", "").Replace(";", "");
            parts.Add($"set \"HTTPS_PROXY={safeProxy}\"");
            parts.Add($"set \"HTTP_PROXY={safeProxy}\"");
        }

        var invocation = string.IsNullOrWhiteSpace(args)
            ? $"\"{claudePath}\""
            : $"\"{claudePath}\" {args.Trim()}";
        parts.Add(invocation);
        var cmdStr = string.Join(" && ", parts);

        try
        {
            var wtPath = useWindowsTerminal ? FindOnPath("wt.exe") : null;
            if (!string.IsNullOrWhiteSpace(wtPath))
            {
                Process.Start(new ProcessStartInfo(wtPath, $"-w new new-tab -d \"{effectiveDir}\" cmd /k {cmdStr}")
                {
                    UseShellExecute = true
                });
            }
            else
            {
                Process.Start(new ProcessStartInfo("cmd.exe", $"/k {cmdStr}")
                {
                    WorkingDirectory = effectiveDir,
                    UseShellExecute = true
                });
            }
            return new LaunchResult(true, $"已启动 Claude Code（工作目录：{effectiveDir}）");
        }
        catch (Exception ex)
        {
            return new LaunchResult(false, $"启动 Claude Code 失败：{ex.Message}");
        }
    }

    private static string? FindOnPath(string fileName)
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                var p = Path.Combine(dir, fileName);
                if (File.Exists(p)) return p;
            }
            catch
            {
                // 忽略
            }
        }
        return null;
    }

    public void OpenFile(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch
        {
            // 忽略打开失败
        }
    }

    public bool OpenSystemSettings(AdviceAction action)
    {
        var uri = action switch
        {
            AdviceAction.OpenTimeSettings => "ms-settings:dateandtime",
            AdviceAction.OpenRegionSettings => "ms-settings:regionformatting",
            _ => null
        };
        if (string.IsNullOrEmpty(uri)) return false;

        try
        {
            Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
            return true;
        }
        catch
        {
            return false;
        }
    }
}
