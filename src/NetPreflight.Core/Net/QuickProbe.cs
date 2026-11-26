namespace NetPreflight.Core.Net;

public sealed record QuickProbeResult(
    bool Ok,
    string Ip,
    string CountryCode,
    string Source,
    long ElapsedMs,
    string Error);

public static class QuickProbe
{
    public static async Task<QuickProbeResult> RunAsync(
        string? proxy,
        int timeoutSec = 6,
        CancellationToken cancellationToken = default)
    {
        var resp = await HttpProbe.SendAsync(
                "https://claude.ai/cdn-cgi/trace",
                proxy: proxy,
                timeoutSec: timeoutSec,
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        var source = "claude.ai/cdn-cgi/trace";

        if (!resp.Ok || string.IsNullOrWhiteSpace(resp.Body))
        {
            resp = await HttpProbe.SendAsync(
                    "https://www.cloudflare.com/cdn-cgi/trace",
                    proxy: proxy,
                    timeoutSec: timeoutSec,
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            source = "cloudflare.com/cdn-cgi/trace";
        }

        if (!resp.Ok || string.IsNullOrWhiteSpace(resp.Body))
            return new QuickProbeResult(false, "", "", source, resp.ElapsedMs, resp.Error ?? "");

        string? ip = null;
        string? loc = null;
        foreach (var line in resp.Body.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var idx = line.IndexOf('=');
            if (idx <= 0) continue;
            var key = line[..idx].Trim();
            var val = line[(idx + 1)..].Trim();
            if (key.Equals("ip", StringComparison.OrdinalIgnoreCase))
                ip = val;
            else if (key.Equals("loc", StringComparison.OrdinalIgnoreCase))
                loc = val;
        }

        if (string.IsNullOrWhiteSpace(ip))
            return new QuickProbeResult(false, "", "", source, resp.ElapsedMs, "trace 未包含 ip 字段");

        return new QuickProbeResult(
            true,
            ip,
            (loc ?? "").Trim().ToUpperInvariant(),
            source,
            resp.ElapsedMs,
            "");
    }
}
