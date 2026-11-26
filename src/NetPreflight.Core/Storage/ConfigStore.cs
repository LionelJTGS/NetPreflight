using System.Text;
using System.Text.Json;
using NetPreflight.Core.Models;

namespace NetPreflight.Core.Storage;

public static class ConfigStore
{
    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    public static AppConfig ParseJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return AppConfig.CreateDefault();

        var loaded = JsonSerializer.Deserialize<AppConfig>(json, ReadOptions) ?? AppConfig.CreateDefault();
        return loaded.EnsureDefaults();
    }

    public static AppConfig Load(AppPaths paths)
    {
        paths.EnsureDataDir();
        if (!File.Exists(paths.ConfigPath))
        {
            var defaults = AppConfig.CreateDefault();
            Save(paths, defaults);
            return defaults;
        }

        try
        {
            var raw = File.ReadAllText(paths.ConfigPath, Encoding.UTF8);
            return ParseJson(raw);
        }
        catch (Exception ex)
        {
            paths.WriteLog($"读取配置文件失败，已回退默认配置：{ex.Message}");
            return AppConfig.CreateDefault();
        }
    }

    public static void Save(AppPaths paths, AppConfig config)
    {
        try
        {
            paths.EnsureDataDir();
            var json = JsonSerializer.Serialize(config.EnsureDefaults(), WriteOptions);
            File.WriteAllText(paths.ConfigPath, json, new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            paths.WriteLog($"保存配置文件失败：{ex.Message}");
        }
    }
}
