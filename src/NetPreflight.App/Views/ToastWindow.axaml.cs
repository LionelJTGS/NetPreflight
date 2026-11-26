using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Material.Icons;
using NetPreflight.App.Services;
using NetPreflight.Core;

namespace NetPreflight.App.Views;

public partial class ToastWindow : Window
{
    private readonly DispatcherTimer _autoCloseTimer;
    private Action? _viewDetailsHandler;
    private bool _positioned;

    public ToastWindow()
    {
        InitializeComponent();

        _autoCloseTimer = new DispatcherTimer();
        _autoCloseTimer.Tick += (_, _) =>
        {
            _autoCloseTimer.Stop();
            Close();
        };

        CloseBtn.Click += (_, _) => Close();
        DismissBtn.Click += (_, _) => Close();
        DetailsBtn.Click += (_, _) =>
        {
            var handler = _viewDetailsHandler;
            Close();
            handler?.Invoke();
        };

        Opened += async (_, _) =>
        {
            PositionBottomRight();
            Opacity = 0;
            var fadeIn = new Animation
            {
                Duration = TimeSpan.FromMilliseconds(200),
                Easing = new CubicEaseOut(),
                FillMode = FillMode.Forward,
                Children =
                {
                    new KeyFrame { Cue = new Cue(0), Setters = { new Setter(OpacityProperty, 0.0) } },
                    new KeyFrame { Cue = new Cue(1), Setters = { new Setter(OpacityProperty, 1.0) } }
                }
            };
            try { await fadeIn.RunAsync(this, CancellationToken.None); } catch { }
            Opacity = 1;
        };

        LayoutUpdated += (_, _) =>
        {
            if (!_positioned && Bounds.Height > 0)
            {
                PositionBottomRight();
                _positioned = true;
            }
        };

        Closed += (_, _) => _autoCloseTimer.Stop();
    }

    public void Configure(MonitorAlert alert, Action? onViewDetails, int autoCloseSec = 8)
    {
        _viewDetailsHandler = onViewDetails;
        TitleText.Text = alert.Title;
        MessageText.Text = alert.Message;
        TimeText.Text = $"{DateTime.Now:HH:mm:ss} · 后台监测";

        var brushKey = alert.IsSevere ? "FailBrush"
            : alert.Kind == MonitorAlertKind.CountryChanged ? "WarnBrush"
            : "Accent";
        if (Application.Current is not null &&
            Application.Current.TryFindResource(brushKey, ActualThemeVariant, out var obj) &&
            obj is IBrush brush)
        {
            AccentBar.Background = brush;
            KindIcon.Foreground = brush;
        }

        var prevFlag = !string.IsNullOrWhiteSpace(alert.PreviousCountry)
            ? FlagService.GetFlag(alert.PreviousCountry)
            : null;
        var currFlag = !string.IsNullOrWhiteSpace(alert.CurrentCountry)
            ? FlagService.GetFlag(alert.CurrentCountry)
            : null;

        PrevFlagBorder.IsVisible = prevFlag is not null && currFlag is not null;
        PrevFlagImg.Source = prevFlag;
        ArrowIcon.IsVisible = prevFlag is not null && currFlag is not null;

        CurrFlagBorder.IsVisible = currFlag is not null;
        CurrFlagImg.Source = currFlag;
        KindIcon.IsVisible = currFlag is null;

        KindIcon.Kind = alert.Kind switch
        {
            MonitorAlertKind.ConnectionLost => MaterialIconKind.WifiOff,
            MonitorAlertKind.UnsupportedCountry => MaterialIconKind.AlertOctagon,
            MonitorAlertKind.CountryChanged => MaterialIconKind.SwapHorizontalBold,
            _ => MaterialIconKind.IpNetworkOutline
        };

        _autoCloseTimer.Stop();
        if (autoCloseSec > 0)
        {
            _autoCloseTimer.Interval = TimeSpan.FromSeconds(autoCloseSec);
            _autoCloseTimer.Start();
        }
    }

    private void PositionBottomRight()
    {
        var screen = Screens.Primary;
        if (screen is null) return;

        var area = screen.WorkingArea;
        var scaling = screen.Scaling > 0 ? screen.Scaling : 1.0;
        var widthPx = (int)Math.Round(Width * scaling);
        var heightEstimate = Bounds.Height > 0 ? Bounds.Height : 148;
        var heightPx = (int)Math.Round(heightEstimate * scaling);
        var marginPx = (int)Math.Round(16 * scaling);

        Position = new PixelPoint(
            Math.Max(area.X, area.Right - widthPx - marginPx),
            Math.Max(area.Y, area.Bottom - heightPx - marginPx));
    }
}
