using NetPreflight.Core.Models;
using NetPreflight.Core.Platform;

namespace NetPreflight.Core;

public static class Launcher
{
    public static LaunchResult LaunchTarget(
        IPlatform platform,
        AppConfig config,
        LaunchTarget target,
        string? workDir,
        ProxyInfo? proxyInfo,
        bool restartDesktop = false)
    {
        if (target == Models.LaunchTarget.Code)
        {
            var claudePath = platform.FindClaudeCode(config.ClaudeCommand ?? "claude");
            if (string.IsNullOrWhiteSpace(claudePath))
            {
                return new LaunchResult(false,
                    "未找到 claude。请先安装 Claude Code（npm i -g @anthropic-ai/claude-code 或运行官方安装脚本）。");
            }

            var inject = proxyInfo is not null && proxyInfo.Inject ? proxyInfo.Effective : null;
            return platform.LaunchClaudeCode(
                claudePath,
                config.ClaudeArgs ?? "",
                workDir ?? "",
                inject,
                config.UseWindowsTerminal ?? true);
        }

        var desktopApp = platform.FindClaudeDesktop(config.ClaudeDesktopPath);
        if (desktopApp is null)
        {
            return new LaunchResult(false,
                "未找到 Claude 桌面版。请从 https://claude.ai/download 安装，或在 config.json 的 claudeDesktopPath 中指定路径。");
        }

        return platform.LaunchClaudeDesktop(desktopApp, restartDesktop);
    }
}
