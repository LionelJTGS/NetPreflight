using System.Text.Json;
using System.Text.RegularExpressions;
using NetPreflight.Core.Models;
using NetPreflight.Core.Net;
using NetPreflight.Core.Platform;
using NetPreflight.Core.Storage;

namespace NetPreflight.Core;

public sealed partial class PreflightRunner
{
    private readonly IPlatform _platform;
    private readonly AppPaths _paths;

    [GeneratedRegex(@"(AS\d+)")]
    private static partial Regex AsnRegex();

    public PreflightRunner(IPlatform platform, AppPaths paths)
    {
        _platform = platform;
        _paths = paths;
    }

    public ProxyInfo GetProxyInfo(AppConfig config, LaunchTarget target)
    {
        string? envProxy = null;
        var httpsProxy = Environment.GetEnvironmentVariable("HTTPS_PROXY");
        var httpProxy = Environment.GetEnvironmentVariable("HTTP_PROXY");
        if (!string.IsNullOrWhiteSpace(httpsProxy))
            envProxy = httpsProxy.Trim();
        else if (!string.IsNullOrWhiteSpace(httpProxy))
            envProxy = httpProxy.Trim();

        var (sysEnabled, sysRaw) = _platform.GetSystemProxy();
        var targetStr = target == LaunchTarget.Code ? "code" : "desktop";
        return Verdicts.ResolveEffectiveProxy(
            targetStr,
            envProxy,
            sysEnabled,
            sysRaw,
            config.InjectSystemProxy ?? true);
    }

    public async Task<IReadOnlyList<CheckResult>> RunAsync(
        AppConfig config,
        LaunchTarget target,
        Action<CheckResult>? onResult = null,
        CancellationToken cancellationToken = default)
    {
        var cfg = config.EnsureDefaults();
        var timeoutSec = cfg.TimeoutSec ?? 8;
        var unsupported = cfg.UnsupportedCountries ?? [];
        var results = new List<CheckResult>(10);

        void Emit(CheckResult res)
        {
            results.Add(res);
            onResult?.Invoke(res);
        }

        var proxyInfo = GetProxyInfo(cfg, target);
        var effProxy = proxyInfo.Effective;

        // 1. 代理配置
        CheckResult r1;
        try
        {
            r1 = Verdicts.ProxyVerdict(proxyInfo, cfg.InjectSystemProxy ?? true);
        }
        catch (Exception ex)
        {
            r1 = CheckResult.Create("proxy", "代理配置", CheckStatus.Skip, $"检测异常：{ex.Message}", ex.ToString());
        }
        Emit(r1);

        // 2. 出口 IP
        var exitIp = "";
        var traceLoc = "";
        var traceColo = "";
        var traceSource = "";
        HttpResult? claudeTraceResp = null;
        JsonDocument? ipApiDoc = null;

        CheckResult r2;
        try
        {
            claudeTraceResp = await HttpProbe.SendAsync(
                "https://claude.ai/cdn-cgi/trace", proxy: effProxy, timeoutSec: timeoutSec, cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            if (claudeTraceResp.Ok)
            {
                var t = ParseTraceText(claudeTraceResp.Body);
                if (t.TryGetValue("ip", out var ip) && !string.IsNullOrWhiteSpace(ip))
                {
                    exitIp = ip;
                    traceLoc = t.GetValueOrDefault("loc", "");
                    traceColo = t.GetValueOrDefault("colo", "");
                    traceSource = "claude.ai/cdn-cgi/trace";
                }
            }

            if (string.IsNullOrWhiteSpace(exitIp))
            {
                var cfResp = await HttpProbe.SendAsync(
                    "https://www.cloudflare.com/cdn-cgi/trace", proxy: effProxy, timeoutSec: timeoutSec, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                if (cfResp.Ok)
                {
                    var t = ParseTraceText(cfResp.Body);
                    if (t.TryGetValue("ip", out var ip) && !string.IsNullOrWhiteSpace(ip))
                    {
                        exitIp = ip;
                        traceLoc = t.GetValueOrDefault("loc", "");
                        traceColo = t.GetValueOrDefault("colo", "");
                        traceSource = "cloudflare.com/cdn-cgi/trace";
                    }
                }
            }

            if (string.IsNullOrWhiteSpace(exitIp))
            {
                var ipifyResp = await HttpProbe.SendAsync(
                    "https://api.ipify.org?format=json", proxy: effProxy, timeoutSec: timeoutSec, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                if (ipifyResp.Ok && !string.IsNullOrWhiteSpace(ipifyResp.Body))
                {
                    using var ipifyDoc = JsonDocument.Parse(ipifyResp.Body);
                    exitIp = GetJsonString(ipifyDoc.RootElement, "ip");
                    if (!string.IsNullOrWhiteSpace(exitIp))
                        traceSource = "api.ipify.org";
                }
            }

            if (string.IsNullOrWhiteSpace(exitIp))
            {
                r2 = CheckResult.Create("ip", "出口 IP", CheckStatus.Fail,
                    "无法获取出口 IP（所有探测源均不可达）",
                    $"claude.ai trace: Status={claudeTraceResp.StatusCode} Error={claudeTraceResp.Error}");
            }
            else
            {
                var ipApiResp = await HttpProbe.SendAsync(
                    $"http://ip-api.com/json/{exitIp}?fields=status,message,country,countryCode,regionName,city,timezone,offset,isp,org,as,asname,proxy,hosting,mobile,query",
                    proxy: null, timeoutSec: timeoutSec, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                if (ipApiResp.Ok && !string.IsNullOrWhiteSpace(ipApiResp.Body))
                {
                    var doc = JsonDocument.Parse(ipApiResp.Body);
                    if (GetJsonString(doc.RootElement, "status") == "success")
                        ipApiDoc = doc;
                    else
                        doc.Dispose();
                }

                var generalIp = "";
                var genResp = await HttpProbe.SendAsync(
                    "http://ip-api.com/json/?fields=query", proxy: effProxy, timeoutSec: timeoutSec, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                if (genResp.Ok && !string.IsNullOrWhiteSpace(genResp.Body))
                {
                    try
                    {
                        using var genDoc = JsonDocument.Parse(genResp.Body);
                        generalIp = GetJsonString(genDoc.RootElement, "query");
                    }
                    catch
                    {
                        // 忽略
                    }
                }

                var root = ipApiDoc?.RootElement;
                var country = root.HasValue ? GetJsonString(root.Value, "country") : "";
                var city = root.HasValue ? GetJsonString(root.Value, "city") : "";
                var isp = root.HasValue ? GetJsonString(root.Value, "isp") : "";
                var asnRaw = root.HasValue ? GetJsonString(root.Value, "as") : "";
                var asnMatch = AsnRegex().Match(asnRaw);
                var asnCode = asnMatch.Success ? asnMatch.Groups[1].Value : asnRaw;

                var locText = string.Join("/", new[] { country, city }.Where(x => !string.IsNullOrWhiteSpace(x)));
                var summaryParts = new[] { exitIp, locText, isp, asnCode }.Where(x => !string.IsNullOrWhiteSpace(x));
                var summary = string.Join(" · ", summaryParts);

                var detail = string.Join("\r\n", new[]
                {
                    $"探测来源: {traceSource} (Colo: {(string.IsNullOrEmpty(traceColo) ? "N/A" : traceColo)}, Trace Loc: {(string.IsNullOrEmpty(traceLoc) ? "N/A" : traceLoc)})",
                    $"出口 IP: {exitIp}",
                    $"通用出口 IP (ip-api): {(string.IsNullOrEmpty(generalIp) ? "获取失败" : generalIp)}",
                    $"国家/城市: {country} ({(root.HasValue ? GetJsonString(root.Value, "countryCode") : "")}) / {(root.HasValue ? GetJsonString(root.Value, "regionName") : "")} {city}",
                    $"ISP / Org: {isp} / {(root.HasValue ? GetJsonString(root.Value, "org") : "")}",
                    $"ASN: {asnRaw}"
                });

                var ipApiCCVal = root.HasValue ? GetJsonString(root.Value, "countryCode") : "";
                var countryCodeMeta = !string.IsNullOrWhiteSpace(traceLoc)
                    ? traceLoc.Trim().ToUpperInvariant()
                    : ipApiCCVal.Trim().ToUpperInvariant();

                var meta = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["ip"] = exitIp,
                    ["country"] = country,
                    ["countryCode"] = countryCodeMeta,
                    ["city"] = city,
                    ["isp"] = isp,
                    ["asn"] = asnCode,
                    ["colo"] = traceColo,
                    ["traceSource"] = traceSource
                };

                if (!string.IsNullOrWhiteSpace(generalIp) && !string.Equals(generalIp, exitIp, StringComparison.OrdinalIgnoreCase))
                {
                    r2 = CheckResult.Create("ip", "出口 IP", CheckStatus.Warn,
                        $"{summary}（提示：存在规则分流，通用出口为 {generalIp}）", detail) with { Meta = meta };
                }
                else
                {
                    r2 = CheckResult.Create("ip", "出口 IP", CheckStatus.Pass, summary, detail) with { Meta = meta };
                }
            }
        }
        catch (Exception ex)
        {
            r2 = CheckResult.Create("ip", "出口 IP", CheckStatus.Skip, $"检测异常：{ex.Message}", ex.ToString());
        }
        Emit(r2);

        // 预先拉取 ipapi.is 与 proxycheck.io（供第 3、4、5 项共用）
        JsonDocument? ipapiIsDoc = null;
        ProxyCheckNode? pcNode = null;
        if (!string.IsNullOrWhiteSpace(exitIp))
        {
            try
            {
                var isResp = await HttpProbe.SendAsync(
                    $"https://api.ipapi.is/?q={exitIp}", proxy: null, timeoutSec: timeoutSec, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                if (isResp.Ok && !string.IsNullOrWhiteSpace(isResp.Body))
                    ipapiIsDoc = JsonDocument.Parse(isResp.Body);
            }
            catch (Exception ex)
            {
                _paths.WriteLog($"请求 ipapi.is 失败：{ex.Message}");
            }

            try
            {
                var pcResp = await HttpProbe.SendAsync(
                    $"https://proxycheck.io/v2/{exitIp}?vpn=1&risk=1&asn=1", proxy: null, timeoutSec: timeoutSec, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                if (pcResp.Ok && !string.IsNullOrWhiteSpace(pcResp.Body))
                    pcNode = Verdicts.ParseProxyCheckNode(pcResp.Body, exitIp);
            }
            catch (Exception ex)
            {
                _paths.WriteLog($"请求 proxycheck.io 失败：{ex.Message}");
            }
        }

        try
        {
            var ipApiCC = ipApiDoc is not null ? GetJsonString(ipApiDoc.RootElement, "countryCode") : "";
            var ipapiIsCC = ipapiIsDoc is not null ? GetNestedString(ipapiIsDoc.RootElement, "location", "country_code") : "";
            var pcCC = pcNode?.IsoCode ?? "";
            var exitCountry = !string.IsNullOrWhiteSpace(traceLoc) ? traceLoc.Trim().ToUpperInvariant()
                : !string.IsNullOrWhiteSpace(ipApiCC) ? ipApiCC.Trim().ToUpperInvariant()
                : !string.IsNullOrWhiteSpace(ipapiIsCC) ? ipapiIsCC.Trim().ToUpperInvariant()
                : !string.IsNullOrWhiteSpace(pcCC) ? pcCC.Trim().ToUpperInvariant()
                : "";

            // 3. 地区支持
            CheckResult r3;
            if (string.IsNullOrWhiteSpace(exitIp))
            {
                r3 = CheckResult.Create("region", "地区支持", CheckStatus.Skip, "未获取到出口 IP，已跳过");
            }
            else
            {
                try
                {
                    r3 = Verdicts.RegionVerdict(traceLoc, ipApiCC, ipapiIsCC, pcCC, unsupported);
                }
                catch (Exception ex)
                {
                    r3 = CheckResult.Create("region", "地区支持", CheckStatus.Skip, $"检测异常：{ex.Message}", ex.ToString());
                }
            }
            Emit(r3);

            // 4. IP 类型
            var abuserScore = ipapiIsDoc is not null ? GetNestedString(ipapiIsDoc.RootElement, "company", "abuser_score") : "";
            var pcProxyStr = pcNode?.Proxy ?? "";
            var pcTypeStr = pcNode?.Type ?? "";

            CheckResult r4;
            if (string.IsNullOrWhiteSpace(exitIp))
            {
                r4 = CheckResult.Create("iptype", "IP 类型", CheckStatus.Skip, "未获取到出口 IP，已跳过");
            }
            else
            {
                try
                {
                    var isRoot = ipapiIsDoc?.RootElement;
                    var companyType = isRoot.HasValue ? GetNestedString(isRoot.Value, "company", "type") : "";
                    var asnType = isRoot.HasValue ? GetNestedString(isRoot.Value, "asn", "type") : "";
                    var ipapiHasDetail = isRoot.HasValue && (
                        isRoot.Value.TryGetProperty("is_datacenter", out _) ||
                        !string.IsNullOrEmpty(companyType));
                    var hasData = ipApiDoc is not null || pcNode is not null || ipapiHasDetail;

                    var pcIsTor = string.Equals(pcTypeStr, "tor", StringComparison.OrdinalIgnoreCase);
                    var pcIsProxy = string.Equals(pcProxyStr, "yes", StringComparison.OrdinalIgnoreCase);
                    var pcIsVpn = pcTypeStr.Contains("vpn", StringComparison.OrdinalIgnoreCase);
                    var pcIsHosting = Regex.IsMatch(pcTypeStr, "hosting|datacenter|server", RegexOptions.IgnoreCase);

                    r4 = Verdicts.IpTypeVerdict(
                        isTor: (isRoot.HasValue && GetJsonBool(isRoot.Value, "is_tor")) || pcIsTor,
                        isAbuser: isRoot.HasValue && GetJsonBool(isRoot.Value, "is_abuser"),
                        isDatacenter: isRoot.HasValue && GetJsonBool(isRoot.Value, "is_datacenter"),
                        isHosting: (ipApiDoc is not null && GetJsonBool(ipApiDoc.RootElement, "hosting")) || pcIsHosting,
                        isProxy: (isRoot.HasValue && GetJsonBool(isRoot.Value, "is_proxy")) ||
                                 (ipApiDoc is not null && GetJsonBool(ipApiDoc.RootElement, "proxy")) ||
                                 pcIsProxy,
                        isVpn: (isRoot.HasValue && GetJsonBool(isRoot.Value, "is_vpn")) || pcIsVpn,
                        isMobile: (isRoot.HasValue && GetJsonBool(isRoot.Value, "is_mobile")) ||
                                  (ipApiDoc is not null && GetJsonBool(ipApiDoc.RootElement, "mobile")),
                        companyType: companyType,
                        asnType: asnType,
                        abuserScore: abuserScore,
                        proxyCheckType: pcTypeStr,
                        hasData: hasData);
                }
                catch (Exception ex)
                {
                    r4 = CheckResult.Create("iptype", "IP 类型", CheckStatus.Skip, $"检测异常：{ex.Message}", ex.ToString());
                }
            }
            Emit(r4);

            // 5. IP 风险评分
            CheckResult r5;
            if (string.IsNullOrWhiteSpace(exitIp))
            {
                r5 = CheckResult.Create("risk", "IP 风险评分", CheckStatus.Skip, "未获取到出口 IP，已跳过");
            }
            else
            {
                try
                {
                    r5 = Verdicts.RiskVerdict(
                        pcNode?.Risk,
                        cfg.RiskWarn ?? 34,
                        cfg.RiskFail ?? 67,
                        pcProxyStr,
                        pcTypeStr,
                        abuserScore);
                }
                catch (Exception ex)
                {
                    r5 = CheckResult.Create("risk", "IP 风险评分", CheckStatus.Skip, $"检测异常：{ex.Message}", ex.ToString());
                }
            }
            Emit(r5);

            // 6. 时区与语言
            CheckResult r6;
            try
            {
                var loc = _platform.GetLocale();
                int? ipOffset = ipApiDoc is not null ? GetJsonIntNullable(ipApiDoc.RootElement, "offset") : null;
                r6 = Verdicts.LocaleVerdict(
                    loc.SysOffsetSec,
                    ipOffset,
                    loc.CultureRegion,
                    loc.HomeRegion,
                    unsupported,
                    loc.ExtraDetail);
            }
            catch (Exception ex)
            {
                r6 = CheckResult.Create("locale", "时区与语言", CheckStatus.Skip, $"检测异常：{ex.Message}", ex.ToString());
            }
            Emit(r6);

            // 7. DNS 泄漏
            CheckResult r7;
            if (string.IsNullOrWhiteSpace(exitIp))
            {
                r7 = CheckResult.Create("dns", "DNS 泄漏", CheckStatus.Skip, "未获取到出口 IP，已跳过");
            }
            else
            {
                try
                {
                    var dnsIps = await DnsProbe.ProbeResolverIpsAsync(timeoutSec, _paths.WriteLog, cancellationToken)
                        .ConfigureAwait(false);
                    var hasFake = dnsIps.Any(Verdicts.IsFakeIp);
                    var dnsCountries = new List<string>();
                    if (!hasFake && dnsIps.Count > 0)
                    {
                        foreach (var dip in dnsIps.Take(2))
                        {
                            var dResp = await HttpProbe.SendAsync(
                                $"http://ip-api.com/json/{dip}?fields=status,countryCode",
                                proxy: null, timeoutSec: timeoutSec, cancellationToken: cancellationToken)
                                .ConfigureAwait(false);
                            if (dResp.Ok && !string.IsNullOrWhiteSpace(dResp.Body))
                            {
                                using var dDoc = JsonDocument.Parse(dResp.Body);
                                if (GetJsonString(dDoc.RootElement, "status") == "success")
                                {
                                    var cc = GetJsonString(dDoc.RootElement, "countryCode");
                                    if (!string.IsNullOrWhiteSpace(cc)) dnsCountries.Add(cc);
                                }
                            }
                        }
                    }

                    r7 = Verdicts.DnsVerdict(dnsIps, dnsCountries, exitCountry, unsupported);
                }
                catch (Exception ex)
                {
                    r7 = CheckResult.Create("dns", "DNS 泄漏", CheckStatus.Skip, $"检测异常：{ex.Message}", ex.ToString());
                }
            }
            Emit(r7);

            // 8. IP 变更历史
            CheckResult r8;
            if (string.IsNullOrWhiteSpace(exitIp))
            {
                r8 = CheckResult.Create("history", "IP 变更历史", CheckStatus.Skip, "未获取到出口 IP，已跳过");
            }
            else
            {
                try
                {
                    var asnRaw = ipApiDoc is not null ? GetJsonString(ipApiDoc.RootElement, "as") : "";
                    if (string.IsNullOrWhiteSpace(asnRaw) && ipapiIsDoc is not null)
                    {
                        asnRaw = GetNestedString(ipapiIsDoc.RootElement, "asn", "asn");
                        if (string.IsNullOrWhiteSpace(asnRaw))
                            asnRaw = GetJsonString(ipapiIsDoc.RootElement, "asn");
                    }

                    var m = AsnRegex().Match(asnRaw);
                    var asnVal = m.Success ? m.Groups[1].Value
                        : (!string.IsNullOrWhiteSpace(asnRaw) ? asnRaw : (pcNode?.Asn ?? ""));

                    var currentRec = new HistoryEntry(DateTimeOffset.Now.ToString("o"), exitIp, exitCountry, asnVal);
                    var histList = HistoryStore.Load(_paths);
                    r8 = Verdicts.HistoryVerdict(currentRec, histList);
                    histList.Add(currentRec);
                    HistoryStore.Save(_paths, histList);
                }
                catch (Exception ex)
                {
                    r8 = CheckResult.Create("history", "IP 变更历史", CheckStatus.Skip, $"检测异常：{ex.Message}", ex.ToString());
                }
            }
            Emit(r8);

            // 9. 服务连通性
            CheckResult r9;
            try
            {
                var latencyWarn = cfg.LatencyWarnMs ?? 1500;
                var apiResp = await HttpProbe.SendAsync(
                    "https://api.anthropic.com/v1/models", proxy: effProxy, timeoutSec: timeoutSec, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                r9 = Verdicts.ApiVerdict(apiResp.StatusCode, apiResp.ElapsedMs, latencyWarn, apiResp.Error);

                var traceSummary = claudeTraceResp is not null
                    ? $"claude.ai/cdn-cgi/trace: HTTP {claudeTraceResp.StatusCode}, 耗时 {claudeTraceResp.ElapsedMs} ms" +
                      (!string.IsNullOrEmpty(claudeTraceResp.Error) ? $" ({claudeTraceResp.Error})" : "")
                    : "claude.ai/cdn-cgi/trace: 未探测";
                var combinedDetail = $"{traceSummary}\r\n{r9.Detail}";

                if (r9.Status == CheckStatus.Pass && claudeTraceResp is not null && !claudeTraceResp.Ok)
                {
                    r9 = CheckResult.Create("conn", "服务连通性", CheckStatus.Warn,
                        $"API 可达 ({apiResp.ElapsedMs} ms)，但 claude.ai Trace 异常 (HTTP {claudeTraceResp.StatusCode})",
                        combinedDetail);
                }
                else if (r9.Status == CheckStatus.Pass && claudeTraceResp is not null && claudeTraceResp.ElapsedMs > latencyWarn)
                {
                    r9 = CheckResult.Create("conn", "服务连通性", CheckStatus.Warn,
                        $"API 正常但 claude.ai 延迟较高 ({claudeTraceResp.ElapsedMs} ms)",
                        combinedDetail);
                }
                else
                {
                    r9 = CheckResult.Create("conn", "服务连通性", r9.Status, r9.Summary, combinedDetail);
                }
            }
            catch (Exception ex)
            {
                r9 = CheckResult.Create("conn", "服务连通性", CheckStatus.Skip, $"检测异常：{ex.Message}", ex.ToString());
            }
            Emit(r9);

            // 10. WebRTC/UDP 泄漏
            CheckResult r10;
            try
            {
                var stunServers = cfg.StunServers ?? [.. AppConfig.DefaultStunServers];
                var stunResults = new List<StunQueryResult>();
                foreach (var srv in stunServers)
                {
                    stunResults.Add(await Stun.QueryAsync(srv, 3000, cancellationToken).ConfigureAwait(false));
                }

                var stunIps = stunResults
                    .Where(x => !string.IsNullOrWhiteSpace(x.Ip))
                    .Select(x => x.Ip!)
                    .Distinct()
                    .ToList();

                var leakCountry = "";
                var leakIp = stunIps.FirstOrDefault(ip => !string.Equals(ip, exitIp, StringComparison.OrdinalIgnoreCase));
                if (!string.IsNullOrWhiteSpace(leakIp))
                {
                    var leakResp = await HttpProbe.SendAsync(
                        $"http://ip-api.com/json/{leakIp}?fields=status,countryCode",
                        proxy: null, timeoutSec: timeoutSec, cancellationToken: cancellationToken)
                        .ConfigureAwait(false);
                    if (leakResp.Ok && !string.IsNullOrWhiteSpace(leakResp.Body))
                    {
                        using var leakDoc = JsonDocument.Parse(leakResp.Body);
                        if (GetJsonString(leakDoc.RootElement, "status") == "success")
                            leakCountry = GetJsonString(leakDoc.RootElement, "countryCode");
                    }
                }

                var serverLines = stunResults.Select(r =>
                    $"{r.Server}: {(string.IsNullOrEmpty(r.Ip) ? r.Error : r.Ip)} ({r.ElapsedMs} ms)");
                var extra = $"{string.Join("\r\n", serverLines)}\r\n本机网卡地址 (WebRTC 本地候选):\r\n{DnsProbe.GetLocalIpSummary()}";

                r10 = Verdicts.WebRtcVerdict(
                    stunIps,
                    exitIp,
                    leakCountry,
                    unsupported,
                    cfg.WebrtcFailOnUnsupported ?? true,
                    extra);
            }
            catch (Exception ex)
            {
                r10 = CheckResult.Create("webrtc", "WebRTC/UDP 泄漏", CheckStatus.Skip, $"检测异常：{ex.Message}", ex.ToString());
            }
            Emit(r10);

            return results;
        }
        finally
        {
            ipApiDoc?.Dispose();
            ipapiIsDoc?.Dispose();
        }
    }

    private static Dictionary<string, string> ParseTraceText(string body)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(body)) return map;
        foreach (var line in body.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var idx = line.IndexOf('=');
            if (idx > 0)
                map[line[..idx].Trim()] = line[(idx + 1)..].Trim();
        }
        return map;
    }

    private static string GetJsonString(JsonElement el, string propName)
    {
        if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(propName, out var prop))
            return "";
        return prop.ValueKind == JsonValueKind.String ? (prop.GetString() ?? "") : "";
    }

    private static string GetNestedString(JsonElement el, string objName, string propName)
    {
        if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(objName, out var sub) || sub.ValueKind != JsonValueKind.Object)
            return "";
        return GetJsonString(sub, propName);
    }

    private static bool GetJsonBool(JsonElement el, string propName)
    {
        if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(propName, out var prop))
            return false;
        return prop.ValueKind == JsonValueKind.True;
    }

    private static int? GetJsonIntNullable(JsonElement el, string propName)
    {
        if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(propName, out var prop))
            return null;
        return prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out var val) ? val : null;
    }
}
