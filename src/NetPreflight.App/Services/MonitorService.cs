using Avalonia.Threading;
using NetPreflight.Core;
using NetPreflight.Core.Models;
using NetPreflight.Core.Net;
using NetPreflight.Core.Storage;

namespace NetPreflight.App.Services;

public sealed class MonitorService : IDisposable
{
    private readonly AppPaths _paths;
    private readonly Func<(AppConfig Config, string? Proxy)> _contextProvider;
    private readonly Func<string?, int, CancellationToken, Task<QuickProbeResult>> _probeFunc;
    private readonly DispatcherTimer _timer;

    private string? _baselineIp;
    private string? _baselineCountry;
    private bool _isRunningProbe;
    private bool _connectionLostNotified;
    private CancellationTokenSource? _probeCts;

    public bool IsEnabled { get; private set; }
    public int IntervalMinutes { get; private set; } = 5;
    public string LastProbeText { get; private set; } = "尚未探测";
    public string StatusSummary { get; private set; } = "监测待命中";

    public event Action<MonitorAlert>? AlertTriggered;
    public event Action? StateChanged;

    public MonitorService(
        AppPaths paths,
        Func<(AppConfig Config, string? Proxy)> contextProvider,
        Func<string?, int, CancellationToken, Task<QuickProbeResult>>? probeFunc = null)
    {
        _paths = paths;
        _contextProvider = contextProvider;
        _probeFunc = probeFunc ?? QuickProbe.RunAsync;
        _timer = new DispatcherTimer();
        _timer.Tick += async (_, _) => await ProbeNowAsync().ConfigureAwait(true);
    }

    public void SetBaseline(string? ip, string? country)
    {
        if (!string.IsNullOrWhiteSpace(ip))
            _baselineIp = ip.Trim();
        if (!string.IsNullOrWhiteSpace(country))
            _baselineCountry = country.Trim().ToUpperInvariant();

        _connectionLostNotified = false;
        if (!string.IsNullOrWhiteSpace(_baselineIp))
        {
            StatusSummary = string.IsNullOrWhiteSpace(_baselineCountry)
                ? $"正常 · {_baselineIp}"
                : $"正常 · {_baselineCountry} ({_baselineIp})";
        }
        StateChanged?.Invoke();
    }

    public void Configure(bool enabled, int intervalMinutes)
    {
        IsEnabled = enabled;
        IntervalMinutes = Math.Max(1, intervalMinutes);
        _timer.Interval = TimeSpan.FromMinutes(IntervalMinutes);

        if (enabled)
        {
            if (!_timer.IsEnabled)
                _timer.Start();
            if (StatusSummary == "监测已暂停" || StatusSummary == "监测待命中")
                StatusSummary = string.IsNullOrWhiteSpace(_baselineIp) ? "后台监测中" : $"正常 · {_baselineCountry} ({_baselineIp})";
        }
        else
        {
            _timer.Stop();
            _probeCts?.Cancel();
            StatusSummary = "监测已暂停";
        }

        StateChanged?.Invoke();
    }

    public async Task ProbeNowAsync()
    {
        if (!IsEnabled || _isRunningProbe)
            return;

        _isRunningProbe = true;
        _probeCts?.Cancel();
        _probeCts?.Dispose();
        _probeCts = new CancellationTokenSource();
        var ct = _probeCts.Token;

        try
        {
            var (cfg, proxy) = _contextProvider();
            var timeout = Math.Clamp(cfg.TimeoutSec ?? 6, 3, 10);
            var probe = await Task.Run(() => _probeFunc(proxy, timeout, ct), ct).ConfigureAwait(true);

            if (ct.IsCancellationRequested || !IsEnabled)
                return;

            LastProbeText = DateTime.Now.ToString("HH:mm:ss");
            var unsupported = cfg.UnsupportedCountries ?? [];
            var alert = MonitorDecision.Evaluate(probe, _baselineIp, _baselineCountry, unsupported);

            if (!probe.Ok || string.IsNullOrWhiteSpace(probe.Ip))
            {
                StatusSummary = "连接异常";
                if (alert is not null && !_connectionLostNotified)
                {
                    _connectionLostNotified = true;
                    AlertTriggered?.Invoke(alert);
                }
            }
            else
            {
                _connectionLostNotified = false;
                var prevIp = _baselineIp;
                var prevCc = _baselineCountry;
                var changed = !string.Equals(prevIp, probe.Ip, StringComparison.OrdinalIgnoreCase) ||
                              !string.Equals(prevCc, probe.CountryCode, StringComparison.OrdinalIgnoreCase);

                if (changed && (!string.IsNullOrWhiteSpace(prevIp) || !string.IsNullOrWhiteSpace(prevCc)))
                {
                    AppendHistoryEntry(probe.Ip, probe.CountryCode);
                }

                _baselineIp = probe.Ip;
                _baselineCountry = probe.CountryCode;

                StatusSummary = string.IsNullOrEmpty(probe.CountryCode)
                    ? $"正常 · {probe.Ip}"
                    : $"正常 · {probe.CountryCode} ({probe.Ip})";

                if (alert is not null)
                    AlertTriggered?.Invoke(alert);
            }
        }
        catch (OperationCanceledException)
        {
            // 忽略取消
        }
        catch (Exception ex)
        {
            _paths.WriteLog($"后台监测探测异常：{ex.Message}");
            LastProbeText = DateTime.Now.ToString("HH:mm:ss");
            StatusSummary = "探测异常";
        }
        finally
        {
            _isRunningProbe = false;
            StateChanged?.Invoke();
        }
    }

    private void AppendHistoryEntry(string ip, string countryCode)
    {
        try
        {
            var hist = HistoryStore.Load(_paths);
            hist.Add(new HistoryEntry(DateTimeOffset.Now.ToString("o"), ip, countryCode, ""));
            HistoryStore.Save(_paths, hist);
        }
        catch (Exception ex)
        {
            _paths.WriteLog($"后台监测写入历史失败：{ex.Message}");
        }
    }

    public void Dispose()
    {
        _timer.Stop();
        _probeCts?.Cancel();
        _probeCts?.Dispose();
    }
}
