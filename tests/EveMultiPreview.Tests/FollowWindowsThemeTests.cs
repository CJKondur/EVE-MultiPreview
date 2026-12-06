using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using EveMultiPreview.SettingsUi;
using Color = System.Windows.Media.Color;
using W = System.Windows.Controls;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P3 (Plan 31, ruling 2): an opt-in switch, off, makes the settings window follow Windows' app theme. Windows
/// light shows Daylight; dark, or a value that cannot be read, shows the player's own look. The pick is never overwritten;
/// the switch off brings it back; a change of Windows' theme draws at once. Windows is read, never written, and the reader
/// is injected: nothing here touches the registry, and nothing turns a Windows setting.</summary>
public class FollowWindowsThemeTests : IDisposable
{
    private readonly TestSettings _t = new();
    private readonly Func<bool> _isLight = WindowsAppTheme.IsLight;
    private readonly Func<bool> _contrastOn = WindowsContrast.IsOn;
    private readonly Func<IReadOnlyDictionary<string, Color>> _contrastColours = WindowsContrast.Colours;
    private readonly UiStyle _before = UiStyles.Current;

    public void Dispose()
    {
        // Windows' answers back to the real ones, the switch off, and the look the test found: a test that failed with the
        // fake theme on must not leave Daylight drawn for the next class.
        WindowsAppTheme.IsLight = _isLight;
        WindowsContrast.IsOn = _contrastOn;
        WindowsContrast.Colours = _contrastColours;
        UiStyles.FollowsWindowsTheme = false;
        UiStyles.FollowsContrast = true;
        UiStyles.Set(_before);
        UiStyles.Refresh();
        _t.Dispose();
    }

    private static readonly Dictionary<string, Color> FakeContrast = new()
    {
        ["Window"] = Color.FromRgb(0x10, 0x20, 0x30), ["WindowText"] = Color.FromRgb(0xF0, 0xE0, 0xD0),
        ["Highlight"] = Color.FromRgb(0x00, 0xC0, 0x40), ["HighlightText"] = Color.FromRgb(0x01, 0x02, 0x03),
        ["HotTrack"] = Color.FromRgb(0xFF, 0xF0, 0x00), ["GrayText"] = Color.FromRgb(0x40, 0xF0, 0x40),
        ["ButtonFace"] = Color.FromRgb(0x11, 0x22, 0x33), ["ButtonText"] = Color.FromRgb(0xEE, 0xDD, 0xCC),
    };

    // ── the mapping ──

    /// <summary>Windows' value: 1 is light; 0, any other number, text, nothing and a wrong type are not. Only a clear "light"
    /// changes the look, so a value that cannot be read leaves the player's own.</summary>
    [Theory]
    [InlineData(1, true)]
    [InlineData(0, false)]
    [InlineData(2, false)]
    [InlineData(-1, false)]
    [InlineData(null, false)]
    [InlineData("1", false)]
    [InlineData(1L, false)]
    public void TheRegistryValue_IsLightOnlyWhenItIsTheNumberOne(object? raw, bool light) =>
        Assert.Equal(light, WindowsAppTheme.FromRegistryValue(raw));

    [Fact]
    public void WithTheSwitchOn_LightShowsDaylight_DarkAndUnreadableShowThePick() => Sta.Run(() =>
    {
        UiStyles.Set(UiStyles.Neon);
        UiStyles.FollowsWindowsTheme = true;
        WindowsAppTheme.IsLight = () => true;
        UiStyles.Refresh();
        Assert.Same(UiStyles.Daylight, UiStyles.Effective);
        Assert.Same(UiStyles.Neon, UiStyles.Current);
        Assert.Equal(UiPalette.From(UiStyles.Daylight.Dictionary).Colour("Fx.Bg"), UiPalette.Current.Colour("Fx.Bg"));

        WindowsAppTheme.IsLight = () => false;   // dark
        UiStyles.Refresh();
        Assert.Same(UiStyles.Neon, UiStyles.Effective);

        // Unreadable: the reader's own answer is "not light" (a missing key, a blocked read). Same path as dark.
        WindowsAppTheme.IsLight = () => WindowsAppTheme.FromRegistryValue(null);
        UiStyles.Refresh();
        Assert.Same(UiStyles.Neon, UiStyles.Effective);
    });

    [Fact]
    public void WithTheSwitchOff_Windows_IsNeverAsked_AndTheLookIsThePick() => Sta.Run(() =>
    {
        int asked = 0;
        WindowsAppTheme.IsLight = () => { asked++; return true; };
        UiStyles.Set(UiStyles.Carbon);
        UiStyles.Refresh();
        Assert.False(UiStyles.FollowsWindowsTheme);   // off by default
        Assert.Same(UiStyles.Carbon, UiStyles.Effective);
        Assert.Equal(0, asked);
        Assert.False(new EveMultiPreview.Models.AppSettings().UiStyleFollowWindows);
    });

    /// <summary>Ruling 2: the pick is never overwritten. A pick made while Daylight is shown is kept; the switch off shows
    /// it; the saved UiStyle is the pick through all of it.</summary>
    [Fact]
    public void ThePick_IsKept_AndTheSwitchOff_BringsItBack() => Sta.Run(() =>
    {
        _t.Service.Settings.UiStyle = UiStyles.Neon.Id;
        UiStyles.Set(UiStyles.Neon);
        WindowsAppTheme.IsLight = () => true;
        UiStyles.FollowWindowsTheme(true);
        Assert.Same(UiStyles.Daylight, UiStyles.Effective);
        Assert.Same(UiStyles.Neon, UiStyles.Current);

        UiStyles.Set(UiStyles.Carbon);   // a pick while Windows is light: kept, not drawn
        Assert.Same(UiStyles.Carbon, UiStyles.Current);
        Assert.Same(UiStyles.Daylight, UiStyles.Effective);

        UiStyles.FollowWindowsTheme(false);
        Assert.Same(UiStyles.Carbon, UiStyles.Effective);
        Assert.Equal(UiStyles.Neon.Id, _t.Service.Settings.UiStyle);   // nothing here wrote the setting
    });

    /// <summary>A change of Windows' theme draws at once: the same path as a pick (Refresh, which the listener runs), and the
    /// listener hears the events that carry a theme change.</summary>
    [Fact]
    public void ALiveChangeOfWindows_DrawsTheLookAtOnce() => Sta.Run(() =>
    {
        UiStyles.Set(UiStyles.Neon);
        UiStyles.FollowsWindowsTheme = true;
        WindowsAppTheme.IsLight = () => false;
        UiStyles.Refresh();
        int changed = 0;
        void Count() => changed++;
        UiStyles.Changed += Count;
        try
        {
            WindowsAppTheme.IsLight = () => true;
            UiStyles.Refresh();
            Assert.Same(UiStyles.Daylight, UiStyles.Effective);
            Assert.Equal(1, changed);
            UiStyles.Refresh();   // nothing changed: nothing is drawn again
            Assert.Equal(1, changed);
            WindowsAppTheme.IsLight = () => false;
            UiStyles.Refresh();
            Assert.Same(UiStyles.Neon, UiStyles.Effective);
            Assert.Equal(2, changed);
        }
        finally { UiStyles.Changed -= Count; }
    });

    /// <summary>Windows says a theme change as UserPreferenceChanged, General for the app theme (the "ImmersiveColorSet"
    /// broadcast), with the colour and accessibility events the contrast rule already hears. Policy and locale are not it.</summary>
    [Theory]
    [InlineData(Microsoft.Win32.UserPreferenceCategory.General, true)]
    [InlineData(Microsoft.Win32.UserPreferenceCategory.Color, true)]
    [InlineData(Microsoft.Win32.UserPreferenceCategory.Accessibility, true)]
    [InlineData(Microsoft.Win32.UserPreferenceCategory.Locale, false)]
    [InlineData(Microsoft.Win32.UserPreferenceCategory.Policy, false)]
    public void TheListener_HearsTheEventsOfAThemeChange(Microsoft.Win32.UserPreferenceCategory category, bool heard) =>
        Assert.Equal(heard, UiStyles.IsWindowsThemeEvent(category));

    /// <summary>A Windows contrast theme wins over the app theme: High contrast in Windows' colours, whatever the app theme
    /// says; the app theme shows again when the contrast theme goes off.</summary>
    [Fact]
    public void AContrastTheme_WinsOverTheAppTheme() => Sta.Run(() =>
    {
        UiStyles.Set(UiStyles.Neon);
        UiStyles.FollowsWindowsTheme = true;
        UiStyles.FollowsContrast = true;
        WindowsAppTheme.IsLight = () => true;
        WindowsContrast.Colours = () => FakeContrast;
        WindowsContrast.IsOn = () => true;
        UiStyles.Refresh();
        Assert.True(UiStyles.ShowsWindowsContrast);
        Assert.False(UiStyles.ShowsWindowsTheme);
        Assert.Equal(FakeContrast["Window"], UiPalette.Current.Colour("Fx.Bg"));
        WindowsContrast.IsOn = () => false;
        UiStyles.Refresh();
        Assert.Same(UiStyles.Daylight, UiStyles.Effective);
        Assert.True(UiStyles.ShowsWindowsTheme);
    });

    /// <summary>The Look page's note shows only when the pick is hidden by the theme: not when the pick is Daylight itself.</summary>
    [Fact]
    public void TheNote_ShowsOnlyWhileTheThemeHidesAnotherPick() => Sta.Run(() =>
    {
        WindowsAppTheme.IsLight = () => true;
        UiStyles.Set(UiStyles.Neon);
        UiStyles.FollowsWindowsTheme = true;
        UiStyles.Refresh();
        Assert.True(UiStyles.ShowsWindowsTheme);
        UiStyles.Set(UiStyles.Daylight);
        Assert.False(UiStyles.ShowsWindowsTheme);
        UiStyles.Set(UiStyles.Neon);
        UiStyles.FollowsWindowsTheme = false;
        UiStyles.Refresh();
        Assert.False(UiStyles.ShowsWindowsTheme);
    });

    /// <summary>The note is asked again whenever what it says can change (review of 7f3d259, M1). A gallery pick is no
    /// setting card and changes no drawn look while Daylight stays drawn, so nothing else asks the page again: the pick must.</summary>
    [Fact]
    public void TheNote_FollowsAGalleryPick_OnTheLookPage() => Sta.Run(() =>
    {
        var english = ShellHarness.English();
        _t.Service.Settings.UiStyle = UiStyles.Daylight.Id;
        _t.Service.Settings.UiStyleFollowWindows = true;
        UiStyles.Set(UiStyles.Daylight);
        UiStyles.FollowsWindowsTheme = true;
        WindowsAppTheme.IsLight = () => true;
        UiStyles.Refresh();
        using var h = new ShellHarness(_t.Service, english);
        h.Open(AppPages.LookId, pumpMs: 200);
        bool Note() => SurfaceHarness.Descendants(h.Root).OfType<W.TextBlock>().Any(x => x.IsVisible && x.Text == english["L.S.app.look.themeOn"]);
        var gallery = SurfaceHarness.Descendants(h.Root).OfType<LookGallery>().Single();
        Assert.False(Note());   // the pick is Daylight: nothing is hidden

        gallery.CardOf(UiStyles.Neon).IsChecked = true;   // a click on a card
        ShellHarness.Pump(200);
        Assert.Same(UiStyles.Neon, UiStyles.Current);
        Assert.Same(UiStyles.Daylight, UiStyles.Effective);
        Assert.True(Note(), "Neon is picked and Windows is light: the note says why Daylight is shown");

        gallery.CardOf(UiStyles.Daylight).IsChecked = true;
        ShellHarness.Pump(200);
        Assert.Same(UiStyles.Daylight, UiStyles.Current);
        Assert.False(Note(), "Daylight is picked: the note no longer has anything to say");
    });

    /// <summary>The same note when Windows changes with the page open: the look drawn changes (UiStyles.Changed), and the
    /// page is asked again, but only the Look page: another page's editors are not rebuilt under the keyboard.</summary>
    [Fact]
    public void TheNote_FollowsALiveWindowsChange_OnTheLookPage_AndNoOtherPageIsReloaded() => Sta.Run(() =>
    {
        var english = ShellHarness.English();
        _t.Service.Settings.ThumbnailGroups.Add(new EveMultiPreview.Models.ThumbnailGroup { Name = "Fixture Group", Color = "#00CC00", Members = { "Fixture Alpha" } });
        UiStyles.Set(UiStyles.Neon);
        UiStyles.FollowsWindowsTheme = true;
        WindowsAppTheme.IsLight = () => false;
        UiStyles.Refresh();
        using var h = new ShellHarness(_t.Service, english);
        h.Open(AppPages.LookId, pumpMs: 200);
        bool Note() => SurfaceHarness.Descendants(h.Root).OfType<W.TextBlock>().Any(x => x.IsVisible && x.Text == english["L.S.app.look.themeOn"]);
        Assert.False(Note());
        WindowsAppTheme.IsLight = () => true;
        UiStyles.Refresh();   // what the listener runs when Windows goes light
        ShellHarness.Pump(200);
        Assert.True(UiStyles.ShowsWindowsTheme);
        Assert.True(Note(), "Windows went light with the page open: the note should show");

        // On the Groups page the same change leaves the editor as it was: a reload would build its cards again.
        h.Open("clients.groups", pumpMs: 200);
        W.TextBox NameBox() => SurfaceHarness.Descendants(h.Root).OfType<W.TextBox>().Single(t => t.Text == "Fixture Group");
        var before = NameBox();
        WindowsAppTheme.IsLight = () => false;
        UiStyles.Refresh();
        ShellHarness.Pump(200);
        Assert.Same(UiStyles.Neon, UiStyles.Effective);
        Assert.Same(before, NameBox());
    });

    // ── the real reader ──

    /// <summary>The reader's failure branch (review of 7f3d259, M2): a key Windows refuses or cannot find is "not light", the
    /// player's own look, never Daylight and never a crash. Only the four failures of a registry read are caught; a bug is not.</summary>
    [Fact]
    public void AReadThatFails_IsNotLight_ForTheFourFailuresOfARegistryRead()
    {
        Assert.True(WindowsAppTheme.Read(() => 1));
        Assert.False(WindowsAppTheme.Read(() => 0));
        Assert.False(WindowsAppTheme.Read(() => null));
        foreach (Exception failure in new Exception[]
                 {
                     new System.Security.SecurityException("blocked"), new System.IO.IOException("gone"),
                     new ArgumentException("bad path"), new UnauthorizedAccessException("denied"),
                 })
            Assert.False(WindowsAppTheme.Read(() => throw failure), failure.GetType().Name + " must read as not light");
        Assert.Throws<InvalidOperationException>(() => WindowsAppTheme.Read(() => throw new InvalidOperationException("a bug")));
    }

    /// <summary>The real reader reads one value and writes nothing, and no test calls it (every test injects its own). Held to
    /// the source: the value's name and key are Windows' own, and no write, create or delete call is in the file.</summary>
    [Fact]
    public void TheRealReader_ReadsOneValue_AndNeverWritesTheRegistry()
    {
        var code = SourceText.Code("SettingsUi", "Styles", "WindowsAppTheme.cs");
        Assert.Contains("AppsUseLightTheme", code);
        Assert.Contains(@"Themes\Personalize", code);
        Assert.Contains("Registry.GetValue(", code);
        foreach (var write in new[] { "SetValue", "CreateSubKey", "DeleteValue", "DeleteSubKey", "writable: true", "OpenSubKey(", "RegistryKey" })
            Assert.DoesNotContain(write, code);
        // A read that fails (a blocked key, a bad path) is "not light", not a crash of the look.
        Assert.Contains("catch", code);
    }

    // ── the key ──

    [Fact]
    public void TheKey_IsOffInAFileWithoutIt_IsSavedAndReadBack_AndASaveKeepsTheOtherKeys()
    {
        NewKeys.OlderFileLoads("UiStyleFollowWindows", s => s.UiStyleFollowWindows, false, s => s.UiStyleFollowWindows = true, true);

        // A save of the switch changes nothing else: the pick and the contrast switch (a non-default) survive.
        var svc = _t.Service;
        var path = _t.Dir.File("EVE MultiPreview.json");
        svc.Settings.UiStyle = UiStyles.Neon.Id;
        svc.Settings.UiStyleFollowContrast = false;
        svc.Save();
        var json = System.IO.File.ReadAllText(path);
        Assert.Contains("\"UiStyleFollowWindows\": 0", json);
        svc.Settings.UiStyleFollowWindows = true;
        svc.Save();
        var again = System.IO.File.ReadAllText(path);
        Assert.Contains("\"UiStyleFollowWindows\": 1", again);
        Assert.Equal(json.Replace("\"UiStyleFollowWindows\": 0", "\"UiStyleFollowWindows\": 1"), again);
        var reloaded = new EveMultiPreview.Services.SettingsService(path);
        reloaded.Load();
        Assert.True(reloaded.Settings.UiStyleFollowWindows);
        Assert.Equal(UiStyles.Neon.Id, reloaded.Settings.UiStyle);
        Assert.False(reloaded.Settings.UiStyleFollowContrast);
    }

    // ── the card, the words, App ──

    [Fact]
    public void TheCard_IsAToggleOnTheLookPage_BesideTheContrastSwitch_WithItsHelp()
    {
        var page = SettingsRegistry.Page(AppPages.LookId)!;
        var theme = SettingsRegistry.Settings.Single(d => d.Id == "app.look.followTheme");
        Assert.Equal((SettingKind.Toggle, "AppSettings.UiStyleFollowWindows"), (theme.Kind, theme.Binds.Single()));
        Assert.Equal(AppPages.LookId, SettingsRegistry.PageOf(theme.Id)!.Id);
        int at = page.Sections.ToList().FindIndex(s => s.Items.Any(i => i.Id == "app.look.followTheme"));
        int contrast = page.Sections.ToList().FindIndex(s => s.Items.Any(i => i.Id == "app.look.followContrast"));
        Assert.True(at >= 0 && contrast >= 0 && Math.Abs(at - contrast) == 1, $"theme section {at}, contrast section {contrast}");
        var topic = HelpTopics.ForSetting(theme.Id);
        Assert.Equal((AppPages.LookId, "theme"), (topic!.PageId, topic.Id));
    }

    [Fact]
    public void TheWords_AreInNineLanguages_AndTheHelpQuotesTheSwitchByItsOwnName()
    {
        NewKeys.InNineLanguages(
            "L.S.Sec.app.look.theme", "L.S.app.look.followTheme", "L.S.app.look.followTheme.Desc", "L.S.app.look.themeOn",
            "L.Help.app.look.theme.Title", "L.Help.app.look.theme.Body");
        var problems = new List<string>();
        foreach (var lang in new[] { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" })
        {
            var s = TestStrings.Load(lang);
            var body = s["L.Help.app.look.theme.Body"];
            if (!body.Contains("**" + s["L.S.app.look.followTheme"] + "**", StringComparison.Ordinal))
                problems.Add($"{lang}: the help does not quote its switch, **{s["L.S.app.look.followTheme"]}**");
            if (!body.Contains("**" + s["L.S.Style.daylight"] + "**", StringComparison.Ordinal))
                problems.Add($"{lang}: the help does not name **{s["L.S.Style.daylight"]}**");
            if (!s["L.S.app.look.themeOn"].Contains(s["L.S.Style.daylight"], StringComparison.Ordinal))
                problems.Add($"{lang}: the note does not name {s["L.S.Style.daylight"]}");
        }
        Assert.True(problems.Count == 0, string.Join(" | ", problems));
    }

    /// <summary>App reads the key when it shows the saved look (at start, after an import, after the wizard): the switch is
    /// set BEFORE the look is shown, or the first draw would be the wrong one. That read is the setting's live consumer.</summary>
    [Fact]
    public void App_ReadsTheKey_BeforeItShowsTheSavedLook()
    {
        var app = SourceText.Code("App.xaml.cs");
        int start = app.IndexOf("private void ApplySavedLook()", StringComparison.Ordinal);
        Assert.True(start > 0);
        var body = app[start..app.IndexOf("\n    }", start, StringComparison.Ordinal)];
        int read = body.IndexOf("SettingsUi.UiStyles.FollowsWindowsTheme = _settings!.Settings.UiStyleFollowWindows;", StringComparison.Ordinal);
        int set = body.IndexOf("SettingsUi.UiStyles.Set(", StringComparison.Ordinal);
        Assert.True(read > 0, "ApplySavedLook does not read UiStyleFollowWindows");
        Assert.True(read < set, "ApplySavedLook shows the look before it reads UiStyleFollowWindows");
    }

    [Fact]
    public void TheSwitch_OnTheLookPage_DrawsAtOnce_SavesTheKey_AndKeepsThePick() => Sta.Run(() =>
    {
        _t.Service.Settings.UiStyle = UiStyles.Neon.Id;
        UiStyles.Set(UiStyles.Neon);
        WindowsAppTheme.IsLight = () => true;
        var english = ShellHarness.English();
        using var h = new ShellHarness(_t.Service, english);
        h.Open(AppPages.LookId, pumpMs: 200);
        List<W.TextBlock> Texts() => SurfaceHarness.Descendants(h.Root).OfType<W.TextBlock>().Where(x => x.IsVisible).ToList();
        Assert.Contains(Texts(), x => Loc.GetKey(x) == "L.S.app.look.followTheme");
        Assert.DoesNotContain(Texts(), x => x.Text == english["L.S.app.look.themeOn"]);
        var follow = h.Shell.Vm.Current!.Items.OfType<SettingVM>().Single(i => i.Id == "app.look.followTheme");
        Assert.False(follow.IsOn);

        follow.IsOn = true;
        ShellHarness.Pump(200);
        Assert.True(_t.Service.Settings.UiStyleFollowWindows);
        Assert.True(UiStyles.FollowsWindowsTheme);
        Assert.Same(UiStyles.Daylight, UiStyles.Effective);
        Assert.Equal(UiStyles.Neon.Id, _t.Service.Settings.UiStyle);
        Assert.Contains(Texts(), x => x.Text == english["L.S.app.look.themeOn"]);

        follow.IsOn = false;
        ShellHarness.Pump(200);
        Assert.False(UiStyles.FollowsWindowsTheme);
        Assert.Same(UiStyles.Neon, UiStyles.Effective);
        Assert.Equal(UiStyles.Neon.Id, _t.Service.Settings.UiStyle);
        Assert.DoesNotContain(Texts(), x => x.Text == english["L.S.app.look.themeOn"]);
    });

    /// <summary>The listener itself reacts to the events of a Windows theme change (not only the helper that sorts them),
    /// and the shell asks the Look page again before it puts the scroll and the keyboard back (the note moves the cards
    /// below it), and a gallery pick reloads the page only while following Windows (a reload resets the help column).</summary>
    [Fact]
    public void TheListener_TheShellOrder_AndThePicksReload_ArePinned()
    {
        var styles = SourceText.Code("SettingsUi", "Styles", "UiStyles.cs");
        int listen = styles.IndexOf("ListenToWindows(", StringComparison.Ordinal);
        Assert.True(listen > 0);
        Assert.Contains("if (IsWindowsThemeEvent(e.Category)) Later();", styles[listen..]);

        var shell = SourceText.Code("SettingsUi", "SettingsShell.xaml.cs");
        int changed = shell.IndexOf("Action lookChanged = () =>", StringComparison.Ordinal);
        Assert.True(changed > 0);
        int reload = shell.IndexOf("Vm.Reload();", changed, StringComparison.Ordinal);
        int place = shell.IndexOf("PlaceThePage();", changed, StringComparison.Ordinal);
        Assert.True(reload > 0 && reload < place, "the Look page is asked again before the place is put back");

        var gallery = SourceText.Code("SettingsUi", "Pages", "LookGallery.cs");
        Assert.Contains("if (UiStyles.FollowsWindowsTheme) ctx.Host.Reload();", gallery);
    }
}
