using System.Windows;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>App › General › Settings window: "Exit when settings is closed" and "Minimize to tray".</summary>
public class SettingsWindowTrayTests
{
    [Fact]
    public void BothSwitches_AreOffInAnOlderFile_AndAreKept()
    {
        NewKeys.OlderFileLoads("ExitWhenSettingsClosed", x => x.ExitWhenSettingsClosed, false, x => x.ExitWhenSettingsClosed = true, true);
        NewKeys.OlderFileLoads("MinimizeToTray", x => x.MinimizeToTray, false, x => x.MinimizeToTray = true, true);
    }

    private static Window Offscreen() => new()
    {
        Left = -10000, Top = -10000, Width = 300, Height = 200,
        WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false,
    };

    [Fact]
    public void Minimizing_HidesTheWindow_OnlyWhileTheSwitchIsOn_AndRestoreBringsItBack() => Sta.Run(() =>
    {
        bool on = false;
        int hidden = 0;
        var w = Offscreen();
        var tray = new MinimizeToTray(w, () => on, () => hidden++);
        w.Show();

        w.WindowState = WindowState.Minimized;   // off: the taskbar, as always
        Assert.True(w.IsVisible);
        Assert.False(tray.InTray);
        tray.Restore();
        Assert.Equal(WindowState.Normal, w.WindowState);

        on = true;
        for (int i = 1; i <= 2; i++)   // and again after coming back
        {
            w.WindowState = WindowState.Minimized;
            Assert.False(w.IsVisible);
            Assert.True(tray.InTray);
            Assert.Equal(i, hidden);
            tray.Restore();
            Assert.True(w.IsVisible);
            Assert.False(tray.InTray);
            Assert.Equal(WindowState.Normal, w.WindowState);
            Assert.Equal(300, w.ActualWidth);
        }

        w.WindowState = WindowState.Minimized;
        w.Close();   // MultiPreview exits while it is in the tray
    });

    /// <summary>The app's own close (Exit, an update, the uninstall) must not start a second exit.</summary>
    [Fact]
    public void ClosingSettings_ExitsOnlyWithTheSwitch_AndNeverDuringAnExit()
    {
        var app = SourceText.Code("App.xaml.cs");
        int closed = app.IndexOf("_settingsWindow.Closed +=", StringComparison.Ordinal);
        int guard = app.IndexOf("if (!_isShuttingDown)", closed, StringComparison.Ordinal);
        int exit = app.IndexOf("if (_settings!.Settings.ExitWhenSettingsClosed)", closed, StringComparison.Ordinal);
        Assert.True(closed >= 0 && guard > closed && exit > guard);
        Assert.Contains("if (!_isShuttingDown) ExitApplication();", app);
        Assert.Contains("_settingsWindow.IsVisible || _settingsTray?.InTray == true", app);   // never a second window beside the hidden one

        var linux = SourceText.Code("Linux/Program.cs");
        Assert.Contains("if (S.ExitWhenSettingsClosed && !_exiting) Dispatcher.UIThread.Post(Exit);", linux);
        Assert.Contains("if (_exiting) return;", linux);
        Assert.Contains("if (S.MinimizeToTray) Dispatcher.UIThread.Post(() => HideSettingsToTray(window));", linux);
    }
}
