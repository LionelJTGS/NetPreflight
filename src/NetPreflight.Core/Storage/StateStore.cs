using System.Text;
using System.Text.Json;

namespace NetPreflight.Core.Storage;

public sealed record AppState(string WorkDir, string LaunchTarget);

public static class StateStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    public static AppState Load(AppPaths paths)
    {
        try
        {
            if (File.Exists(paths.StatePath))
            {
                var raw = File.ReadAllText(paths.StatePath, Encoding.UTF8);
                var loaded = JsonSerializer.Deserialize<AppState>(raw, JsonOptions);
                if (loaded is not null)
                    return new AppState(loaded.WorkDir ?? "", loaded.LaunchTarget ?? "");
            }
        }
        catch (Exception ex)
        {
            paths.WriteLog($"读取 state.json 失败：{ex.Message}");
        }
        return new AppState("", "");
    }

    public static void SaveMerge(AppPaths paths, string? workDir = null, string? launchTarget = null)
    {
        try
        {
            paths.EnsureDataDir();
            var existing = Load(paths);
            var nextWorkDir = workDir is not null ? workDir : existing.WorkDir;
            var nextTarget = !string.IsNullOrWhiteSpace(launchTarget) ? launchTarget : existing.LaunchTarget;
            var next = new AppState(nextWorkDir, nextTarget);
            var json = JsonSerializer.Serialize(next, JsonOptions);
            File.WriteAllText(paths.StatePath, json, new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            paths.WriteLog($"保存 state.json 失败：{ex.Message}");
        }
    }
}
