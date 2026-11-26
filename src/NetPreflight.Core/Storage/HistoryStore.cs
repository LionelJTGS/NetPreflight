using System.Text;
using System.Text.Json;

namespace NetPreflight.Core.Storage;

public static class HistoryStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    public static List<HistoryEntry> Load(AppPaths paths)
    {
        try
        {
            if (File.Exists(paths.HistoryPath))
            {
                var raw = File.ReadAllText(paths.HistoryPath, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(raw)) return [];
                return JsonSerializer.Deserialize<List<HistoryEntry>>(raw, JsonOptions) ?? [];
            }
        }
        catch (Exception ex)
        {
            paths.WriteLog($"读取 history.json 失败：{ex.Message}");
        }
        return [];
    }

    public static void Save(AppPaths paths, IReadOnlyList<HistoryEntry> entries)
    {
        try
        {
            paths.EnsureDataDir();
            var trimmed = entries.Count > 200
                ? entries.Skip(entries.Count - 200).ToList()
                : entries.ToList();
            var json = JsonSerializer.Serialize(trimmed, JsonOptions);
            File.WriteAllText(paths.HistoryPath, json, new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            paths.WriteLog($"保存 history.json 失败：{ex.Message}");
        }
    }

    public static void Clear(AppPaths paths)
    {
        Save(paths, []);
    }
}
