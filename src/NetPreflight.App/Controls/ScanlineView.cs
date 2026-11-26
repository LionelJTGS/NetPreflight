using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace NetPreflight.App.Controls;

public sealed class ScanlineView : Control
{
    public ScanlineView()
    {
        IsHitTestVisible = false;
    }

    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 0 || h <= 0) return;

        for (double y = 0; y < h; y += 3.0)
            context.FillRectangle(Brushes.Black, new Rect(0, y, w, 1.0));
    }
}
