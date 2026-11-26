using NetPreflight.Core.Net;

namespace NetPreflight.Core;

public enum MonitorAlertKind
{
    None,
    CountryChanged,
    IpChanged,
    ConnectionLost,
    UnsupportedCountry
}

public sealed record MonitorAlert(
    MonitorAlertKind Kind,
    string Title,
    string Message,
    string? PreviousCountry,
    string? CurrentCountry,
    string? PreviousIp,
    string? CurrentIp,
    bool IsSevere);

public static class MonitorDecision
{
    public static MonitorAlert? Evaluate(
        QuickProbeResult probe,
        string? prevIp,
        string? prevCountry,
        IReadOnlyCollection<string> unsupportedCountries)
    {
        if (!probe.Ok || string.IsNullOrWhiteSpace(probe.Ip))
        {
            if (string.IsNullOrWhiteSpace(prevIp))
                return null;

            return new MonitorAlert(
                MonitorAlertKind.ConnectionLost,
                "网络连接中断",
                string.IsNullOrWhiteSpace(probe.Error)
                    ? "后台监测检测到 Claude 服务当前不可达，请检查代理或节点连接。"
                    : $"后台监测检测到网络不可达（{probe.Error}）。",
                prevCountry,
                null,
                prevIp,
                null,
                IsSevere: true);
        }

        var prevIpNorm = prevIp?.Trim() ?? "";
        var prevCcNorm = prevCountry?.Trim().ToUpperInvariant() ?? "";
        var currIp = probe.Ip.Trim();
        var currCc = probe.CountryCode.Trim().ToUpperInvariant();

        if (string.IsNullOrEmpty(prevIpNorm) && string.IsNullOrEmpty(prevCcNorm))
            return null;

        var sameIp = !string.IsNullOrEmpty(prevIpNorm) &&
                     string.Equals(currIp, prevIpNorm, StringComparison.OrdinalIgnoreCase);
        var sameCountry = !string.IsNullOrEmpty(prevCcNorm) &&
                          string.Equals(currCc, prevCcNorm, StringComparison.OrdinalIgnoreCase);

        var isUnsupported = !string.IsNullOrEmpty(currCc) &&
                            unsupportedCountries.Any(c => string.Equals(c?.Trim(), currCc, StringComparison.OrdinalIgnoreCase));

        if (isUnsupported && (!sameCountry || !sameIp))
        {
            return new MonitorAlert(
                MonitorAlertKind.UnsupportedCountry,
                "出口切换至不支持地区",
                $"当前出口已变为 {currCc}（{currIp}），该地区暂不受 Claude 支持，请立即切换节点。",
                string.IsNullOrEmpty(prevCcNorm) ? null : prevCcNorm,
                currCc,
                string.IsNullOrEmpty(prevIpNorm) ? null : prevIpNorm,
                currIp,
                IsSevere: true);
        }

        if (!string.IsNullOrEmpty(prevCcNorm) && !string.IsNullOrEmpty(currCc) && !sameCountry)
        {
            return new MonitorAlert(
                MonitorAlertKind.CountryChanged,
                "出口国家已切换",
                $"节点出口由 {prevCcNorm} 切换为 {currCc}（IP: {currIp}）。",
                prevCcNorm,
                currCc,
                string.IsNullOrEmpty(prevIpNorm) ? null : prevIpNorm,
                currIp,
                IsSevere: false);
        }

        if (!string.IsNullOrEmpty(prevIpNorm) && !sameIp)
        {
            var regionSuffix = string.IsNullOrEmpty(currCc) ? "" : $"（{currCc}）";
            return new MonitorAlert(
                MonitorAlertKind.IpChanged,
                "出口 IP 已变更",
                $"出口 IP 由 {prevIpNorm} 变更为 {currIp}{regionSuffix}。",
                string.IsNullOrEmpty(prevCcNorm) ? null : prevCcNorm,
                string.IsNullOrEmpty(currCc) ? null : currCc,
                prevIpNorm,
                currIp,
                IsSevere: false);
        }

        return null;
    }
}
