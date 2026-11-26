using System.Text.Json;
using System.Text.Json.Serialization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;

namespace NetPreflight.App.Services;

public static class WorldMapData
{
    private sealed class MapJsonDto
    {
        [JsonPropertyName("w")]
        public double W { get; set; }

        [JsonPropertyName("h")]
        public double H { get; set; }

        [JsonPropertyName("shapes")]
        public Dictionary<string, string>? Shapes { get; set; }

        [JsonPropertyName("points")]
        public Dictionary<string, double[]>? Points { get; set; }
    }

    private sealed class LoadedMap
    {
        public required IReadOnlyDictionary<string, Geometry> Shapes { get; init; }
        public required IReadOnlyDictionary<string, Point> Points { get; init; }
    }

    private static readonly Lazy<LoadedMap> Cached = new(LoadInternal);

    public static IReadOnlyDictionary<string, Geometry> Shapes => Cached.Value.Shapes;
    public static int PointCount => Cached.Value.Points.Count;

    public static bool TryGetPoint(string? iso, out Point point)
    {
        if (!string.IsNullOrWhiteSpace(iso))
            return Cached.Value.Points.TryGetValue(iso.Trim().ToUpperInvariant(), out point);
        point = default;
        return false;
    }

    private static LoadedMap LoadInternal()
    {
        var shapes = new Dictionary<string, Geometry>(StringComparer.OrdinalIgnoreCase);
        var points = new Dictionary<string, Point>(StringComparer.OrdinalIgnoreCase);

        try
        {
            var uri = new Uri("avares://NetPreflight.App/Assets/Map/worldmap.json");
            using var stream = AssetLoader.Open(uri);
            var dto = JsonSerializer.Deserialize<MapJsonDto>(stream, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            });

            if (dto?.Shapes is not null)
            {
                foreach (var (cc, pathData) in dto.Shapes)
                {
                    if (string.IsNullOrWhiteSpace(cc) || string.IsNullOrWhiteSpace(pathData))
                        continue;
                    try
                    {
                        shapes[cc.Trim().ToUpperInvariant()] = Geometry.Parse(pathData);
                    }
                    catch
                    {
                        // 忽略单条解析异常
                    }
                }
            }

            if (dto?.Points is not null)
            {
                foreach (var (cc, coords) in dto.Points)
                {
                    if (!string.IsNullOrWhiteSpace(cc) && coords is { Length: >= 2 })
                        points[cc.Trim().ToUpperInvariant()] = new Point(coords[0], coords[1]);
                }
            }
        }
        catch
        {
            // 加载失败时静默降级返回空集合
        }

        return new LoadedMap { Shapes = shapes, Points = points };
    }
}
