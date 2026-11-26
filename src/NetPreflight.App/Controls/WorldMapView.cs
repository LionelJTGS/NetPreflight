using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using NetPreflight.App.Services;

namespace NetPreflight.App.Controls;

public sealed class WorldMapView : Control
{
    private const double MapW = 720.0;
    private const double MapH = 290.0;

    private string? _originIso;
    private string? _destIso;
    private bool _showArc;
    private double _arcProgress;
    private double _pinPulse;
    private string _pinBrushKey = "Accent";

    public string? OriginIso
    {
        get => _originIso;
        set { _originIso = value; InvalidateVisual(); }
    }

    public string? DestIso
    {
        get => _destIso;
        set { _destIso = value; InvalidateVisual(); }
    }

    public bool ShowArc
    {
        get => _showArc;
        set { _showArc = value; InvalidateVisual(); }
    }

    public double ArcProgress
    {
        get => _arcProgress;
        set { _arcProgress = Math.Clamp(value, 0.0, 1.0); InvalidateVisual(); }
    }

    public double PinPulse
    {
        get => _pinPulse;
        set { _pinPulse = Math.Clamp(value, 0.0, 1.0); InvalidateVisual(); }
    }

    public string PinBrushKey
    {
        get => _pinBrushKey;
        set { _pinBrushKey = string.IsNullOrWhiteSpace(value) ? "Accent" : value; InvalidateVisual(); }
    }

    public WorldMapView()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 4 || h <= 4) return;

        var s = Math.Min(w / MapW, h / MapH);
        if (s <= 0) return;

        var ox = (w - MapW * s) / 2.0;
        var oy = (h - MapH * s) / 2.0;
        var matrix = new Matrix(s, 0, 0, s, ox, oy);

        using var _ = context.PushTransform(matrix);

        var landBrush = GetBrush("MapLand");
        var borderBrush = GetBrush("CardBackground");
        var accentBrush = GetBrush("Accent");
        var pinBrush = GetBrush(PinBrushKey) ?? accentBrush;
        var destHighlight = pinBrush is not null ? WithOpacity(pinBrush, 0.55) : landBrush;
        var outlinePen = borderBrush is not null ? new Pen(borderBrush, 0.5 / s) : null;

        var destUpper = DestIso?.Trim().ToUpperInvariant();
        foreach (var (cc, geom) in WorldMapData.Shapes)
        {
            var isDest = !string.IsNullOrEmpty(destUpper) &&
                         string.Equals(cc, destUpper, StringComparison.OrdinalIgnoreCase);
            var fill = isDest ? destHighlight : landBrush;
            context.DrawGeometry(fill, outlinePen, geom);
        }

        var hasDest = WorldMapData.TryGetPoint(DestIso, out var pDest);
        var hasOrigin = WorldMapData.TryGetPoint(OriginIso, out var pOrigin);

        if (ShowArc && hasOrigin && hasDest && accentBrush is not null)
        {
            var dx = pDest.X - pOrigin.X;
            var dy = pDest.Y - pOrigin.Y;
            var dist = Math.Sqrt(dx * dx + dy * dy);
            var lift = Math.Max(28.0, dist * 0.35);
            var pCtrl = new Point((pOrigin.X + pDest.X) / 2.0, (pOrigin.Y + pDest.Y) / 2.0 - lift);

            var fullPen = new Pen(
                WithOpacity(accentBrush, 0.25),
                1.5 / s,
                new DashStyle([2.0, 3.0], 0));
            DrawQuadCurve(context, fullPen, pOrigin, pCtrl, pDest, 48, 1.0);

            if (ArcProgress > 0.001)
            {
                var solidPen = new Pen(accentBrush, 2.0 / s, lineCap: PenLineCap.Round);
                var tip = DrawQuadCurve(context, solidPen, pOrigin, pCtrl, pDest, 48, ArcProgress);
                context.DrawEllipse(accentBrush, null, tip, 3.5 / s, 3.5 / s);
            }

            var originBrush = GetBrush("TextSecondary") ?? accentBrush;
            context.DrawEllipse(originBrush, null, pOrigin, 3.0 / s, 3.0 / s);
        }

        if (hasDest && (!ShowArc || ArcProgress >= 1.0) && pinBrush is not null)
        {
            if (PinPulse > 0.0 && PinPulse < 1.0)
            {
                var pulseRadius = (5.0 + 16.0 * PinPulse) / s;
                var pulseBrush = WithOpacity(pinBrush, (1.0 - PinPulse) * 0.6);
                context.DrawEllipse(pulseBrush, null, pDest, pulseRadius, pulseRadius);
            }

            context.DrawEllipse(Brushes.White, null, pDest, 5.5 / s, 5.5 / s);
            context.DrawEllipse(pinBrush, null, pDest, 4.0 / s, 4.0 / s);
        }
    }

    private static Point DrawQuadCurve(
        DrawingContext context,
        IPen pen,
        Point p0,
        Point p1,
        Point p2,
        int segments,
        double tMax)
    {
        var steps = Math.Max(1, (int)Math.Ceiling(segments * tMax));
        var prev = p0;
        for (var i = 1; i <= steps; i++)
        {
            var t = tMax * i / steps;
            var u = 1.0 - t;
            var curr = new Point(
                u * u * p0.X + 2.0 * u * t * p1.X + t * t * p2.X,
                u * u * p0.Y + 2.0 * u * t * p1.Y + t * t * p2.Y);
            context.DrawLine(pen, prev, curr);
            prev = curr;
        }
        return prev;
    }

    private IBrush? GetBrush(string key, double opacity = 1.0)
    {
        if (this.TryFindResource(key, ActualThemeVariant, out var val) && val is IBrush b)
            return opacity >= 0.999 ? b : WithOpacity(b, opacity);
        return null;
    }

    private static IBrush WithOpacity(IBrush brush, double opacity)
    {
        if (brush is ISolidColorBrush sb)
            return new SolidColorBrush(sb.Color, Math.Clamp(opacity, 0.0, 1.0));
        return brush;
    }
}
