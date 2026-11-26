using System.Collections.Concurrent;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace NetPreflight.App.Services;

public static class TrayIconRenderer
{
    private static readonly Lazy<Bitmap?> BaseBitmap = new(LoadBaseBitmap);
    private static readonly ConcurrentDictionary<string, WindowIcon?> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static WindowIcon? Create(string state)
    {
        try
        {
            var key = string.IsNullOrWhiteSpace(state) ? "none" : state.Trim().ToLowerInvariant();
            return Cache.GetOrAdd(key, CreateInternal);
        }
        catch
        {
            return null;
        }
    }

    private static Bitmap? LoadBaseBitmap()
    {
        try
        {
            using var stream = AssetLoader.Open(new Uri("avares://NetPreflight.App/Assets/icon.png"));
            return new Bitmap(stream);
        }
        catch
        {
            return null;
        }
    }

    private static WindowIcon? CreateInternal(string key)
    {
        try
        {
            var baseBmp = BaseBitmap.Value;
            if (baseBmp is null) return null;

            if (key == "none")
                return new WindowIcon(baseBmp);

            var hex = key switch
            {
                "running" => "#2563EB",
                "green" => "#16A34A",
                "yellow" => "#F59E0B",
                "red" => "#DC2626",
                _ => null
            };
            if (hex is null)
                return new WindowIcon(baseBmp);

            var rtb = new RenderTargetBitmap(new PixelSize(64, 64), new Vector(96, 96));
            using (var ctx = rtb.CreateDrawingContext())
            {
                ctx.DrawImage(baseBmp, new Rect(0, 0, 64, 64));
                var center = new Point(46, 46);
                ctx.DrawEllipse(Brushes.White, null, center, 17, 17);
                ctx.DrawEllipse(new SolidColorBrush(Color.Parse(hex)), null, center, 13, 13);
            }
            return new WindowIcon(rtb);
        }
        catch
        {
            return null;
        }
    }
}
