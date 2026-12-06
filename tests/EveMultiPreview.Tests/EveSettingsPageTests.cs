using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

public class EveSettingsPageTests : IDisposable
{
    private readonly TestSettings _t = new();
    private readonly TempDir _eve = new();
    public void Dispose() { _t.Dispose(); _eve.Dispose(); }
    private AppSettings S => _t.Service.Settings;
    private Profile P => CharacterDirectory.Current(S);

    /// <summary>A temp EVE folder with one profile and one character; never the real one.</summary>
    private EveSettingsModel TempModel(Dictionary<string, string>? names = null)
    {
        var dir = Path.Combine(_eve.Path, "settings_Default");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "core_char_900.dat"), "x");
        File.WriteAllText(Path.Combine(dir, "core_user_111.dat"), "x");
        S.EveSettingsDir = _eve.Path;
        return new EveSettingsModel(_t.Ctx, () => false, _ => names ?? new Dictionary<string, string>());
    }

    [Fact]
    public void EvePage_ClaimsTheWholeOldPanel()
    {
        var editor = SettingsRegistry.Items.OfType<EditorItem>().Single(e => e.Id == "tools.eve.editor");
        Assert.Equal(34, editor.Replaces.Distinct().Count());
        Assert.Contains("OnFetchESI", editor.Replaces);
        Assert.Contains("BtnAccountCopyMode", editor.Replaces);
        Assert.Contains("AppSettings.EveManager", editor.Binds);
        Assert.Equal(ToolsPages.EveId, SettingsRegistry.PageOf("tools.eve.editor")!.Id);
    }

    [Fact]
    public void Editor_OpensOnWholeProfile_AndWritesNothing() => Sta.Run(() =>
    {
        var editor = new EveSettingsEditor(_t.Ctx, TempModel());
        Assert.Equal(EveCopyMode.Profile, editor.Mode);
        Assert.True(editor.IsShown(EveCopyMode.Profile));
        Assert.False(editor.IsShown(EveCopyMode.Character));
        Assert.False(editor.IsShown(EveCopyMode.Account));
        Assert.Single(editor.Model.Profiles);
        Assert.False(_t.Timer.Armed);
    });

    [Fact]
    public void Editor_ModeSwitch_ShowsOneMode_AndListsTheProfilesEntries() => Sta.Run(() =>
    {
        var editor = new EveSettingsEditor(_t.Ctx, TempModel(new Dictionary<string, string> { ["900"] = "Logi" }));
        editor.SetMode(EveCopyMode.Character);
        Assert.True(editor.IsShown(EveCopyMode.Character));
        Assert.False(editor.IsShown(EveCopyMode.Profile));
        Assert.Equal(new[] { "900" }, editor.CharacterSourceIds);
        editor.SetMode(EveCopyMode.Account);
        Assert.True(editor.IsShown(EveCopyMode.Account));
        Assert.False(_t.Timer.Armed);
    });

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is T hit) yield return hit;
            foreach (var deeper in Descendants<T>(child)) yield return deeper;
        }
    }

    private static System.Windows.Controls.Button ButtonFor(DependencyObject root, string key) =>
        Descendants<System.Windows.Controls.Button>(root).Single(b => ButtonKeys.Of(b) == key);

    /// <summary>Ticks survive a search redraw, so a target the search hides is still copied onto: the question names it.</summary>
    [Fact]
    public void CharacterCopyConfirm_NamesTargetsTheSearchHides() => Sta.Run(() =>
    {
        foreach (var (profile, ids) in new[] { ("settings_A", new[] { "900" }), ("settings_B", new[] { "901", "902", "903" }) })
        {
            var dir = Path.Combine(_eve.Path, profile);
            Directory.CreateDirectory(dir);
            foreach (var id in ids) File.WriteAllText(Path.Combine(dir, $"core_char_{id}.dat"), "x");
        }
        S.EveSettingsDir = _eve.Path;
        S.AccountCharacterMap["111"] = new List<string> { "900" };   // "Also copy the account settings" is on by default: it needs the source's account
        var names = new Dictionary<string, string> { ["900"] = "Source", ["901"] = "Alpha", ["902"] = "Bravo", ["903"] = "Charlie" };
        var editor = new EveSettingsEditor(_t.Ctx, new EveSettingsModel(_t.Ctx, () => false, _ => names));
        editor.SetMode(EveCopyMode.Character);

        Descendants<System.Windows.Controls.RadioButton>(editor).Single(r => ButtonKeys.Text(r) == "Source (900)").IsChecked = true;
        var search = Descendants<System.Windows.Controls.TextBox>(editor)
            .First(b => System.Windows.Automation.AutomationProperties.GetName(b) == "L.S.Eve.Targets L.S.Eve.Search");   // the character panel comes before the account one
        void Tick(string label) =>
            Descendants<System.Windows.Controls.CheckBox>(editor).Single(c => ButtonKeys.Text(c) == label).IsChecked = true;
        Tick("Alpha (901)");
        Tick("Bravo (902)");
        search.Text = "Charlie";                                   // hides the two ticked targets
        Assert.DoesNotContain(Descendants<System.Windows.Controls.CheckBox>(editor), c => ButtonKeys.Text(c) == "Alpha (901)");
        Tick("Charlie (903)");

        _t.Host.ConfirmAnswer = false;
        ButtonFor(editor, "L.S.Eve.CopyCharacter").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        var body = _t.Host.ConfirmBodies.Single();
        Assert.Contains("Alpha (901)", body);
        Assert.Contains("Bravo (902)", body);
        Assert.Contains("Charlie (903)", body);
    });

    /// <summary>Review Focus 5: values an old or hand-edited file can hold. Opening a page must not "fix" them.</summary>
    [Fact]
    public void OpeningEveryNewPage_WritesNothing() => Sta.Run(() =>
    {
        Directory.CreateDirectory(Path.Combine(_eve.Path, "settings_Default"));
        S.EveSettingsDir = _eve.Path;                        // never the real EVE folder in a test
        S.AlertToastDirection = 5;                           // shown as Left
        S.AlertHubEnabled = true;
        S.AlertHubAutoHide = true;
        S.AlertOpacityPercent = 33;                          // between slider steps
        S.AlertTextPosition = "";                            // painted top left
        S.SeverityFlashRates["warning"] = 130;               // between steps
        S.SoundCooldowns["attack"] = -2;                     // the runtime's "no wait"
        S.AlertDurations["decloak"] = -1;                    // the severity's time
        S.AlertSoundVolume = 150;                            // over the slider
        S.StatOverlayOpacity = 3;                            // under the 4 % floor
        S.StatOverlayFontSize = 40;                          // over the slider
        S.StatOverlayBgColor = "0x112233";                   // the old picker's form
        S.StatLoggingEnabled = true;
        S.StatLogRetentionDays = 0;                          // the warning shows
        S.RtssFpsLimit = 20;                                 // not one of the choices
        S.ShowRtssFps = true;
        S.FpsOverlayMarginX = 900;                           // outside the box's range: shown, not refused
        S.ManageAffinity = true;
        P.Hotkeys["Logi"] = new HotkeyBinding();
        P.PerClientCores["Logi"] = 99;                       // a core this PC doesn't have
        S.PerCharacterStats["Logi"] = new CharacterStatSettings { ForcedOn = StatMetrics.IncludeNpc };
        var before = JsonSerializer.Serialize(S);
        var timer = new FakeTimer();
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), timer);
        foreach (var id in new[]
        {
            AlertsPages.EventsId, AlertsPages.LookId, AlertsPages.SoundsId, AlertsPages.HubId,
            PerformancePages.CpuId, PerformancePages.GpuId, PerformancePages.FpsId,
            ToolsPages.StatsId, ToolsPages.EveId, CharacterPage.IdFor("Logi"),
        })
        {
            h.Open(id, pumpMs: 300);                      // lets the slider cards' Delay=150 bindings run
            h.SaveFullPage("page-" + id.Replace('/', '-') + "-odd");
        }
        Assert.False(timer.Armed);
        Assert.Equal(before, JsonSerializer.Serialize(S));
    });

    [Fact]
    public void Fit_FillsTheViewport_NeverBelowTheFloor()
    {
        Assert.Equal(560, EveListHeight.Fit(1000, 300, 140));
        Assert.Equal(160, EveListHeight.Fit(400, 300, 140));    // the page scrolls instead
        Assert.Equal(160, EveListHeight.Fit(0, 0, 0));
        Assert.Equal(90, EveListHeight.Fit(400, 300, 140, floor: 90));
    }

    [Fact]
    public void Fit_SubtractsWhatIsAboveAndBelow()
    {
        var baseline = EveListHeight.Fit(1000, 300, 100);
        Assert.Equal(baseline - 50, EveListHeight.Fit(1000, 350, 100));
        Assert.Equal(baseline - 50, EveListHeight.Fit(1000, 300, 150));
        Assert.Equal(baseline + 50, EveListHeight.Fit(1050, 300, 100));
    }

}
