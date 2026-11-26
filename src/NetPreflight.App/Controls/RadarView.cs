using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace NetPreflight.App.Controls;

public sealed class RadarView : Control
{
    public static readonly StyledProperty<bool> IsSweepingProperty =
        AvaloniaProperty.Register<RadarView, bool>(nameof(IsSweeping));

    public bool IsSweeping
    {
        get => GetValue(IsSweepingProperty);
        set => SetValue(IsSweepingProperty, value);
    }

    private readonly DispatcherTimer _timer;
    private readonly string[] _dotStates = new string[10];
    private readonly long[] _litTicks = new long[10];
    private double _sweepDeg = -90;
    private bool _attached;

    static RadarView()
    {
        IsSweepingProperty.Changed.AddClassHandler<RadarView>((v, _) => v.OnSweepingChanged());
    }

    public RadarView()
    {
        for (var i = 0; i < _dotStates.Length; i++)
            _dotStates[i] = "pending";

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _timer.Tick += OnTick;
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    public void SetDotStates(IReadOnlyList<string> states)
    {
        var now = Environment.TickCount64;
        var litAny = false;
        var count = Math.Min(10, states.Count);
        for (var i = 0; i < count; i++)
        {
            var next = states[i] ?? "pending";
            if (string.Equals(_dotStates[i], "pending", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(next, "pending", StringComparison.OrdinalIgnoreCase))
            {
                _litTicks[i] = now;
                litAny = true;
            }
            _dotStates[i] = next;
        }

        if (litAny)
            UpdateTimerRunning();
        InvalidateVisual();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;
        UpdateTimerRunning();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _attached = false;
        _timer.Stop();
    }

    private void OnSweepingChanged()
    {
        UpdateTimerRunning();
        InvalidateVisual();
    }

    private bool HasActiveGlow()
    {
        var now = Environment.TickCount64;
        for (var i = 0; i < _litTicks.Length; i++)
        {
            if (_litTicks[i] > 0 && now - _litTicks[i] < 700)
                return true;
        }
        return false;
    }

    private void UpdateTimerRunning()
    {
        if (!_attached)
        {
            _timer.Stop();
            return;
        }

        if (IsSweeping || HasActiveGlow())
        {
            if (!_timer.IsEnabled)
                _timer.Start();
        }
        else
        {
            _timer.Stop();
        }
    }

    private void OnTick(object? sender, EventArgs e)
    {
        if (IsSweeping)
            _sweepDeg = (_sweepDeg + 4.0) % 360.0;

        if (!IsSweeping && !HasActiveGlow())
            _timer.Stop();

        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        var r = Math.Min(w, h) / 2.0 - 2.0;
        if (r <= 4) return;

        var center = new Point(w / 2.0, h / 2.0);
        var bgBrush = GetBrush("SubtleSurface");
        var lineBrush = GetBrush("CardBorder");
        var accentBrush = GetBrush("Accent");

        context.DrawEllipse(bgBrush, null, center, r, r);

        if (lineBrush is not null)
        {
            var ringPen = new Pen(lineBrush, 1.0);
            context.DrawEllipse(null, ringPen, center, r * 0.33, r * 0.33);
            context.DrawEllipse(null, ringPen, center, r * 0.66, r * 0.66);
            context.DrawEllipse(null, ringPen, center, r, r);
            context.DrawLine(ringPen, new Point(center.X - r, center.Y), new Point(center.X + r, center.Y));
            context.DrawLine(ringPen, new Point(center.X, center.Y - r), new Point(center.X, center.Y + r));
        }

        if (IsSweeping && accentBrush is not null)
        {
            double[] alphas = [0.35, 0.25, 0.15, 0.07];
            for (var s = 0; s < alphas.Length; s++)
            {
                var startDeg = _sweepDeg - (s + 1) * 10.0;
                var endDeg = _sweepDeg - s * 10.0;
                var pStart = PointAt(center, r, startDeg);
                var pEnd = PointAt(center, r, endDeg);

                var sg = new StreamGeometry();
                using (var gctx = sg.Open())
                {
                    gctx.BeginFigure(center, true);
                    gctx.LineTo(pStart);
                    gctx.ArcTo(pEnd, new Size(r, r), 0, isLargeArc: false, SweepDirection.Clockwise);
                    gctx.EndFigure(true);
                }

                context.DrawGeometry(WithOpacity(accentBrush, alphas[s]), null, sg);
            }

            var scanEnd = PointAt(center, r, _sweepDeg);
            context.DrawLine(new Pen(accentBrush, 2.0), center, scanEnd);
        }

        var now = Environment.TickCount64;
        for (var i = 0; i < 10; i++)
        {
            var state = _dotStates[i];
            var pt = PointAt(center, r * 0.68, i * 36.0 - 90.0);

            if (string.Equals(state, "pending", StringComparison.OrdinalIgnoreCase))
            {
                var skipBrush = GetBrush("SkipBrush", 0.5);
                if (skipBrush is not null)
                    context.DrawEllipse(skipBrush, null, pt, 2.5, 2.5);
                continue;
            }

            var brushKey = state.ToLowerInvariant() switch
            {
                "pass" => "PassBrush",
                "warn" => "WarnBrush",
                "fail" => "FailBrush",
                _ => "SkipBrush"
            };
            var dotBrush = GetBrush(brushKey);
            if (dotBrush is null) continue;

            if (_litTicks[i] > 0)
            {
                var elapsed = now - _litTicks[i];
                if (elapsed >= 0 && elapsed < 700)
                {
                    var t = elapsed / 700.0;
                    var glowRadius = 4.5 + 8.0 * (1.0 - t);
                    var glowBrush = WithOpacity(dotBrush, 0.5 * (1.0 - t));
                    context.DrawEllipse(glowBrush, null, pt, glowRadius, glowRadius);
                }
            }

            context.DrawEllipse(dotBrush, null, pt, 4.5, 4.5);
        }
    }

    private static Point PointAt(Point center, double radius, double deg)
    {
        var rad = deg * Math.PI / 180.0;
        return new Point(center.X + radius * Math.Cos(rad), center.Y + radius * Math.Sin(rad));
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
