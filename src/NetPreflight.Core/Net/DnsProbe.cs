using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using DnsClient;

namespace NetPreflight.Core.Net;

public static partial class DnsProbe
{
    [GeneratedRegex(@"\b((?:\d{1,3}\.){3}\d{1,3})\b")]
    private static partial Regex Ipv4Regex();

    public static async Task<IReadOnlyList<string>> ProbeResolverIpsAsync(
        int timeoutSec = 5,
        Action<string>? log = null,
        CancellationToken cancellationToken = default)
    {
        var results = new List<string>();
        try
        {
            var options = new LookupClientOptions
            {
                UseCache = false,
                Timeout = TimeSpan.FromSeconds(Math.Clamp(timeoutSec, 2, 10)),
                Retries = 1
            };
            var client = new LookupClient(options);

            try
            {
                var akamai = await client.QueryAsync("whoami.akamai.net", QueryType.A, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                foreach (var a in akamai.Answers.ARecords())
                {
                    results.Add(a.Address.ToString());
                }
            }
            catch (Exception ex)
            {
                log?.Invoke($"whoami.akamai.net 解析失败：{ex.Message}");
            }

            try
            {
                var google = await client.QueryAsync("o-o.myaddr.l.google.com", QueryType.TXT, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                foreach (var txt in google.Answers.TxtRecords())
                {
                    var joined = string.Join(" ", txt.Text);
                    var match = Ipv4Regex().Match(joined);
                    if (match.Success)
                        results.Add(match.Groups[1].Value);
                }
            }
            catch (Exception ex)
            {
                log?.Invoke($"o-o.myaddr.l.google.com 解析失败：{ex.Message}");
            }
        }
        catch (Exception ex)
        {
            log?.Invoke($"DNS 探测初始化失败：{ex.Message}");
        }

        return results.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().ToList();
    }

    public static string GetLocalIpSummary()
    {
        try
        {
            var lines = new List<string>();
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up ||
                    nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                    continue;

                var props = nic.GetIPProperties();
                foreach (var uni in props.UnicastAddresses)
                {
                    if (uni.Address.AddressFamily is not (AddressFamily.InterNetwork or AddressFamily.InterNetworkV6))
                        continue;

                    var ipStr = uni.Address.ToString();
                    var pctIdx = ipStr.IndexOf('%');
                    if (pctIdx > 0) ipStr = ipStr[..pctIdx];

                    if (ipStr.StartsWith("127.", StringComparison.Ordinal) ||
                        ipStr.StartsWith("169.254.", StringComparison.Ordinal) ||
                        ipStr == "::1" ||
                        ipStr.StartsWith("fe80:", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var tag = (uni.Address.AddressFamily == AddressFamily.InterNetworkV6 &&
                               (ipStr.StartsWith('2') || ipStr.StartsWith('3')))
                        ? " (公网 IPv6，WebRTC 可能暴露)"
                        : "";
                    lines.Add($"{nic.Name}: {ipStr}{tag}");
                }
            }

            return lines.Count > 0 ? string.Join("\r\n", lines) : "未检测到有效本机地址";
        }
        catch
        {
            return "无法枚举本机地址";
        }
    }
}
