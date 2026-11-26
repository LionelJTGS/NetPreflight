using NetPreflight.Core.Models;

namespace NetPreflight.Core;

public enum AdviceAction
{
    None,
    OpenTimeSettings,
    OpenRegionSettings,
    OpenConfig
}

public sealed record CheckAdvice(
    string Summary,
    AdviceAction Action = AdviceAction.None,
    string? ActionLabel = null);

public static class Remediation
{
    public static CheckAdvice? For(CheckResult result)
    {
        if (result.Status is not (CheckStatus.Warn or CheckStatus.Fail))
            return null;

        return result.Id.ToLowerInvariant() switch
        {
            "proxy" => new CheckAdvice(
                result.Summary.Contains("SOCKS", StringComparison.OrdinalIgnoreCase)
                    ? "桌面版不支持纯 SOCKS 系统代理，请在代理客户端开启 HTTP 混合端口或 TUN 模式。"
                    : "检查系统 HTTP 代理或环境变量 HTTPS_PROXY / HTTP_PROXY 是否正确指向可用节点。",
                AdviceAction.OpenConfig,
                "打开配置"),

            "ip" => result.Status == CheckStatus.Fail
                ? new CheckAdvice("出口 IP 探测失败，请确认代理客户端已启动且当前节点连通正常。")
                : new CheckAdvice("检测到规则分流（Claude 流量与通用流量出口不同），建议确认分流规则是否覆盖全部 Anthropic 域名或临时切换全局模式。"),

            "region" => result.Status == CheckStatus.Fail
                ? new CheckAdvice(
                    "当前节点地区不受支持，请在代理客户端切换至美国、日本、新加坡、英国等支持地区节点。",
                    AdviceAction.OpenConfig,
                    "检查配置")
                : new CheckAdvice("多个 IP 数据库返回的地区不完全一致，建议更换归属清晰的支持地区节点后再试。"),

            "iptype" => result.Status == CheckStatus.Fail
                ? new CheckAdvice("当前出口被标记为 Tor 或高风险滥用地址，极易触发封号或验证，请立即更换节点。")
                : new CheckAdvice("当前为数据中心 / 代理段 IP，一般可正常使用；若频繁遇到验证可换用住宅或原生节点。"),

            "risk" => result.Status == CheckStatus.Fail
                ? new CheckAdvice("当前 IP 风险评分过高，建议立即切换到低风险节点后再启动 Claude。")
                : new CheckAdvice("IP 风险评分偏高，可考虑切换更少共享或更干净的出口节点。"),

            "locale" => BuildLocaleAdvice(result.Summary),

            "dns" => result.Status == CheckStatus.Fail
                ? new CheckAdvice("检测到国内 DNS 泄漏，请在代理客户端开启 TUN 模式、Fake-IP 或远程 DNS 解析。")
                : new CheckAdvice("DNS 解析地区与出口 IP 地区不完全一致，建议启用远程 DNS 解析避免分流错配。"),

            "history" => new CheckAdvice("近期出口 IP 切换较频繁，建议固定单一国家与常用节点以降低风控概率。"),

            "conn" => result.Status == CheckStatus.Fail
                ? new CheckAdvice("无法连接 Anthropic 服务，请检查节点可用性、本地端口及防火墙设置后重试。")
                : new CheckAdvice("服务响应延迟偏高或官网探测异常，建议更换延迟更低的节点。"),

            "webrtc" => result.Status == CheckStatus.Fail
                ? new CheckAdvice(
                    "检测到 WebRTC/UDP 出口暴露且位于不支持地区，请在代理客户端开启 TUN/UDP 转发，或在浏览器禁用 WebRTC。",
                    AdviceAction.OpenConfig,
                    "查看 WebRTC 配置")
                : new CheckAdvice("检测到 UDP/STUN 出口与 TCP 出口不一致，建议开启代理客户端的 UDP 转发或 TUN 模式。"),

            _ => null
        };
    }

    private static CheckAdvice BuildLocaleAdvice(string summary)
    {
        var tzDiff = summary.Contains("时区", StringComparison.Ordinal);
        var regionDiff = summary.Contains("区域", StringComparison.Ordinal) ||
                         summary.Contains("语言", StringComparison.Ordinal);

        if (tzDiff && regionDiff)
        {
            return new CheckAdvice(
                "系统时区与区域/语言均存在潜在风险，建议将系统时区与出口一致化，并将系统区域设为支持地区。",
                AdviceAction.OpenTimeSettings,
                "打开时间设置");
        }

        if (tzDiff)
        {
            return new CheckAdvice(
                "将系统时区调整为与出口节点一致，可减少网页端时区指纹差异。",
                AdviceAction.OpenTimeSettings,
                "打开时间设置");
        }

        return new CheckAdvice(
            "建议在系统设置中将国家或地区调整为支持地区（如美国），避免客户端读取受限区域设置。",
            AdviceAction.OpenRegionSettings,
            "打开区域设置");
    }
}
