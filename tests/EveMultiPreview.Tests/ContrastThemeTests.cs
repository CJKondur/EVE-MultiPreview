using System.Collections.Generic;
using System.Linq;
using EveMultiPreview.SettingsUi;
using Color = System.Windows.Media.Color;
using W = System.Windows.Controls;

namespace EveMultiPreview.Tests;

/// <summary>UI styles spec §12 and §16, "Contrast-theme rule" (plan S4, Task 6): with a fake "Windows says a contrast theme
/// is on", the look drawn is High contrast in the fake system colours; UiStyle is untouched; the switch turns the rule
/// off; a change of Windows' colours draws again; the theme off brings the saved look back. Nothing here turns a real
/// contrast theme on.</summary>
public class ContrastThemeTests : IDisposable
{
    private readonly TestSettings _t = new();
    private readonly Func<bool> _isOn = WindowsContrast.IsOn;
    private readonly Func<IReadOnlyDictionary<string, Color>> _colours = WindowsContrast.Colours;

    public void Dispose()
    {
        WindowsContrast.IsOn = _isOn;
        WindowsContrast.Colours = _colours;
        UiStyles.FollowsContrast = true;
        // Final review M-4: a test that failed while the fake theme was on left the fake look drawn (its own restore ran
        // with the fake still on), and every later test drew in the fake colours. With the fakes gone, draw the saved look.
        UiStyles.Refresh();
        _t.Dispose();
    }

    private static readonly Dictionary<string, Color> Fake = new()
    {
        ["Window"] = Color.FromRgb(0x10, 0x20, 0x30), ["WindowText"] = Color.FromRgb(0xF0, 0xE0, 0xD0),
        ["Highlight"] = Color.FromRgb(0x00, 0xC0, 0x40), ["HighlightText"] = Color.FromRgb(0x01, 0x02, 0x03),
        ["HotTrack"] = Color.FromRgb(0xFF, 0xF0, 0x00), ["GrayText"] = Color.FromRgb(0x40, 0xF0, 0x40),
        ["ButtonFace"] = Color.FromRgb(0x11, 0x22, 0x33), ["ButtonText"] = Color.FromRgb(0xEE, 0xDD, 0xCC),
    };

    /// <summary>Spec §12: every colour of the contract takes one of the theme's eight; High contrast in the fake colours has
    /// each of the 47 filled with its Windows colour, and its brush is that colour.</summary>
    [Fact]
    public void EveryColourOfTheContract_TakesOneOfWindowsColours() => Sta.Run(() =>
    {
        Assert.Equal(StyleContract.Colours.OrderBy(c => c, StringComparer.Ordinal), WindowsContrast.Map.Keys.OrderBy(c => c, StringComparer.Ordinal));
        Assert.All(WindowsContrast.Map.Values, name => Assert.Contains(name, WindowsContrast.Names));
        Assert.Equal(8, WindowsContrast.Names.Count);
        Assert.Equal(WindowsContrast.Names.OrderBy(n => n, StringComparer.Ordinal), WindowsContrast.SystemColours().Keys.OrderBy(n => n, StringComparer.Ordinal));
        WindowsContrast.Colours = () => Fake;
        var look = UiStyles.SystemContrast().Dictionary;
        foreach (var (token, name) in WindowsContrast.Map)
        {
            Assert.Equal(Fake[name], (Color)look[token]);
            Assert.Equal(Fake[name], ((System.Windows.Media.SolidColorBrush)look[StyleContract.BrushKey(token)]).Color);
        }
        Assert.Equal("Window", WindowsContrast.Map["Fx.Bg"]);
        Assert.Equal("Highlight", WindowsContrast.Map["Fx.NavSelected"]);
        Assert.Equal("HotTrack", WindowsContrast.Map["Fx.Link"]);
        Assert.Equal("GrayText", WindowsContrast.Map["Fx.TextDisabled"]);
        Assert.DoesNotContain(UiStyles.All, s => s == UiStyles.SystemContrast());
    });

    /// <summary>Final review M-2: Windows' colours are read from Windows (GetSysColor), uncached; with no change in flight
    /// they are WPF's SystemColors, name for name. Read only: nothing changes Windows' colours or theme.</summary>
    [Fact]
    public void WindowsColours_AreReadFromWindows_NameForName() => Sta.Run(() =>
    {
        var read = WindowsContrast.SystemColours();
        var wpf = new Dictionary<string, Color>
        {
            ["Window"] = System.Windows.SystemColors.WindowColor, ["WindowText"] = System.Windows.SystemColors.WindowTextColor,
            ["Highlight"] = System.Windows.SystemColors.HighlightColor, ["HighlightText"] = System.Windows.SystemColors.HighlightTextColor,
            ["HotTrack"] = System.Windows.SystemColors.HotTrackColor, ["GrayText"] = System.Windows.SystemColors.GrayTextColor,
            ["ButtonFace"] = System.Windows.SystemColors.ControlColor, ["ButtonText"] = System.Windows.SystemColors.ControlTextColor,
        };
        Assert.All(WindowsContrast.Names, n => Assert.True(wpf[n] == read[n], $"{n}: Windows says {read[n]}, WPF {wpf[n]}"));
    });

    /// <summary>Final review M-3: when Windows' colours change, the contrast look made for the old ones is dropped from this
    /// thread's cache (its dictionary is not kept, nor localized again, for the run): asked again, it is made anew.</summary>
    [Fact]
    public void ANewContrastLook_ReplacesTheOneBefore() => Sta.Run(() =>
    {
        WindowsContrast.Colours = () => Fake;
        var first = UiStyles.SystemContrast();
        var dictionary = first.Dictionary;
        Assert.Same(dictionary, first.Dictionary);   // cached while it is the one
        var other = new Dictionary<string, Color>(Fake) { ["Window"] = Color.FromRgb(0x20, 0x20, 0x20) };
        WindowsContrast.Colours = () => other;
        var second = UiStyles.SystemContrast();
        Assert.NotSame(first, second);
        Assert.Equal(other["Window"], (Color)second.Dictionary["Fx.Bg"]);
        Assert.NotSame(dictionary, first.Dictionary);   // forgotten: not held by the cache any more
    });

    /// <summary>Task 6 review: starting inside a contrast theme (App sets the saved look while Windows says one is on) draws
    /// High contrast in Windows' colours at once; the saved look is the pick, drawn when the theme goes off.</summary>
    [Fact]
    public void StartingInAContrastTheme_DrawsItAtOnce_AndKeepsThePick() => Sta.Run(() =>
    {
        var before = UiStyles.Current;
        try
        {
            WindowsContrast.Colours = () => Fake;
            WindowsContrast.IsOn = () => true;
            UiStyles.FollowsContrast = true;
            UiStyles.Set(UiStyles.Neon);
            Assert.Same(UiStyles.Neon, UiStyles.Current);
            Assert.True(UiStyles.ShowsWindowsContrast);
            Assert.Equal(Fake["Window"], UiPalette.Current.Colour("Fx.Bg"));
            WindowsContrast.IsOn = () => false;
            UiStyles.Refresh();
            Assert.Same(UiStyles.Neon, UiStyles.Effective);
        }
        finally
        {
            WindowsContrast.IsOn = _isOn;
            UiStyles.Set(before);
        }
    });

    /// <summary>Task 6 review: a pick made while a contrast theme is drawn changes nothing drawn, so a window that fails to
    /// take a look cannot undo it: the pick is kept, nothing is thrown; and when asking Windows again fails while a failed
    /// switch is undone, the pick goes back and the first failure is the one thrown (it was masked).</summary>
    [Fact]
    public void APick_UnderAContrastTheme_IsKept_AndAFailedSwitchThrowsItsOwnFailure() => Sta.Run(() =>
    {
        var before = UiStyles.Current;
        static void Refuse() => throw new InvalidOperationException("Fixture: a window refused the look");
        try
        {
            WindowsContrast.Colours = () => Fake;
            WindowsContrast.IsOn = () => true;
            UiStyles.Refresh();
            UiStyles.Changing += Refuse;
            UiStyles.Set(UiStyles.Neon);   // nothing to draw: the theme is drawn, and stays
            Assert.Same(UiStyles.Neon, UiStyles.Current);
            Assert.True(UiStyles.ShowsWindowsContrast);

            int asked = 0;
            WindowsContrast.IsOn = () => ++asked > 1 ? throw new System.ComponentModel.Win32Exception("Fixture: Windows did not answer") : false;
            var e = Assert.Throws<InvalidOperationException>(() => UiStyles.Set(UiStyles.Carbon));
            Assert.Contains("Fixture: a window refused the look", e.Message);
            Assert.Same(UiStyles.Neon, UiStyles.Current);   // the switch did not happen: the pick goes back
        }
        finally
        {
            UiStyles.Changing -= Refuse;
            WindowsContrast.IsOn = _isOn;
            UiStyles.Set(before);
        }
    });

    /// <summary>Task 6 review: the app lets Windows' events go at exit (StopListening); listening again works. Nothing here
    /// changes a Windows setting: it only subscribes and unsubscribes.</summary>
    [Fact]
    public void ListeningToWindows_StopsAtExit_AndCanStartAgain() => Sta.Run(() =>
    {
        Assert.False(UiStyles.IsListening);
        try
        {
            UiStyles.ListenToWindows();
            Assert.True(UiStyles.IsListening);
            UiStyles.StopListening();
            Assert.False(UiStyles.IsListening);
            UiStyles.ListenToWindows();
            Assert.True(UiStyles.IsListening);
        }
        finally { UiStyles.StopListening(); }
        Assert.False(UiStyles.IsListening);
    });

    /// <summary>The rule, in a window that stays open through every change.</summary>
    [Fact]
    public void AContrastThemeOn_DrawsHighContrastInWindowsColours_TheSavedLookUntouched() => Sta.Run(() =>
    {
        _t.Service.Settings.UiStyle = "neon";
        using var look = TestStyles.Use(UiStyles.Neon);
        UiStyles.FollowsContrast = true;
        using var h = new ShellHarness(_t.Service, ShellHarness.English());
        h.Open("alerts.sounds");
        Assert.Same(UiStyles.Neon, UiStyles.Effective);
        WindowsContrast.Colours = () => Fake;
        WindowsContrast.IsOn = () => true;
        UiStyles.Refresh();
        Assert.Same(UiStyles.Neon, UiStyles.Current);
        Assert.True(UiStyles.ShowsWindowsContrast);
        Assert.Equal(Fake["Window"], (Color)UiStyles.Effective.Dictionary["Fx.Bg"]);
        Assert.Equal(Fake["Window"], UiPalette.Current.Colour("Fx.Bg"));
        Assert.Same(UiStyles.Effective.Dictionary, UiStyles.SlotsOf(h.Shell)[2]);
        Assert.Equal("neon", _t.Service.Settings.UiStyle);
        // The switch off: the saved look is drawn while the theme is on; on again: the theme's.
        UiStyles.FollowWindowsContrast(false);
        Assert.Same(UiStyles.Neon, UiStyles.Effective);
        Assert.Same(UiStyles.Neon.Dictionary, UiStyles.SlotsOf(h.Shell)[2]);
        UiStyles.FollowWindowsContrast(true);
        Assert.True(UiStyles.ShowsWindowsContrast);
        // A change of Windows' colours draws again.
        var darker = new Dictionary<string, Color>(Fake) { ["Window"] = Color.FromRgb(0x05, 0x05, 0x05) };
        WindowsContrast.Colours = () => darker;
        UiStyles.Refresh();
        Assert.Equal(darker["Window"], (Color)UiStyles.Effective.Dictionary["Fx.Bg"]);
        Assert.Same(UiStyles.Effective.Dictionary, UiStyles.SlotsOf(h.Shell)[2]);
        // The theme off: the saved look comes back.
        WindowsContrast.IsOn = () => false;
        UiStyles.Refresh();
        Assert.Same(UiStyles.Neon, UiStyles.Effective);
        Assert.False(UiStyles.ShowsWindowsContrast);
        Assert.Same(UiStyles.Neon.Dictionary, UiStyles.SlotsOf(h.Shell)[2]);
    });

    /// <summary>App settings › Look: the switch, its note while the theme is drawn, and the switch's save.</summary>
    [Fact]
    public void TheLookPage_HasTheSwitch_AndItsNoteWhileATheme_IsDrawn() => Sta.Run(() =>
    {
        WindowsContrast.Colours = () => Fake;
        WindowsContrast.IsOn = () => true;
        UiStyles.FollowsContrast = true;
        UiStyles.Refresh();
        try
        {
            var english = ShellHarness.English();
            using var h = new ShellHarness(_t.Service, english);
            h.Open(AppPages.LookId, pumpMs: 200);
            List<W.TextBlock> Texts() => SurfaceHarness.Descendants(h.Root).OfType<W.TextBlock>().Where(x => x.IsVisible).ToList();
            Assert.Contains(Texts(), x => Loc.GetKey(x) == "L.S.app.look.followContrast");
            Assert.Contains(Texts(), x => x.Text == english["L.S.app.look.contrastOn"]);
            var follow = h.Shell.Vm.Current!.Items.OfType<SettingVM>().Single(i => i.Id == "app.look.followContrast");
            Assert.True(follow.IsOn);
            follow.IsOn = false;
            ShellHarness.Pump(200);
            Assert.False(_t.Service.Settings.UiStyleFollowContrast);
            Assert.False(UiStyles.FollowsContrast);
            Assert.Same(UiStyles.Current, UiStyles.Effective);
            Assert.DoesNotContain(Texts(), x => x.Text == english["L.S.app.look.contrastOn"]);
        }
        finally
        {
            WindowsContrast.IsOn = _isOn;
            UiStyles.FollowsContrast = true;
            UiStyles.Refresh();
        }
    });
}
