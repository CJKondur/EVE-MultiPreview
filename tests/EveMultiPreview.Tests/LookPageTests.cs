using System.Linq;
using System.Windows.Automation;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>UI styles spec §9.1 and §9.2: App settings › Look, its gallery, and a pick.</summary>
public class LookPageTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();

    private static LookGallery Gallery(ShellHarness h) => SurfaceHarness.Descendants(h.Shell.SectionList).OfType<LookGallery>().Single();

    /// <summary>Spec §9.4: the twelve looks' names and descriptions are in the catalogs (S3 and S4 bring the looks; the
    /// eight other languages are pinned by StringCatalogTests.EveryEnglishKey_IsTranslated).</summary>
    [Fact]
    public void EveryLookOfTheSpec_HasItsWords()
    {
        var english = ShellHarness.English();
        var words = new (string Id, string Name, string Desc)[]
        {
            ("classic", "Classic", "The old MultiPreview navy."),
            ("windows11", "Windows 11", "Dark cards, as in Windows 11 Settings."),
            ("capsule", "Capsule", "Dark and sharp, like the game."),
            ("compact", "Compact", "Dense rows, no cards."),
            ("terminal", "Terminal", "Monospace, amber on black."),
            ("daylight", "Daylight", "Light and flat."),
            ("contrast", "High contrast", "Black and white, with larger text."),
            ("neon", "Neon", "Violet, with pink, cyan and yellow."),
            ("blueprint", "Blueprint", "A technical drawing on blue."),
            ("carbon", "Carbon", "Black and red, racing type."),
            ("dusk", "Dusk", "Soft slate-violet, rounded."),
            ("ink", "Ink", "White, black rules, one red."),
        };
        foreach (var (id, name, desc) in words)
        {
            Assert.Equal(name, english.GetValueOrDefault("L.S.Style." + id));
            Assert.Equal(desc, english.GetValueOrDefault("L.S.Style." + id + ".Desc"));
        }
        Assert.All(UiStyles.All, s => Assert.Contains(s.Id, words.Select(w => w.Id)));
    }

    [Fact]
    public void ThePage_IsInAppSettings_AfterGeneral_InSimpleModeToo()
    {
        var app = SettingsRegistry.Pages.Where(p => p.Group == NavGroup.App).Select(p => p.Id).ToList();
        Assert.Equal(new[] { "app.general", AppPages.LookId, "app.profiles", "app.about", "app.diagnostics" }, app);
        Assert.True(ShellVM.InSimpleMode(SettingsRegistry.Page(AppPages.LookId)!));
        Assert.Equal(AppPages.LookId, SettingsRegistry.PageOf(LookGallery.ItemId)!.Id);
        Assert.Contains("AppSettings.UiStyle", SettingsRegistry.Binds);
        Assert.Contains(HelpTopics.ForPage(AppPages.LookId), t => t.SettingIds.Contains(LookGallery.ItemId));
    }

    [Fact]
    public void TheGallery_HasACardPerLook_ClassicFirst_AndTheSavedLooksCardIsChecked() => Sta.Run(() =>
    {
        using var h = new ShellHarness(_t.Service, ShellHarness.English());
        h.Open(AppPages.LookId);
        var gallery = Gallery(h);
        Assert.Equal(UiStyles.All, gallery.Cards.Select(c => c.Tag));
        var english = ShellHarness.English();
        Assert.Equal(UiStyles.All.Select(s => english["L.S.Style." + s.Id]), gallery.Cards.Select(AutomationProperties.GetName));
        Assert.Equal(new[] { "Classic", "Windows 11" }, gallery.Cards.Take(2).Select(AutomationProperties.GetName));
        Assert.Equal("The old MultiPreview navy.", AutomationProperties.GetHelpText(gallery.Cards[0]));
        var saved = UiStyles.Find(_t.Service.Settings.UiStyle);
        Assert.Equal(UiStyles.All.Select(s => s == saved), gallery.Cards.Select(c => c.IsChecked == true));
        Assert.All(gallery.Cards, c => Assert.Equal("Look", c.GroupName));
    });

    [Fact]
    public void APick_SwitchesTheApp_SavesTheLook_AndSaysSo_WithoutRemakingTheGallery() => Sta.Run(() =>
    {
        _t.Service.Settings.UiStyle = UiStyles.Current.Id;   // the window shows the saved look, as App makes it
        using var h = new ShellHarness(_t.Service, ShellHarness.English());
        h.Open(AppPages.LookId);
        var gallery = Gallery(h);
        var other = UiStyles.All.First(s => s != UiStyles.Current);
        try
        {
            gallery.CardOf(other).IsChecked = true;
            Assert.Same(other, UiStyles.Current);
            Assert.Equal(other.Id, _t.Service.Settings.UiStyle);
            Assert.True(h.Timer.Armed);   // the usual debounced save
            Assert.Equal("Look: " + AutomationProperties.GetName(gallery.CardOf(other)), h.Shell.Frame.ToastText);
            h.Root.UpdateLayout();
            Assert.Same(gallery, Gallery(h));
            Assert.Equal(UiStyles.All.Select(s => s == other), gallery.Cards.Select(c => c.IsChecked == true));
        }
        finally { UiStyles.Set(UiStyles.Windows11); }
    });

    /// <summary>O24: an id this build does not know shows the default look's card as current, and stays in the settings
    /// until the player picks.</summary>
    [Fact]
    public void AnUnknownLook_ShowsTheDefaultsCard_AndIsKeptUntilAPick() => Sta.Run(() =>
    {
        _t.Service.Settings.UiStyle = "a-look-of-a-newer-version";
        using var h = new ShellHarness(_t.Service, ShellHarness.English());
        h.Open(AppPages.LookId);
        var gallery = Gallery(h);
        Assert.True(gallery.CardOf(UiStyles.Find(null)).IsChecked);
        Assert.Equal("a-look-of-a-newer-version", _t.Service.Settings.UiStyle);
    });

    /// <summary>The S1 carry: UiStyles.Set throws the first window's failure after the switch is whole; the page logs it
    /// and the pick stands.</summary>
    [Fact]
    public void APick_ThatAWindowFails_IsLogged_AndStands() => Sta.Run(() =>
    {
        _t.Service.Settings.UiStyle = UiStyles.Current.Id;   // the window shows the saved look, as App makes it
        using var h = new ShellHarness(_t.Service, ShellHarness.English());
        h.Open(AppPages.LookId);
        var gallery = Gallery(h);
        var other = UiStyles.All.First(s => s != UiStyles.Current);
        void Fail(System.Windows.Window w) => throw new InvalidOperationException("one window fails");
        int before = ErrorLog.Shared.Count;
        TitleBar.Applied += Fail;
        try
        {
            gallery.CardOf(other).IsChecked = true;
            Assert.Same(other, UiStyles.Current);
            Assert.Equal(before + 1, ErrorLog.Shared.Count);
        }
        finally { TitleBar.Applied -= Fail; UiStyles.Set(UiStyles.Windows11); }
    });

    /// <summary>S3F-m6: a switch that does not happen at all (a Changing handler throws, so the look shown stays) is logged,
    /// and the settings keep naming the look shown: the saved id, the checked card and the toast are as before.</summary>
    [Fact]
    public void APick_ThatDoesNotSwitch_LeavesTheSavedLook_TheCard_AndNoToast() => Sta.Run(() =>
    {
        _t.Service.Settings.UiStyle = UiStyles.Current.Id;   // the window shows the saved look, as App makes it
        using var h = new ShellHarness(_t.Service, ShellHarness.English());
        h.Open(AppPages.LookId);
        var gallery = Gallery(h);
        var shown = UiStyles.Current;
        var other = UiStyles.All.First(s => s != shown);
        var toast = h.Shell.Frame.ToastText;
        int before = ErrorLog.Shared.Count;
        Action fail = () => throw new InvalidOperationException("the switch failed before it began");
        UiStyles.Changing += fail;
        try
        {
            gallery.CardOf(other).IsChecked = true;
            Assert.Same(shown, UiStyles.Current);
            Assert.Equal(shown.Id, _t.Service.Settings.UiStyle);
            Assert.Equal(UiStyles.All.Select(s => s == shown), gallery.Cards.Select(c => c.IsChecked == true));
            Assert.Equal(toast, h.Shell.Frame.ToastText);
            Assert.Equal(before + 1, ErrorLog.Shared.Count);
        }
        finally { UiStyles.Changing -= fail; UiStyles.Set(UiStyles.Windows11); }
    });

    /// <summary>S3F-m15: a click on the current look's card is no pick: nothing is saved, nothing is said.</summary>
    [Fact]
    public void AClickOnTheCurrentCard_SavesNothing_AndSaysNothing() => Sta.Run(() =>
    {
        _t.Service.Settings.UiStyle = UiStyles.Current.Id;   // the window shows the saved look, as App makes it
        using var h = new ShellHarness(_t.Service, ShellHarness.English());
        h.Open(AppPages.LookId);
        var gallery = Gallery(h);
        var card = gallery.CardOf(UiStyles.Current);
        var toast = h.Shell.Frame.ToastText;
        Assert.False(h.Timer.Armed);
        typeof(System.Windows.Controls.Primitives.ButtonBase).GetMethod("OnClick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(card, null);   // a click, as the mouse and Space make it
        Assert.True(card.IsChecked);
        Assert.False(h.Timer.Armed);
        Assert.Equal(toast, h.Shell.Frame.ToastText);
    });
}
