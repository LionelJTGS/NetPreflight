namespace NetPreflight.Core.Models;

public sealed record ProxyInfo(
    string Target,
    string? EnvProxy,
    bool SystemProxyEnabled,
    string SystemProxyRaw,
    string? SystemProxy,
    string? Effective,
    string Source,
    bool Inject,
    bool SocksUnsupported);
