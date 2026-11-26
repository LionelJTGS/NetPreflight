namespace NetPreflight.Core.Platform;

public sealed record LocaleSnapshot(
    int SysOffsetSec,
    string CultureRegion,
    string HomeRegion,
    string ExtraDetail);

public sealed record DesktopApp(string Kind, string Value, string Display);

public sealed record LaunchResult(bool Ok, string Message);

public interface IPlatform
{
    string DataDir { get; }
    (bool Enabled, string Raw) GetSystemProxy();
    LocaleSnapshot GetLocale();
    DesktopApp? FindClaudeDesktop(string? manualPath);
    bool IsClaudeDesktopRunning();
    LaunchResult LaunchClaudeDesktop(DesktopApp app, bool restart);
    string? FindClaudeCode(string command);
    LaunchResult LaunchClaudeCode(string claudePath, string args, string workDir, string? injectProxy, bool useWindowsTerminal);
    void OpenFile(string path);
    bool OpenSystemSettings(AdviceAction action);
}
