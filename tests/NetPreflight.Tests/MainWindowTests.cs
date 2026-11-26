using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using NetPreflight.App.Controls;
using NetPreflight.App.Views;
using Xunit;

namespace NetPreflight.Tests;

public class MainWindowTests
{
    [AvaloniaFact]
    public void MainWindow_ContainsAllExpectedControls()
    {
        MainWindow.SkipAutoStartForTests = true;
        MainWindow? win = null;
        try
        {
            win = new MainWindow(skipAutoStart: true);
            win.Show();
            Assert.NotNull(win.FindControl<Border>("OverallBanner"));
            Assert.NotNull(win.FindControl<Grid>("ScoreRing"));
            Assert.NotNull(win.FindControl<RadarView>("HeroRadar"));
            Assert.NotNull(win.FindControl<Avalonia.Controls.Shapes.Arc>("ScoreArc"));
            Assert.NotNull(win.FindControl<TextBlock>("ScoreTextBlock"));
            Assert.NotNull(win.FindControl<Grid>("ScoreOverlay"));
            Assert.NotNull(win.FindControl<Avalonia.Controls.Shapes.Arc>("ScoreOverlayArc"));
            Assert.NotNull(win.FindControl<TextBlock>("ScoreOverlayNumber"));
            Assert.NotNull(win.FindControl<Border>("ScoreOverlayStamp"));
            Assert.NotNull(win.FindControl<WorldMapView>("FlagOverlayMap"));
            Assert.NotNull(win.FindControl<ScanlineView>("ScanlineOverlay"));
            Assert.NotNull(win.FindControl<Button>("SkinBtn"));
            Assert.NotNull(win.FindControl<ItemsControl>("PassportList"));
            Assert.NotNull(win.FindControl<Button>("MonitorPill"));
            Assert.NotNull(win.FindControl<TextBlock>("OverallText"));
            Assert.NotNull(win.FindControl<ProgressBar>("ScanProgress"));
            Assert.NotNull(win.FindControl<ItemsControl>("LeftChecks"));
            Assert.NotNull(win.FindControl<ItemsControl>("RightChecks"));
            Assert.NotNull(win.FindControl<RadioButton>("TargetDesktopBtn"));
            Assert.NotNull(win.FindControl<RadioButton>("TargetCodeBtn"));
            Assert.NotNull(win.FindControl<TabControl>("MainTabs"));
            Assert.NotNull(win.FindControl<ItemsControl>("HistoryList"));
            Assert.NotNull(win.FindControl<Button>("RefreshHistoryBtn"));
            Assert.NotNull(win.FindControl<Button>("ClearHistoryBtn"));
            Assert.NotNull(win.FindControl<TextBox>("WorkDirBox"));
            Assert.NotNull(win.FindControl<Button>("BrowseBtn"));
            Assert.NotNull(win.FindControl<Button>("RecheckBtn"));
            Assert.NotNull(win.FindControl<Button>("CopyBtn"));
            Assert.NotNull(win.FindControl<Button>("ConfigBtn"));
            Assert.NotNull(win.FindControl<Button>("AboutBtn"));
            Assert.NotNull(win.FindControl<Button>("CancelAutoBtn"));
            Assert.NotNull(win.FindControl<Button>("LaunchBtn"));
            Assert.NotNull(win.FindControl<TextBlock>("CountdownText"));
        }
        finally
        {
            win?.Close();
            MainWindow.SkipAutoStartForTests = false;
        }
    }
}
