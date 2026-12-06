using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using EveMultiPreview.SettingsUi;
using Button = System.Windows.Controls.Button;
using ButtonBase = System.Windows.Controls.Primitives.ButtonBase;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #51: the settings window's action buttons carry an access key ("Back up the _ticked profiles", Alt+T),
/// no two buttons of a page share one, in all nine languages. A toggle or a text box has none: hundreds of them would
/// exhaust the alphabet and read badly aloud.</summary>
public class AccessKeysTests : IDisposable
{
    private readonly TestSettings _t = new();
    private readonly TempDir _eve = new();
    public void Dispose() { _t.Dispose(); _eve.Dispose(); }

    public static readonly string[] Languages = { "en", "de", "fr", "es", "it", "ru", "zh", "ja", "ko" };
    public static IEnumerable<object[]> LanguageData => Languages.Select(l => new object[] { l });

    /// <summary>The action buttons that carry a marker, in every language. A new button is added here on purpose (with a
    /// letter its page has free) or listed in <see cref="Unmarked"/> with the reason.</summary>
    public static readonly string[] Audited =
    {
        "L.S.Act.home.showAll", "L.S.CycleOrder.Add", "L.S.Characters.Add", "L.S.Refused.Again", "L.S.Act.clients.groups.new", "L.S.NeverMinimize.Add",
        "L.S.Act.clients.windows.addSlot", "L.S.Act.clients.windows.snapNow", "L.S.Act.thumbs.appearance.applySize",
        "L.S.Act.thumbs.text.openGroups", "L.S.Act.thumbs.layout.identify", "L.S.Presets.Apply", "L.S.Presets.Remap", "L.S.Presets.Delete",
        "L.S.Presets.Save", "L.S.Presets.Export", "L.S.Presets.Import", "L.S.Presets.CopyCode", "L.S.Presets.PasteCode", "L.S.Presets.ExportImage",
        "L.S.Align.All", "L.S.Align.Clear", "L.S.Act.thumbs.layout.alignLeft", "L.S.Act.thumbs.layout.alignRight", "L.S.Act.thumbs.layout.alignTop",
        "L.S.Act.thumbs.layout.alignBottom", "L.S.Act.thumbs.layout.matchWidth", "L.S.Act.thumbs.layout.matchHeight", "L.S.Act.thumbs.layout.undo",
        "L.S.Act.thumbs.layout.redo", "L.S.Act.thumbs.layout.reset", "L.S.Pip.Add", "L.S.Act.thumbs.crops.add", "L.S.GroupAlerts.OpenGroups",
        "L.S.GroupAlerts.Clear", "L.S.Snoozes.EndAll", "L.S.Snoozes.Add", "L.S.Act.alerts.hub.resetPosition", "L.S.Notify.TestButton",
        "L.S.Push.Save", "L.S.Push.TestButton", "L.S.Push.Remove", "L.S.Act.alerts.hub.openHistory", "L.S.Rules.Add", "L.S.Rules.Ex.Name",
        "L.S.Rules.Ex.Cyno", "L.S.Rules.Ex.Ping", "L.S.Act.perf.gpu.lowGpu", "L.S.Act.perf.fps.apply", "L.S.Act.perf.fps.copyFile",
        "L.S.Act.perf.fps.openFolder", "L.S.Eve.Find", "L.S.Eve.StandardBackup", "L.S.Eve.Refresh", "L.S.Eve.BackUp", "L.S.Eve.CopyProfile",
        "L.S.Eve.CopyCharacter", "L.S.Eve.CopyAccount", "L.S.Eve.Detect", "L.S.Eve.SetLabel", "L.S.Eve.FetchNames", "L.S.Cmd.Copy",
        "L.S.Cmd.Shortcut", "L.S.Cmd.TryIt", "L.S.Cmd.MakeButtons", "L.S.Cmd.Plugin.Install", "L.S.Cmd.Plugin.Update", "L.S.Cmd.Plugin.Reinstall","L.S.Profile.New", "L.S.Profile.Copy", "L.S.Profile.Compare", "L.S.Profile.Delete",
        "L.S.Profile.CopyLookCode", "L.S.Profile.CopyProfileCode", "L.S.Profile.FromCode", "L.S.AutoProfile.Add", "L.S.AutoProfile.AddRunning",
        "L.S.Act.app.profiles.backupNow", "L.S.Act.app.profiles.export", "L.S.Act.app.profiles.import", "L.S.Act.app.profiles.openFolder",
        "L.S.Act.app.about.checkNow", "L.S.Act.app.about.github", "L.S.Act.app.about.install", "L.S.Act.app.about.cleanUninstall",
        "L.S.Act.app.diagnostics.openErrorLog", "L.S.Act.app.diagnostics.createReport", "L.S.Act.app.diagnostics.clearPlaytime",
        "L.S.Act.app.diagnostics.openLogs", "L.S.Act.character.openGroups", "L.S.Act.character.applySize", "L.S.Act.character.resetColors",
        "L.S.StatsPicker.Reset", "L.S.Act.character.openCrops", "L.S.Act.character.forget",
    };

    /// <summary>Buttons that deliberately carry no marker, and why.</summary>
    public static readonly string[] Unmarked =
    {
        // No letter was free on Thumbnails › Layout, whose page holds 24 buttons.
        "L.S.Presets.WallImage", "L.S.Act.thumbs.layout.distributeH", "L.S.Act.thumbs.layout.distributeV",
        // One label shared by buttons that sit side by side on a page (a key cannot be unique), or by a row each.
        "L.S.Shell.Browse", "L.S.Hotkey.Clear", "L.S.Shell.Retry", "L.S.Hotkey.None",
        "L.S.Slot.Delete", "L.S.Slot.Capture", "L.S.Slot.Fill", "L.S.Slot.AddCharacter",
        "L.S.Sounds.Change", "L.S.Sounds.Play", "L.S.Sounds.Tone", "L.S.Sounds.Clear", "L.S.Speech.Try", "L.S.Snoozes.End", "L.S.Changes.Undo",
        "L.S.Crops.CopyTo", "L.S.Crops.EditArea", "L.S.Crops.Delete",
        "L.S.Rules.Edit", "L.S.Rules.Done", "L.S.Rules.Duplicate", "L.S.Rules.Delete", "L.S.Rules.AddCharacter", "L.S.Rules.TestRun",
        "L.S.Pip.Remove",
        // The same buttons in every group's card on Clients › Groups (and "Add all running clients" shared with them).
        "L.S.Groups.Delete", "L.S.CycleOrder.Clear", "L.S.Groups.AddMember", "L.S.Groups.AddColour", "L.S.Running.AddAll",
        // A button whose label swaps between two texts (Open and Close, Show and Hide).
        "L.S.StatsPicker.Open", "L.S.StatsPicker.Close", "L.S.app.about.fonts.Show", "L.S.app.about.fonts.Hide",
    };

    /// <summary>The navigation (a page's name in the breadcrumb, the pane's entries) is not an action button.</summary>
    private static bool IsNavigation(string key) => key.StartsWith("L.S.Nav.") || key.StartsWith("L.S.Page.");

    [Theory]
    [InlineData("Apply", null, "Apply")]
    [InlineData("Back up the _ticked profiles", 't', "Back up the ticked profiles")]
    [InlineData("_Save", 'S', "Save")]
    [InlineData("Save __as", null, "Save _as")]
    [InlineData("_Save __as", 'S', "Save _as")]
    [InlineData("Next _", null, "Next ")]
    [InlineData("_Save _as", null, "Save as")]
    [InlineData("_1 item", null, "1 item")]
    [InlineData("_ Save", null, " Save")]
    [InlineData("_Добавить", 'Д', "Добавить")]
    [InlineData("备份(_B)", 'B', "备份(B)")]
    [InlineData("备份（_B）", 'B', "备份（B）")]
    [InlineData("", null, "")]
    [InlineData(null, null, "")]
    public void Of_Strip_Cases(string? text, char? key, string stripped)
    {
        Assert.Equal(key, AccessKeys.Of(text));
        Assert.Equal(stripped, AccessKeys.Strip(text));
    }

    [Theory]
    [InlineData("_Export…", "Export…")]
    [InlineData("导出(_E)…", "导出…")]
    [InlineData("备份(_B)", "备份")]
    [InlineData("导出（_E）…", "导出…")]
    [InlineData("내보내기(_E)…", "내보내기…")]
    [InlineData("Save __as (x)", "Save _as (x)")]
    public void Spoken_DropsTheMarker_AndACjkTextsKeyInBrackets(string text, string spoken) => Assert.Equal(spoken, AccessKeys.Spoken(text));

    /// <summary>The search lists a button by its words: a row shows no "_", in any language, and the English it also matches
    /// by has none either.</summary>
    [Theory]
    [MemberData(nameof(LanguageData))]
    public void NoSearchRow_ShowsAMarker(string lang)
    {
        var strings = TestStrings.Load(lang);
        var english = TestStrings.English();
        var index = SearchIndex.Build(SettingsRegistry.AllPages, HelpTopics.All,
            key => strings.TryGetValue(key, out var t) ? t : "", key => english.TryGetValue(key, out var t) ? t : "");
        Assert.Contains(index, e => e.Kind == SearchKind.Action);
        var marked = index.Where(e => e.Kind != SearchKind.Help && e.Text.Contains('_')).Select(e => e.Kind + " '" + e.Text + "'")
            .Concat(index.Where(e => e.Kind == SearchKind.Action && e.Alt.Contains('_')).Select(e => "alt '" + e.Alt + "'")).ToList();
        // A Chinese, Japanese or Korean row shows no key in brackets either: "导出", not "导出（E）".
        marked.AddRange(index.Where(e => e.Kind == SearchKind.Action && System.Text.RegularExpressions.Regex.IsMatch(e.Text + " " + e.Alt, @"[(（][A-Za-z][)）]"))
            .Select(e => "hint '" + e.Text + "'"));
        Assert.True(marked.Count == 0, lang + ": " + string.Join(" | ", marked));
    }

    /// <summary>The text each visible button of the window shows, with the button. Buttons of the page and of the
    /// shell's chrome alike. Only a text that follows a catalog key is a label: a profile or a character name on a
    /// button is the player's own text.</summary>
    private static List<(ButtonBase Button, string Text, bool Reads)> Buttons(DependencyObject root) =>
        SurfaceHarness.Descendants(root).OfType<ButtonBase>().Where(b => b.IsVisible)
            .Select(b => b.Content switch
            {
                AccessText a => (b, a.Text, true),
                string s when Loc.GetKey(b) != null => (b, s, true),
                TextBlock t when Loc.GetKey(t) != null => (b, t.Text, false),   // a TextBlock shows a "_" as it is
                _ => (b, "", true),                                               // a name or a number of the player's: not a label
            }).ToList();

    private static IEnumerable<string> AllPages() => SettingsRegistry.Pages.Select(p => p.Id).Append(CharacterPage.IdFor("Logi"));

    [Theory]
    [MemberData(nameof(LanguageData))]
    public void NoPage_HasTwoButtonsWithTheSameAccessKey(string lang) => Sta.Run(() =>
    {
        ShellHarness.ShowEverything(_t.Service.Settings, _eve.Path, _t.Service.ConfigDirectory);
        using var h = new ShellHarness(_t.Service, lang == "en" ? ShellHarness.English() : ShellHarness.Language(lang),
            fontLanguage: lang is "ja" or "zh" or "ko" ? lang : null);
        var problems = new List<string>();
        int marked = 0;
        foreach (var id in AllPages())
        {
            h.Open(id, pumpMs: 100);
            var buttons = Buttons(h.Root);
            problems.AddRange(buttons.Where(b => !b.Reads && AccessKeys.Of(b.Text) != null)
                .Select(b => $"{id}: '{b.Text}' shows its marker, it is not an AccessText"));
            foreach (var group in buttons.Where(b => AccessKeys.Of(b.Text) != null).GroupBy(b => char.ToUpperInvariant(AccessKeys.Of(b.Text)!.Value)))
            {
                marked += group.Count();
                if (group.Count() > 1) problems.Add($"{id}: {group.Key} is on " + string.Join(" and ", group.Select(b => "'" + b.Text + "'")));
            }
        }
        Assert.True(problems.Count == 0, $"{lang}: " + string.Join(" | ", problems));
        Assert.True(marked >= 60, $"{lang}: only {marked} marked buttons were found on the pages; the check is not looking at them");
    });

    [Theory]
    [MemberData(nameof(LanguageData))]
    public void EveryMarker_IsOnALetterThatIsInItsText(string lang)
    {
        var strings = TestStrings.Load(lang);
        var problems = new List<string>();
        foreach (var key in Audited)
        {
            var text = strings[key];
            var letter = AccessKeys.Of(text);
            if (letter == null) { problems.Add($"{key}: '{text}' has no valid marker"); continue; }
            bool inText = lang is "zh" or "ja" or "ko"
                ? text.Contains(lang == "ko" ? $"(_{letter})" : $"（_{letter}）")          // 备份（_B）: the Latin key in brackets (Korean keeps ASCII ones)
                : AccessKeys.Strip(text).ToUpperInvariant().Contains(char.ToUpperInvariant(letter.Value));
            if (!inText) problems.Add($"{key}: '{text}' marks a letter its text does not have");
        }
        Assert.True(problems.Count == 0, $"{lang}: " + string.Join(" | ", problems));
    }

    /// <summary>A CJK text keeps the key of the English text, so a player on a Latin keyboard finds one Alt+letter on a
    /// button in every language.</summary>
    [Theory]
    [InlineData("zh")]
    [InlineData("ja")]
    [InlineData("ko")]
    public void ACjkText_KeepsTheEnglishKey(string lang)
    {
        var english = TestStrings.Load("en");
        var strings = TestStrings.Load(lang);
        foreach (var key in Audited)
            Assert.Equal(char.ToUpperInvariant(AccessKeys.Of(english[key])!.Value), char.ToUpperInvariant(AccessKeys.Of(strings[key])!.Value));
    }

    [Fact]
    public void EveryButton_OfTheSettingsPages_IsAudited() => Sta.Run(() =>
    {
        var english = TestStrings.Load("en");
        var known = new HashSet<string>(Audited.Concat(Unmarked));
        var seen = new HashSet<string>(SettingsRegistry.Actions.Select(a => a.LabelKey));
        ShellHarness.ShowEverything(_t.Service.Settings, _eve.Path, _t.Service.ConfigDirectory);
        using var h = new ShellHarness(_t.Service, ShellHarness.English());
        foreach (var id in AllPages())
        {
            h.Open(id, pumpMs: 100);
            foreach (var button in SurfaceHarness.Descendants(h.Root).OfType<Button>())
                if (button.Content is TextBlock or AccessText && ButtonKeys.Of(button) is { } key && !IsNavigation(key)) seen.Add(key);
        }
        var unknown = seen.Where(k => !known.Contains(k)).OrderBy(k => k).ToList();
        Assert.True(unknown.Count == 0, "A button that is neither audited for an access key nor listed as without one: " + string.Join(", ", unknown));
        Assert.Empty(Audited.Intersect(Unmarked));
        Assert.Equal(Audited.Length, Audited.Distinct().Count());
        // A key with a marker is on the list, and a listed key has one: the list and the catalog agree.
        foreach (var key in Audited) Assert.NotNull(AccessKeys.Of(english[key]));
        foreach (var key in Unmarked.Where(english.ContainsKey)) Assert.Null(AccessKeys.Of(english[key]));
        var stray = english.Where(kv => kv.Key.StartsWith("L.S.Act.") && !kv.Key.EndsWith(".Confirm") && AccessKeys.Of(kv.Value) != null && !known.Contains(kv.Key));
        Assert.Empty(stray);
    });

    /// <summary>A label with a marker shows an underlined letter and reads aloud without the "_": the name a screen
    /// reader is given is the text without the marker.</summary>
    [Fact]
    public void AButtonName_HasNoUnderscore() => Sta.Run(() =>
    {
        ShellHarness.ShowEverything(_t.Service.Settings, _eve.Path, _t.Service.ConfigDirectory);
        using var h = new ShellHarness(_t.Service, ShellHarness.English());
        int checkedButtons = 0;
        foreach (var id in AllPages())
        {
            h.Open(id, pumpMs: 100);
            foreach (var (button, text, _) in Buttons(h.Root).Where(b => AccessKeys.Of(b.Text) != null))
            {
                var name = UIElementAutomationPeer.CreatePeerForElement(button)!.GetName();
                Assert.True(name == AccessKeys.Spoken(text), $"{id}: '{text}' is read as '{name}'");
                checkedButtons++;
            }
        }
        Assert.True(checkedButtons >= 60, $"only {checkedButtons} buttons were checked");
    });

    /// <summary>The key works: Alt+T on "Back up the _ticked profiles" is a click on it, and the same for a button made by
    /// the editor card.</summary>
    [Fact]
    public void PressingTheKey_ClicksTheButton() => Sta.Run(() =>
    {
        int clicks = 0;
        var button = EditorCard.Button("L.Test.AccessKey", () => clicks++);
        var window = new Window
        {
            Content = new StackPanel { Children = { button } }, Width = 300, Height = 200, Left = -10000, Top = -10000,
            ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None,
        };
        window.Resources["L.Test.AccessKey"] = "Back up the _ticked profiles";
        window.Show();
        try
        {
            window.UpdateLayout();
            var source = PresentationSource.FromVisual(window);
            Assert.True(AccessKeyManager.IsKeyRegistered(source, "T"), "the key is not registered");
            var processed = AccessKeyManager.ProcessKey(source, "T", false);
            Assert.True(clicks == 1, $"processed={processed}, clicks={clicks}");
            Assert.Equal("Back up the ticked profiles", UIElementAutomationPeer.CreatePeerForElement(button)!.GetName());
        }
        finally { window.Close(); }
    });
}

/// <summary>The resource key of a button made from a key: its content is a TextBlock or an AccessText that shows it.</summary>
public static class ButtonKeys
{
    /// <summary>The words a button, check box or radio shows as its content: a string, or the TextBlock holding a name as it is.</summary>
    public static string? Text(ContentControl c) => c.Content switch { string s => s, TextBlock t => t.Text, AccessText a => a.Text, _ => null };

    public static string? Of(ContentControl button) => button.Content switch
    {
        TextBlock t => Loc.GetKey(t),
        AccessText a => Loc.GetKey(a),
        _ => Loc.GetKey(button),
    };
}
