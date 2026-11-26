using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace NetPreflight.App.Services;

public static class FlagService
{
    private static readonly ConcurrentDictionary<string, Bitmap?> FlagCache = new(StringComparer.OrdinalIgnoreCase);
    private static Dictionary<string, string>? _countries;
    private static readonly object CountriesLock = new();

    public static Bitmap? GetFlag(string? iso2)
    {
        if (string.IsNullOrWhiteSpace(iso2)) return null;
        var code = iso2.Trim().ToLowerInvariant();
        if (code.Length != 2) return null;

        return FlagCache.GetOrAdd(code, static c =>
        {
            try
            {
                var uri = new Uri($"avares://NetPreflight.App/Assets/Flags/{c}.png");
                if (!AssetLoader.Exists(uri)) return null;
                using var stream = AssetLoader.Open(uri);
                return new Bitmap(stream);
            }
            catch
            {
                return null;
            }
        });
    }

    public static string GetCountryName(string? iso2)
    {
        if (string.IsNullOrWhiteSpace(iso2)) return "";
        var code = iso2.Trim().ToLowerInvariant();
        var map = EnsureCountries();
        if (map.TryGetValue(code, out var name) && !string.IsNullOrWhiteSpace(name))
            return name;

        try
        {
            if (code.Length == 2)
            {
                var ri = new RegionInfo(code.ToUpperInvariant());
                if (!string.IsNullOrWhiteSpace(ri.DisplayName))
                    return ri.DisplayName;
            }
        }
        catch
        {
            // 回退代码本身
        }

        return iso2.Trim().ToUpperInvariant();
    }

    private static Dictionary<string, string> EnsureCountries()
    {
        if (_countries is not null) return _countries;
        lock (CountriesLock)
        {
            if (_countries is not null) return _countries;
            try
            {
                var uri = new Uri("avares://NetPreflight.App/Assets/Flags/countries.json");
                if (AssetLoader.Exists(uri))
                {
                    using var stream = AssetLoader.Open(uri);
                    var loaded = JsonSerializer.Deserialize<Dictionary<string, string>>(stream);
                    if (loaded is not null)
                    {
                        _countries = new Dictionary<string, string>(loaded, StringComparer.OrdinalIgnoreCase);
                        return _countries;
                    }
                }
            }
            catch
            {
                // 回退空映射
            }
            _countries = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            return _countries;
        }
    }
}
