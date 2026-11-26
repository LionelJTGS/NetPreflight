using NetPreflight.Core.Platform;

namespace NetPreflight.Core.Storage;

public sealed class AppPaths
{
    public string DataDir { get; }
    public string ConfigPath => Path.Combine(DataDir, "config.json");
    public string StatePath => Path.Combine(DataDir, "state.json");
    public string HistoryPath => Path.Combine(DataDir, "history.json");
    public string LogPath => Path.Combine(DataDir, "log.txt");

    public AppPaths(IPlatform platform) : this(platform.DataDir)
    {
    }

    public AppPaths(string dataDir)
    {
        DataDir = dataDir;
    }

    public void EnsureDataDir()
    {
        if (!Directory.Exists(DataDir))
            Directory.CreateDirectory(DataDir);
    }

    public void WriteLog(string message)
    {
        try
        {
            EnsureDataDir();
            var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}";
            File.AppendAllText(LogPath, line, System.Text.Encoding.UTF8);
        }
        catch
        {
            // 日志写入失败不应中断主流程
        }
    }
}
