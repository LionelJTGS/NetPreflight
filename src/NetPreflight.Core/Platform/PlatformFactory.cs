namespace NetPreflight.Core.Platform;

public static class PlatformFactory
{
    public static IPlatform CreateDefault()
    {
        if (OperatingSystem.IsWindows())
            return new WindowsPlatform();
        if (OperatingSystem.IsMacOS())
            return new MacPlatform();

        throw new PlatformNotSupportedException("仅支持 Windows 与 macOS 平台。");
    }
}
