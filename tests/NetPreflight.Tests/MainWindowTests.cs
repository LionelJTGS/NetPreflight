using Avalonia.Controls;
using Avalonia.Headless.XUnit;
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
            Assert.NotNull(win.FindControl<TextBlock>("OverallText"));
            Assert.NotNull(win.FindControl<TextBlock>("CountdownText"));
            Assert.NotNull(win.FindControl<ListBox>("ResultList"));
            Assert.NotNull(win.FindControl<TextBox>("DetailBox"));
            Assert.NotNull(win.FindControl<ComboBox>("TargetBox"));
            Assert.NotNull(win.FindControl<TextBox>("WorkDirBox"));
            Assert.NotNull(win.FindControl<Button>("BrowseBtn"));
            Assert.NotNull(win.FindControl<Button>("RecheckBtn"));
            Assert.NotNull(win.FindControl<Button>("CopyBtn"));
            Assert.NotNull(win.FindControl<Button>("ConfigBtn"));
            Assert.NotNull(win.FindControl<Button>("AboutBtn"));
            Assert.NotNull(win.FindControl<Button>("CancelAutoBtn"));
            Assert.NotNull(win.FindControl<Button>("LaunchBtn"));
        }
        finally
        {
            win?.Close();
            MainWindow.SkipAutoStartForTests = false;
        }
    }
}
