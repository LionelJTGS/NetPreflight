using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;
using NetPreflight.Core.Models;
using NetPreflight.Core.Storage;

namespace NetPreflight.Core;

public sealed record ProxyCheckNode(string? IsoCode, string? Proxy, string? Type, double? Risk, string? Asn);

public static class Verdicts
{
    public static Overall GetOverall(IEnumerable<CheckResult> results) =>
        GetOverall(results, null);

    public static Overall GetOverall(IEnumerable<CheckResult> results, IReadOnlyCollection<string>? ignoredIds)
    {
        var list = results as IReadOnlyCollection<CheckResult> ?? results.ToList();
        var ignored = ignoredIds is { Count: > 0 }
            ? new HashSet<string>(ignoredIds, StringComparer.OrdinalIgnoreCase)
            : null;

        if (list.Any(r => r.Status == CheckStatus.Fail)) return Overall.Red;
        if (list.Any(r => r.Status == CheckStatus.Warn && (ignored is null || !ignored.Contains(r.Id))))
            return Overall.Yellow;
        return Overall.Green;
    }

    public static int ComputeScore(IEnumerable<CheckResult> results, IReadOnlyCollection<string>? ignoredIds = null)
    {
        var list = results as IReadOnlyCollection<CheckResult> ?? results.ToList();
        var ignored = ignoredIds is { Count: > 0 }
            ? new HashSet<string>(ignoredIds, StringComparer.OrdinalIgnoreCase)
            : null;

        var fails = 0;
        var warns = 0;
        var skips = 0;
        foreach (var r in list)
        {
            if (r.Status == CheckStatus.Fail)
                fails++;
            else if (r.Status == CheckStatus.Warn && (ignored is null || !ignored.Contains(r.Id)))
                warns++;
            else if (r.Status == CheckStatus.Skip)
                skips++;
        }

        var score = Math.Clamp(100 - 25 * fails - 8 * warns - 2 * skips, 0, 100);
        if (fails > 0) return Math.Min(score, 59);
        if (warns > 0) return Math.Min(score, 89);
        return Math.Max(score, 90);
    }

    public static string GradeFor(int score) =>
        score >= 95 ? "S" : score >= 85 ? "A" : score >= 70 ? "B" : score >= 60 ? "C" : "D";

    public static string? NormalizeProxyServer(string? proxyServer)
    {
        if (string.IsNullOrWhiteSpace(proxyServer)) return null;
        var s = proxyServer.Trim();

        if (s.Contains('='))
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in s.Split(';'))
            {
                var item = entry.Trim();
                var eqIdx = item.IndexOf('=');
                if (eqIdx > 0 && eqIdx < item.Length - 1)
                {
                    var key = item[..eqIdx].Trim();
                    var val = item[(eqIdx + 1)..].Trim();
                    if (!string.IsNullOrEmpty(key) && !string.IsNullOrEmpty(val))
                        map[key] = val;
                }
            }

            string? picked = null;
            if (map.TryGetValue("https", out var httpsVal) && !string.IsNullOrWhiteSpace(httpsVal))
                picked = httpsVal;
            else if (map.TryGetValue("http", out var httpVal) && !string.IsNullOrWhiteSpace(httpVal))
                picked = httpVal;
            else
                return null;

            if (picked.StartsWith("socks", StringComparison.OrdinalIgnoreCase)) return null;
            if (Regex.IsMatch(picked, @"^[a-zA-Z][a-zA-Z0-9+\-.]*://")) return picked;
            return $"http://{picked}";
        }

        if (s.StartsWith("socks", StringComparison.OrdinalIgnoreCase)) return null;
        if (Regex.IsMatch(s, @"^[a-zA-Z][a-zA-Z0-9+\-.]*://")) return s;
        return $"http://{s}";
    }

    public static ProxyInfo ResolveEffectiveProxy(
        string? target,
        string? envProxy,
        bool systemEnabled,
        string? systemRaw,
        bool injectSystemProxy)
    {
        var resolvedTarget = string.Equals(target, "code", StringComparison.OrdinalIgnoreCase) ? "code" : "desktop";
        var envTrim = string.IsNullOrWhiteSpace(envProxy) ? null : envProxy.Trim();
        var sysTrim = string.IsNullOrWhiteSpace(systemRaw) ? "" : systemRaw.Trim();
        var sysNormalized = systemEnabled && !string.IsNullOrWhiteSpace(sysTrim)
            ? NormalizeProxyServer(sysTrim)
            : null;

        string? effective = null;
        var source = "none";
        var inject = false;
        var socksUnsupported = false;

        if (resolvedTarget == "desktop")
        {
            if (systemEnabled && !string.IsNullOrWhiteSpace(sysTrim))
            {
                if (!string.IsNullOrWhiteSpace(sysNormalized))
                {
                    effective = sysNormalized;
                    source = "system";
                }
                else if (sysTrim.Contains("socks", StringComparison.OrdinalIgnoreCase))
                {
                    socksUnsupported = true;
                }
            }
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(envTrim))
            {
                source = "env";
                if (envTrim.StartsWith("socks", StringComparison.OrdinalIgnoreCase))
                {
                    effective = null;
                    socksUnsupported = true;
                }
                else
                {
                    effective = NormalizeProxyServer(envTrim);
                    if (effective is null) socksUnsupported = true;
                }
            }
            else if (injectSystemProxy && systemEnabled)
            {
                if (!string.IsNullOrWhiteSpace(sysNormalized))
                {
                    effective = sysNormalized;
                    source = "system";
                    inject = true;
                }
                else if (sysTrim.Contains("socks", StringComparison.OrdinalIgnoreCase))
                {
                    socksUnsupported = true;
                }
            }
        }

        return new ProxyInfo(
            resolvedTarget,
            envTrim,
            systemEnabled,
            sysTrim,
            sysNormalized,
            effective,
            source,
            inject,
            socksUnsupported);
    }

    public static bool IsFakeIp(string? ip)
    {
        if (string.IsNullOrWhiteSpace(ip)) return false;
        if (!IPAddress.TryParse(ip.Trim(), out var addr)) return false;
        if (addr.AddressFamily != AddressFamily.InterNetwork) return false;
        var bytes = addr.GetAddressBytes();
        return bytes[0] == 198 && (bytes[1] == 18 || bytes[1] == 19);
    }

    public static ProxyCheckNode? ParseProxyCheckNode(string? jsonBody, string ip)
    {
        if (string.IsNullOrWhiteSpace(jsonBody) || string.IsNullOrWhiteSpace(ip)) return null;
        try
        {
            using var doc = JsonDocument.Parse(jsonBody);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            if (!doc.RootElement.TryGetProperty(ip, out var node) || node.ValueKind != JsonValueKind.Object)
                return null;

            string? ReadString(string name)
            {
                if (!node.TryGetProperty(name, out var prop)) return null;
                return prop.ValueKind == JsonValueKind.String ? prop.GetString() : prop.ToString();
            }

            double? risk = null;
            if (node.TryGetProperty("risk", out var riskProp))
            {
                if (riskProp.ValueKind == JsonValueKind.Number && riskProp.TryGetDouble(out var d))
                    risk = d;
                else if (riskProp.ValueKind == JsonValueKind.String &&
                         double.TryParse(riskProp.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var ds))
                    risk = ds;
            }

            return new ProxyCheckNode(
                ReadString("isocode"),
                ReadString("proxy"),
                ReadString("type"),
                risk,
                ReadString("asn"));
        }
        catch
        {
            return null;
        }
    }

    public static CheckResult ProxyVerdict(ProxyInfo proxyInfo, bool injectSystemProxy = true)
    {
        var target = string.Equals(proxyInfo.Target, "desktop", StringComparison.OrdinalIgnoreCase)
            ? "desktop"
            : "code";

        if (target == "desktop")
        {
            var desktopDetail = string.Join("\r\n", new[]
            {
                "目标：Claude 桌面版（Electron，跟随系统代理）",
                $"环境变量代理 (HTTPS_PROXY / HTTP_PROXY): {(string.IsNullOrEmpty(proxyInfo.EnvProxy) ? "未设置" : proxyInfo.EnvProxy)}",
                $"系统代理: {(proxyInfo.SystemProxyEnabled ? $"已开启 ({proxyInfo.SystemProxyRaw})" : "未开启")}",
                $"本次检测实际出口路径: {(string.IsNullOrEmpty(proxyInfo.Effective) ? "直连 (或 TUN 全局接管)" : $"{proxyInfo.Effective} [来源: {proxyInfo.Source}]")}"
            });

            if (proxyInfo.SocksUnsupported)
            {
                return CheckResult.Create("proxy", "代理配置", CheckStatus.Warn,
                    "系统代理为 SOCKS，.NET 检测可能与桌面版实际出口不一致", desktopDetail);
            }
            if (!string.IsNullOrWhiteSpace(proxyInfo.EnvProxy) && !proxyInfo.SystemProxyEnabled)
            {
                return CheckResult.Create("proxy", "代理配置", CheckStatus.Warn,
                    "桌面版不使用 HTTPS_PROXY 环境变量，将直连（除非开启 TUN）", desktopDetail);
            }
            if (proxyInfo.Source == "system")
            {
                return CheckResult.Create("proxy", "代理配置", CheckStatus.Pass,
                    $"桌面版将使用系统代理：{proxyInfo.Effective}", desktopDetail);
            }
            return CheckResult.Create("proxy", "代理配置", CheckStatus.Pass,
                "未开启系统代理（直连或 TUN 模式）", desktopDetail);
        }

        var codeDetail = string.Join("\r\n", new[]
        {
            "目标：Claude Code（仅识别 HTTPS_PROXY/HTTP_PROXY 环境变量）",
            $"环境变量代理 (HTTPS_PROXY / HTTP_PROXY): {(string.IsNullOrEmpty(proxyInfo.EnvProxy) ? "未设置" : proxyInfo.EnvProxy)}",
            $"系统代理: {(proxyInfo.SystemProxyEnabled ? $"已开启 ({proxyInfo.SystemProxyRaw})" : "未开启")}",
            $"自动注入系统代理 (injectSystemProxy): {injectSystemProxy}",
            $"本次检测实际出口路径: {(string.IsNullOrEmpty(proxyInfo.Effective) ? "直连 (或 TUN 全局接管)" : $"{proxyInfo.Effective} [来源: {proxyInfo.Source}]")}"
        });

        if (proxyInfo.SocksUnsupported)
        {
            return CheckResult.Create("proxy", "代理配置", CheckStatus.Warn,
                "检测到 SOCKS 代理，.NET 检测可能与 Claude 实际出口不一致", codeDetail);
        }
        if (proxyInfo.SystemProxyEnabled && string.IsNullOrWhiteSpace(proxyInfo.EnvProxy) && !injectSystemProxy)
        {
            return CheckResult.Create("proxy", "代理配置", CheckStatus.Warn,
                "系统代理已开启但未注入，Claude Code 不会使用系统代理", codeDetail);
        }
        if (proxyInfo.Source == "env")
        {
            return CheckResult.Create("proxy", "代理配置", CheckStatus.Pass,
                $"使用环境变量代理：{proxyInfo.Effective}", codeDetail);
        }
        if (proxyInfo.Source == "system" && proxyInfo.Inject)
        {
            return CheckResult.Create("proxy", "代理配置", CheckStatus.Pass,
                $"已自动识别并将在启动时注入系统代理：{proxyInfo.Effective}", codeDetail);
        }
        return CheckResult.Create("proxy", "代理配置", CheckStatus.Pass,
            "未配置 HTTP 代理（直连或 TUN 模式）", codeDetail);
    }

    public static CheckResult RegionVerdict(
        string? traceLoc,
        string? ipApiCC,
        string? ipapiIsCC,
        string? proxyCheckCC,
        IReadOnlyList<string> unsupported)
    {
        var badSet = unsupported
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim().ToUpperInvariant())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var entries = new List<(string Source, string Code)>();
        if (!string.IsNullOrWhiteSpace(traceLoc)) entries.Add(("Cloudflare Trace", traceLoc.Trim().ToUpperInvariant()));
        if (!string.IsNullOrWhiteSpace(ipApiCC)) entries.Add(("ip-api.com", ipApiCC.Trim().ToUpperInvariant()));
        if (!string.IsNullOrWhiteSpace(ipapiIsCC)) entries.Add(("ipapi.is", ipapiIsCC.Trim().ToUpperInvariant()));
        if (!string.IsNullOrWhiteSpace(proxyCheckCC)) entries.Add(("proxycheck.io", proxyCheckCC.Trim().ToUpperInvariant()));

        if (entries.Count == 0)
        {
            return CheckResult.Create("region", "地区支持", CheckStatus.Skip,
                "未能获取归属国家代码，跳过判断", "Trace 与 GeoIP 均未返回有效国家代码。");
        }

        var detail = string.Join("\r\n", entries.Select(e => $"{e.Source}: {e.Code}"));
        var blocked = entries.Where(e => badSet.Contains(e.Code)).Select(e => e.Code).Distinct().ToList();
        if (blocked.Count > 0)
        {
            var codes = string.Join(", ", blocked);
            return CheckResult.Create("region", "地区支持", CheckStatus.Fail,
                $"当前出口位于不支持地区：{codes}",
                $"{detail}\r\n命中不支持列表：{codes}\r\n官方支持列表见 https://www.anthropic.com/supported-countries");
        }

        var distinct = entries.Select(e => e.Code).Distinct().ToList();
        if (distinct.Count > 1)
        {
            return CheckResult.Create("region", "地区支持", CheckStatus.Warn,
                $"多库地区不一致：{string.Join(" / ", distinct)}",
                $"{detail}\r\n不同 IP 库对当前出口归属判断存在分歧，请谨慎确认。");
        }

        return CheckResult.Create("region", "地区支持", CheckStatus.Pass,
            $"出口地区 ({distinct[0]}) 不在受限名单中",
            $"{detail}\r\n提示：本地配置为常见黑名单，请以官方支持地区列表为准。");
    }

    public static CheckResult IpTypeVerdict(
        bool isTor = false,
        bool isAbuser = false,
        bool isDatacenter = false,
        bool isHosting = false,
        bool isProxy = false,
        bool isVpn = false,
        bool isMobile = false,
        string? companyType = null,
        string? asnType = null,
        string? abuserScore = null,
        string? proxyCheckType = null,
        bool hasData = true)
    {
        if (!hasData)
        {
            return CheckResult.Create("iptype", "IP 类型", CheckStatus.Skip,
                "第三方 IP 类型接口不可用，已跳过",
                "ipapi.is、proxycheck.io 与 ip-api.com 均未返回类型字段。");
        }

        var flags = new List<string>();
        if (isTor) flags.Add("Tor 节点");
        if (isAbuser) flags.Add("滥用/高危记录");
        if (isDatacenter) flags.Add("数据中心(ipapi.is)");
        if (isHosting) flags.Add("机房托管(ip-api)");
        if (isProxy) flags.Add("代理特征");
        if (isVpn) flags.Add("VPN 特征");
        if (isMobile) flags.Add("移动网络");

        var detail = string.Join("\r\n", new[]
        {
            $"标记特征: {(flags.Count > 0 ? string.Join(", ", flags) : "无特殊标记")}",
            $"proxycheck.io Type: {(string.IsNullOrEmpty(proxyCheckType) ? "N/A" : proxyCheckType)}",
            $"Company Type (ipapi.is): {(string.IsNullOrEmpty(companyType) ? "N/A (免费版可能不返回)" : companyType)}",
            $"ASN Type (ipapi.is): {(string.IsNullOrEmpty(asnType) ? "N/A (免费版可能不返回)" : asnType)}",
            $"Abuser Score (ipapi.is): {(string.IsNullOrEmpty(abuserScore) ? "N/A" : abuserScore)}"
        });

        if (isTor || isAbuser)
        {
            var reason = new List<string>();
            if (isTor) reason.Add("Tor");
            if (isAbuser) reason.Add("Abuser");
            return CheckResult.Create("iptype", "IP 类型", CheckStatus.Fail,
                $"高危 IP 类型：{string.Join(" / ", reason)}", detail);
        }

        var compHosting = string.Equals(companyType, "hosting", StringComparison.OrdinalIgnoreCase);
        var asnHosting = string.Equals(asnType, "hosting", StringComparison.OrdinalIgnoreCase);
        if (isDatacenter || isHosting || isProxy || isVpn || compHosting || asnHosting)
        {
            var tags = new List<string>();
            if (isDatacenter || isHosting || compHosting || asnHosting) tags.Add("机房/数据中心");
            if (isVpn) tags.Add("VPN");
            if (isProxy) tags.Add("代理");
            return CheckResult.Create("iptype", "IP 类型", CheckStatus.Warn,
                $"疑似非住宅出口：{string.Join(" / ", tags)}", detail);
        }

        var kind = isMobile
            ? "移动宽带"
            : (string.Equals(asnType, "isp", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(companyType, "isp", StringComparison.OrdinalIgnoreCase))
                ? "住宅/ISP 宽带"
                : "常规宽带/未见机房或代理特征";

        return CheckResult.Create("iptype", "IP 类型", CheckStatus.Pass, kind, detail);
    }

    public static CheckResult RiskVerdict(
        double? risk,
        int riskWarn = 34,
        int riskFail = 67,
        string? proxyFlag = null,
        string? proxyType = null,
        string? abuserScore = null)
    {
        if (risk is null || double.IsNaN(risk.Value) || risk.Value < 0)
        {
            var skipDetail = !string.IsNullOrEmpty(abuserScore)
                ? $"proxycheck.io 未返回有效评分；ipapi.is abuser_score: {abuserScore}"
                : "proxycheck.io 未返回风险评分。";
            return CheckResult.Create("risk", "IP 风险评分", CheckStatus.Skip,
                "未能获取风险评分，已跳过", skipDetail);
        }

        var score = risk.Value;
        var scoreText = score.ToString("0.##", CultureInfo.InvariantCulture);
        var detail = string.Join("\r\n", new[]
        {
            $"proxycheck.io Risk Score: {scoreText} (警告阈值 >= {riskWarn}，高危阈值 >= {riskFail})",
            $"proxycheck.io Proxy: {(string.IsNullOrEmpty(proxyFlag) ? "N/A" : proxyFlag)} / Type: {(string.IsNullOrEmpty(proxyType) ? "N/A" : proxyType)}",
            $"ipapi.is Abuser Score: {(string.IsNullOrEmpty(abuserScore) ? "N/A" : abuserScore)}"
        });

        if (score < riskWarn)
        {
            return CheckResult.Create("risk", "IP 风险评分", CheckStatus.Pass,
                $"风险评分较低：{scoreText} / 100", detail);
        }
        if (score < riskFail)
        {
            return CheckResult.Create("risk", "IP 风险评分", CheckStatus.Warn,
                $"存在中等风险评分：{scoreText} / 100", detail);
        }
        return CheckResult.Create("risk", "IP 风险评分", CheckStatus.Fail,
            $"高风险 IP 评分：{scoreText} / 100", detail);
    }

    public static CheckResult LocaleVerdict(
        int sysOffset,
        int? ipOffset,
        string? cultureRegion,
        string? homeRegion,
        IReadOnlyList<string> unsupported,
        string? extraDetail = null)
    {
        var badSet = unsupported
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim().ToUpperInvariant())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var warns = new List<string>();
        if (ipOffset.HasValue && sysOffset != ipOffset.Value)
        {
            var sysHr = Math.Round(sysOffset / 3600.0, 2).ToString(CultureInfo.InvariantCulture);
            var ipHr = Math.Round(ipOffset.Value / 3600.0, 2).ToString(CultureInfo.InvariantCulture);
            warns.Add($"系统时区 (UTC{sysHr}) 与出口 IP 时区 (UTC{ipHr}) 不一致");
        }
        if (!string.IsNullOrWhiteSpace(cultureRegion))
        {
            var cr = cultureRegion.Trim().ToUpperInvariant();
            if (badSet.Contains(cr))
                warns.Add($"当前系统区域语言地区 ({cr}) 在不支持列表中");
        }
        if (!string.IsNullOrWhiteSpace(homeRegion))
        {
            var hr = homeRegion.Trim().ToUpperInvariant();
            if (badSet.Contains(hr))
                warns.Add($"系统国家/地区位置 ({hr}) 在不支持列表中");
        }

        var detailLines = new List<string>
        {
            $"系统 UTC 偏移(秒): {sysOffset}",
            $"出口 IP UTC 偏移(秒): {(ipOffset.HasValue ? ipOffset.Value.ToString(CultureInfo.InvariantCulture) : "未知")}",
            $"系统文化地区: {(string.IsNullOrEmpty(cultureRegion) ? "未知" : cultureRegion)}",
            $"系统主位置地区: {(string.IsNullOrEmpty(homeRegion) ? "未知" : homeRegion)}"
        };
        if (!string.IsNullOrWhiteSpace(extraDetail))
            detailLines.Add(extraDetail);
        var detail = string.Join("\r\n", detailLines);

        if (warns.Count > 0)
        {
            return CheckResult.Create("locale", "时区与语言", CheckStatus.Warn,
                string.Join("；", warns), detail);
        }
        return CheckResult.Create("locale", "时区与语言", CheckStatus.Pass,
            "系统时区与区域设置未见异常冲突", detail);
    }

    public static CheckResult DnsVerdict(
        IReadOnlyList<string> resolverIps,
        IReadOnlyList<string> resolverCountries,
        string? exitCountry,
        IReadOnlyList<string> unsupported)
    {
        var ips = resolverIps
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim())
            .Distinct()
            .ToList();

        if (ips.Count == 0)
        {
            return CheckResult.Create("dns", "DNS 泄漏", CheckStatus.Skip,
                "无法解析测试域名，已跳过", "系统 DNS 未返回有效 DNS 出口 IP。");
        }

        if (ips.Any(IsFakeIp))
        {
            return CheckResult.Create("dns", "DNS 泄漏", CheckStatus.Pass,
                "TUN / Fake-IP 模式，DNS 已由代理接管",
                $"检测到 Fake-IP 解析结果：{string.Join(", ", ips)}");
        }

        var countries = resolverCountries
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim().ToUpperInvariant())
            .Distinct()
            .ToList();

        var badSet = unsupported
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim().ToUpperInvariant())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var exitUpper = string.IsNullOrWhiteSpace(exitCountry) ? "" : exitCountry.Trim().ToUpperInvariant();
        var detail = string.Join("\r\n", new[]
        {
            $"DNS 出口解析器 IP: {string.Join(", ", ips)}",
            $"解析器地区: {(countries.Count > 0 ? string.Join(", ", countries) : "未知")}",
            $"代理出口地区: {(string.IsNullOrEmpty(exitUpper) ? "未知" : exitUpper)}"
        });

        if (countries.Count == 0)
        {
            return CheckResult.Create("dns", "DNS 泄漏", CheckStatus.Skip,
                $"已测得 DNS 出口 ({string.Join(", ", ips)})，但无法确认其地区", detail);
        }

        var badDns = countries.Where(c => badSet.Contains(c)).ToList();
        if (badDns.Count > 0)
        {
            return CheckResult.Create("dns", "DNS 泄漏", CheckStatus.Warn,
                $"疑似 DNS 泄漏至不支持地区解析器：{string.Join(", ", badDns)}", detail);
        }

        if (!string.IsNullOrEmpty(exitUpper))
        {
            var mismatch = countries.Where(c => !string.Equals(c, exitUpper, StringComparison.OrdinalIgnoreCase)).ToList();
            if (mismatch.Count > 0)
            {
                return CheckResult.Create("dns", "DNS 泄漏", CheckStatus.Warn,
                    $"DNS 解析器地区 ({string.Join(", ", mismatch)}) 与代理出口 ({exitUpper}) 不一致", detail);
            }
        }

        return CheckResult.Create("dns", "DNS 泄漏", CheckStatus.Pass,
            $"DNS 出口地区 ({string.Join(", ", countries)}) 与代理一致", detail);
    }

    public static CheckResult HistoryVerdict(HistoryEntry current, IReadOnlyList<HistoryEntry> history)
    {
        var currIp = current.Ip ?? "";
        var currCC = (current.Country ?? "").Trim().ToUpperInvariant();
        var currAsn = current.Asn ?? "";
        if (!DateTimeOffset.TryParse(current.Time, out var currTime))
            currTime = DateTimeOffset.Now;

        var valid = history
            .Where(h => !string.IsNullOrWhiteSpace(h.Ip))
            .Select(h =>
            {
                _ = DateTimeOffset.TryParse(h.Time, out var dt);
                return (Time: dt, Ip: h.Ip, Country: (h.Country ?? "").Trim().ToUpperInvariant(), Asn: h.Asn ?? "");
            })
            .OrderBy(x => x.Time)
            .ToList();

        if (valid.Count == 0)
        {
            return CheckResult.Create("history", "IP 变更历史", CheckStatus.Pass,
                $"首次记录出口 IP：{currIp} ({currCC})",
                "本地尚无历史记录，本次出口信息将在检测完成后写入历史。");
        }

        var prev = valid[^1];
        var countries7d = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrEmpty(currCC)) countries7d.Add(currCC);
        foreach (var item in valid)
        {
            if ((currTime - item.Time).TotalDays <= 7 && !string.IsNullOrEmpty(item.Country))
                countries7d.Add(item.Country);
        }

        var gapHours = Math.Round((currTime - prev.Time).TotalHours, 1).ToString("0.#", CultureInfo.InvariantCulture);
        var detail = string.Join("\r\n", new[]
        {
            $"上次记录: {prev.Ip} / {prev.Country} / {prev.Asn} ({gapHours} 小时前)",
            $"本次出口: {currIp} / {currCC} / {currAsn}",
            $"近 7 天涉及国家/地区 ({countries7d.Count}): {string.Join(", ", countries7d)}"
        });

        if (!string.IsNullOrEmpty(prev.Country) && !string.IsNullOrEmpty(currCC)
            && !string.Equals(prev.Country, currCC, StringComparison.OrdinalIgnoreCase)
            && (currTime - prev.Time).TotalHours < 24)
        {
            return CheckResult.Create("history", "IP 变更历史", CheckStatus.Warn,
                $"24 小时内出口国家变更：{prev.Country} -> {currCC}", detail);
        }

        if (countries7d.Count >= 3)
        {
            return CheckResult.Create("history", "IP 变更历史", CheckStatus.Warn,
                $"近 7 天内已切换 {countries7d.Count} 个不同国家/地区", detail);
        }

        if (string.Equals(prev.Ip, currIp, StringComparison.OrdinalIgnoreCase))
        {
            return CheckResult.Create("history", "IP 变更历史", CheckStatus.Pass,
                $"出口 IP 稳定未变 ({currIp})", detail);
        }

        if (string.Equals(prev.Country, currCC, StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(currAsn)
            && string.Equals(prev.Asn, currAsn, StringComparison.OrdinalIgnoreCase))
        {
            return CheckResult.Create("history", "IP 变更历史", CheckStatus.Pass,
                $"IP 已变更但同国家同 ASN ({currCC} / {currAsn})", detail);
        }

        return CheckResult.Create("history", "IP 变更历史", CheckStatus.Pass,
            "IP 已变更，未触发高频跨区告警", detail);
    }

    public static CheckResult ApiVerdict(int statusCode, int elapsedMs, int latencyWarnMs = 1500, string? errorMessage = null)
    {
        var detail = $"api.anthropic.com/v1/models 状态码: {statusCode}，耗时: {elapsedMs} ms (延迟阈值: {latencyWarnMs} ms)";
        if (!string.IsNullOrWhiteSpace(errorMessage))
            detail += $"\r\n错误信息: {errorMessage}";

        if (statusCode == 403)
        {
            return CheckResult.Create("conn", "服务连通性", CheckStatus.Fail,
                "API 拒绝当前地区或 IP (HTTP 403)", detail);
        }
        if (statusCode == 0)
        {
            return CheckResult.Create("conn", "服务连通性", CheckStatus.Fail,
                "无法连接 api.anthropic.com（超时或网络错误）", detail);
        }
        if (statusCode == 401 || statusCode is >= 200 and < 300)
        {
            if (elapsedMs > latencyWarnMs)
            {
                return CheckResult.Create("conn", "服务连通性", CheckStatus.Warn,
                    $"API 可达但延迟较高 ({elapsedMs} ms)", detail);
            }
            return CheckResult.Create("conn", "服务连通性", CheckStatus.Pass,
                $"API 可达，延迟 {elapsedMs} ms", detail);
        }

        return CheckResult.Create("conn", "服务连通性", CheckStatus.Warn,
            $"API 返回状态码 HTTP {statusCode} ({elapsedMs} ms)", detail);
    }

    public static CheckResult WebRtcVerdict(
        IReadOnlyList<string> stunIps,
        string? httpExitIp,
        string? leakCountry,
        IReadOnlyList<string> unsupported,
        bool failOnUnsupported = true,
        string? extraDetail = null)
    {
        var uniqueStun = stunIps
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim())
            .Distinct()
            .ToList();

        var exitTrim = httpExitIp?.Trim() ?? "";
        var cc = leakCountry?.Trim().ToUpperInvariant() ?? "";
        var badSet = unsupported
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim().ToUpperInvariant())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var detailLines = new List<string>
        {
            "说明：此项影响基于 Chromium 的环境（Claude 桌面版、浏览器中的 claude.ai），WebRTC 走 UDP 可能绕过代理；Claude Code 命令行不使用 WebRTC。",
            $"STUN 测得 UDP 出口 IP: {(uniqueStun.Count > 0 ? string.Join(", ", uniqueStun) : "无")}",
            $"HTTPS 出口 IP: {(string.IsNullOrEmpty(exitTrim) ? "未知" : exitTrim)}",
            $"泄漏 IP 归属地区: {(string.IsNullOrEmpty(cc) ? "无 / 未知" : cc)}"
        };
        if (!string.IsNullOrWhiteSpace(extraDetail))
            detailLines.Add(extraDetail);
        var detail = string.Join("\r\n", detailLines);

        if (uniqueStun.Count == 0)
        {
            return CheckResult.Create("webrtc", "WebRTC/UDP 泄漏", CheckStatus.Skip,
                "UDP/STUN 无响应（可能被拦截），无法判断", detail);
        }
        if (string.IsNullOrWhiteSpace(exitTrim))
        {
            return CheckResult.Create("webrtc", "WebRTC/UDP 泄漏", CheckStatus.Skip,
                "未获取到 HTTPS 出口 IP，无法对比", detail);
        }

        var leaked = uniqueStun.Where(ip => !string.Equals(ip, exitTrim, StringComparison.OrdinalIgnoreCase)).ToList();
        if (leaked.Count == 0)
        {
            return CheckResult.Create("webrtc", "WebRTC/UDP 泄漏", CheckStatus.Pass,
                $"UDP 出口与 HTTPS 出口一致（{exitTrim}），WebRTC 不会泄漏真实 IP", detail);
        }

        var leakedStr = string.Join(", ", leaked);
        if (!string.IsNullOrEmpty(cc) && badSet.Contains(cc))
        {
            var status = failOnUnsupported ? CheckStatus.Fail : CheckStatus.Warn;
            return CheckResult.Create("webrtc", "WebRTC/UDP 泄漏", status,
                $"UDP 直连泄漏真实 IP：{leakedStr} ({cc})，浏览器 WebRTC 会暴露", detail);
        }

        return CheckResult.Create("webrtc", "WebRTC/UDP 泄漏", CheckStatus.Warn,
            $"UDP 出口 ({leakedStr}) 与 HTTPS 出口 ({exitTrim}) 不一致", detail);
    }
}
