using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Text;

namespace NetPreflight.Core.Net;

public sealed record HttpResult(bool Ok, int StatusCode, string Body, int ElapsedMs, string? Error);

public static class HttpProbe
{
    private static readonly ConcurrentDictionary<string, HttpClient> Clients = new(StringComparer.Ordinal);

    public static async Task<HttpResult> SendAsync(
        string url,
        HttpMethod? method = null,
        string? body = null,
        string? proxy = null,
        int timeoutSec = 8,
        CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var key = string.IsNullOrWhiteSpace(proxy) ? "__DIRECT__" : proxy.Trim();
            var client = Clients.GetOrAdd(key, CreateClient);

            using var req = new HttpRequestMessage(method ?? HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0.0.0 Safari/537.36");
            req.Headers.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
            if (method == HttpMethod.Post && body is not null)
                req.Content = new StringContent(body, Encoding.UTF8, "application/json");

            var effectiveTimeout = timeoutSec > 0 ? timeoutSec : 8;
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(effectiveTimeout));

            using var resp = await client.SendAsync(req, cts.Token).ConfigureAwait(false);
            var respBody = await resp.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
            sw.Stop();

            return new HttpResult(
                resp.IsSuccessStatusCode,
                (int)resp.StatusCode,
                respBody,
                (int)sw.ElapsedMilliseconds,
                null);
        }
        catch (Exception ex)
        {
            sw.Stop();
            var msg = ex.InnerException is not null
                ? $"{ex.Message} ({ex.InnerException.Message})"
                : ex.Message;
            return new HttpResult(false, 0, "", (int)sw.ElapsedMilliseconds, msg);
        }
    }

    private static HttpClient CreateClient(string key)
    {
        var handler = new HttpClientHandler();
        if (key == "__DIRECT__")
        {
            handler.UseProxy = false;
        }
        else
        {
            handler.UseProxy = true;
            handler.Proxy = new WebProxy(key);
        }

        return new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(120)
        };
    }
}
