using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P98 (7): the manager's "tray menu is open" flag pauses the focus sweep, and a "closed" that never arrives
/// (a menu cancelled while it opened, an exception in a handler) used to hold that pause for good. Now the sweep asks the
/// menu whether it is on the screen and clears the flag when it is not. No test shows a menu or runs a sweep (that needs real
/// windows): the verdict is a static method, and the places that use it are read.</summary>
public class TrayMenuFlagTests
{
    /// <summary>Every branch of the verdict. A flag that is not up needs no look; a flag with no probe is believed (as before);
    /// the probe's "not shown" and a probe that throws (its menu is gone) clear the flag; "shown" keeps it.</summary>
    [Fact]
    public void TheVerdict_ClearsTheFlag_OnlyWhenTheMenuIsNotOnTheScreen()
    {
        int asked = 0;
        Func<bool> shown = () => { asked++; return true; };
        Func<bool> gone = () => { asked++; return false; };
        Func<bool> broken = () => { asked++; throw new ObjectDisposedException("menu"); };

        Assert.False(ThumbnailManager.TrayMenuStillOpen(false, shown));
        Assert.False(ThumbnailManager.TrayMenuStillOpen(false, gone));
        Assert.Equal(0, asked);                                           // nothing is asked while the flag is down (one read)

        Assert.True(ThumbnailManager.TrayMenuStillOpen(true, null));      // no probe: the flag as it was
        Assert.True(ThumbnailManager.TrayMenuStillOpen(true, shown));
        Assert.False(ThumbnailManager.TrayMenuStillOpen(true, gone));
        Assert.False(ThumbnailManager.TrayMenuStillOpen(true, broken));
        Assert.Equal(3, asked);
    }

    /// <summary>The manager exposes the probe (null until App hands it one), and the sweep uses the verdict ABOVE the pause:
    /// after the app's menus are healed, before <c>if (_trayMenuOpen) return;</c>, whose text is pinned elsewhere
    /// (AlertEnlargeTests) and stays as it was.</summary>
    [Fact]
    public void TheSweep_HealsTheFlag_BeforeItPauses()
    {
        var code = SourceText.Code("Services", "ThumbnailManager.cs");
        int sweep = code.IndexOf("    private void UpdateActiveBorders()\n", StringComparison.Ordinal);
        Assert.True(sweep > 0);
        int menus = code.IndexOf("\n        ThumbnailWindow.AppMenu.EnsureStatesValid();\n", sweep, StringComparison.Ordinal);
        int heal = code.IndexOf("\n        _trayMenuOpen = TrayMenuStillOpen(_trayMenuOpen, TrayMenuShown);\n", sweep, StringComparison.Ordinal);
        int pause = code.IndexOf("\n        if (_trayMenuOpen)\n            return;\n", sweep, StringComparison.Ordinal);
        Assert.True(menus > sweep && heal > menus && pause > heal, "the flag is healed after the app's menus and before the pause");
        Assert.Equal(1, code.Split("TrayMenuStillOpen(_trayMenuOpen,").Length - 1);          // the one place
        Assert.Equal(3, code.Split("_trayMenuOpen = ").Length - 1);                          // the field, SetTrayMenuOpen and the verdict: no other writer
        Assert.Contains("    public Func<bool>? TrayMenuShown { get; set; }\n", code);
    }

    /// <summary>App hands the manager the tray menu's own "is it on the screen", in the tray's set-up, where the menu and its
    /// Opening / Closed handlers are made.</summary>
    [Fact]
    public void App_HandsTheManagerTheTrayMenusVisibleProbe()
    {
        var app = SourceText.Code("App.xaml.cs");
        int setup = app.IndexOf("    private void SetupTrayIcon()\n", StringComparison.Ordinal);
        int menu = app.IndexOf("\n        var menu = _trayMenu.Strip;\n", setup, StringComparison.Ordinal);
        int probe = app.IndexOf("\n        if (_thumbnailManager != null) _thumbnailManager.TrayMenuShown = () => menu.Visible;\n", setup, StringComparison.Ordinal);
        int opening = app.IndexOf("menu.Opening += ", setup, StringComparison.Ordinal);
        Assert.True(setup > 0 && menu > setup && probe > menu && probe < opening, "set after the menu is made, before its handlers");
        Assert.Equal(1, app.Split("TrayMenuShown =").Length - 1);
    }
}
