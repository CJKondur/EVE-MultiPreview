using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #23: the player sees every file before anything is saved, chooses where it goes, and nothing else is
/// written. The window is shown off-screen; no pixel is read, no dialog is shown, no real log is read.</summary>
public class BugReportWindowTests
{
    private static IReadOnlyList<BugReportFile> Files(bool masked) => new[]
    {
        new BugReportFile("about.txt", "EVE MultiPreview 3.0.0"),
        new BugReportFile("settings.json", masked ? "Character 1" : "Fixture Alpha"),
        new BugReportFile("logs/debug_log.txt", "line"),
    };

    [Fact]
    public void TheWindow_ShowsEveryFile_AndItsText_BeforeAnythingIsSaved() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        bool asked = false;
        var window = h.Show(new BugReportWindow(Files, _ => { asked = true; return null; }, _ => { }));
        Assert.Equal(new[] { "about.txt", "settings.json", "logs/debug_log.txt" }, window.Files.Select(f => f.Name));
        Assert.Equal("EVE MultiPreview 3.0.0", window.Shown);
        window.Select(1);
        Assert.Equal("Character 1", window.Shown);
        Assert.True(window.MaskNames);                                            // names hidden unless the player says otherwise
        Assert.Contains(TestStrings.English()["L.Report.Note"], window.Texts);
        Assert.False(asked);
    });

    [Fact]
    public void TheNamesSwitch_BuildsTheFilesAgain() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var calls = new List<bool>();
        var window = h.Show(new BugReportWindow(m => { calls.Add(m); return Files(m); }, _ => null, _ => { }));
        window.MaskNames = false;
        window.Select(1);
        Assert.Equal(new[] { true, false }, calls);
        Assert.Equal("Fixture Alpha", window.Shown);
    });

    [Fact]
    public void Save_WritesTheZip_WhereThePlayerChose_AndNowhereElse() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        using var dir = new TempDir();
        var saved = new List<string>();
        string? choice = null;
        var window = h.Show(new BugReportWindow(Files, _ => choice, saved.Add));
        Assert.False(window.Save());                                              // cancelled
        Assert.Empty(Directory.GetFiles(dir.Path));
        choice = dir.File("report.zip");
        Assert.True(window.Save());
        Assert.Equal(new[] { choice }, saved);
        using var zip = ZipFile.OpenRead(choice);
        Assert.Equal(window.Files.Select(f => f.Name), zip.Entries.Select(e => e.FullName));
    });

    [Fact]
    public void AReportThatCannotBeMade_SaysSo_AndNothingCanBeSaved() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        bool fail = false, asked = false;
        var window = h.Show(new BugReportWindow(m => fail ? throw new InvalidDataException("fixture failure") : Files(m),
            _ => { asked = true; return null; }, _ => { }));
        fail = true;
        window.MaskNames = false;                                                 // the unmasked files could not be made
        Assert.Empty(window.Files);                                               // the masked ones are not left behind a cleared switch
        Assert.Equal("", window.Shown);
        Assert.Equal(string.Format(TestStrings.English()["L.Report.BuildFailed"], "fixture failure"), window.Status);
        Assert.False(window.Save());
        Assert.False(asked);

        using var h2 = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var first = h2.Show(new BugReportWindow(_ => throw new InvalidDataException("fixture failure"), _ => null, _ => { }));
        Assert.Empty(first.Files);
        Assert.Equal(string.Format(TestStrings.English()["L.Report.BuildFailed"], "fixture failure"), first.Status);
    });

    /// <summary>A list of files whose second walk writes the first file and then fails: the window's list is the
    /// first walk, the zip the second, so the save fails half way through the zip.</summary>
    private sealed class FailsHalfWayThroughTheZip : IReadOnlyList<BugReportFile>
    {
        private readonly IReadOnlyList<BugReportFile> _files = Files(true);
        private int _walks;
        public BugReportFile this[int index] => _files[index];
        public int Count => _files.Count;
        public IEnumerator<BugReportFile> GetEnumerator() => ++_walks > 1 ? Fail() : _files.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        private IEnumerator<BugReportFile> Fail()
        {
            yield return _files[0];
            throw new InvalidOperationException(@"fixture failure at C:\Users\fixtureuser\Desktop");
        }
    }

    /// <summary>Review fixes 1-3: a save that fails half way leaves the earlier file as it was and no .tmp, any
    /// exception lands on the status line, and the error's text goes through the redactor.</summary>
    [Fact]
    public void ASaveThatFailsHalfWay_LeavesNoCutZip_AndSaysWhyWithoutTheUser() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        using var dir = new TempDir();
        var choice = dir.File("report.zip");
        File.WriteAllText(choice, "earlier");
        var saved = new List<string>();
        var window = h.Show(new BugReportWindow(_ => new FailsHalfWayThroughTheZip(), _ => choice, saved.Add,
            text => text.Replace("fixtureuser", "<user>", StringComparison.Ordinal)));
        Assert.False(window.Save());
        Assert.Equal(new[] { choice }, Directory.GetFiles(dir.Path));
        Assert.Equal("earlier", File.ReadAllText(choice));
        Assert.Empty(saved);
        Assert.Equal(string.Format(TestStrings.English()["L.Report.Failed"], @"fixture failure at C:\Users\<user>\Desktop"), window.Status);

        var failing = h.Show(new BugReportWindow(_ => throw new IOException(@"C:\Users\fixtureuser\AppData is locked"), _ => null, _ => { },
            text => text.Replace("fixtureuser", "<user>", StringComparison.Ordinal)));
        Assert.Equal(string.Format(TestStrings.English()["L.Report.BuildFailed"], @"C:\Users\<user>\AppData is locked"), failing.Status);
    });

    /// <summary>The app's redactor takes the user's folder and the PC's name out of an error, as the report does; the
    /// window opened by the actions gets it.</summary>
    [Fact]
    public void TheWindowsErrors_LoseTheUserAndThePc()
    {
        var redact = BugReportSources.Redactor("fixtureuser", @"C:\Users\fixtureuser", "FIXTURE-PC");
        Assert.Equal(@"Access to C:\Users\<user>\Desktop\x.zip on <pc> is denied",
            redact(@"Access to C:\Users\fixtureuser\Desktop\x.zip on FIXTURE-PC is denied"));
        Assert.Contains("BugReportSources.Redactor(Environment.UserName, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.MachineName)",
            SourceText.Code("SettingsUi", "Pages", "BugReportSources.cs"));
    }

    [Fact]
    public void OnlyMultiPreviewsOwnLogs_AreTaken()
    {
        Assert.Equal(new[] { "debug_alerts.log", "debug_log.txt", "debug_window_hooks.log", "error_log.txt" },
            BugReportSources.LogFileNames(new[] { "error_log.txt", "notes.txt", "debug_log.txt", "debug_alerts.log", "debug_alerts.log.bak", "debug_window_hooks.log", "Debug_X.LOG.exe", "custom_alerts.json" }));
        var app = SourceText.Code("App.xaml.cs");
        Assert.Contains("\"" + BugReportSources.PerfLogName + "\"", app);
        Assert.Contains("\"" + BugReportSources.SettingsDiagLogName + "\"", app);
    }

    [Fact]
    public void EveryCharacterMultiPreviewKnows_IsMasked_RunningFirst()
    {
        var s = new AppSettings();
        var other = new Profile();
        other.Hotkeys["Fixture Hotkey"] = new HotkeyBinding();
        other.Groups["g"] = new ThumbnailGroup { Members = { "Fixture Member" } };
        other.HotkeyGroups["h"] = new HotkeyGroup { Characters = { "Fixture Cycler" } };
        other.ThumbnailPositions["Fixture Placed"] = new ThumbnailRect();
        other.ClientSlots.Add(new ClientSlot { Characters = { "Fixture Slotted" } });
        s.Profiles["Other"] = other;
        s.ThumbnailAnnotations["Fixture Labelled"] = "logi";
        s.PerCharacterStats["Fixture Stats"] = new CharacterStatSettings();
        s.ThumbnailGroups.Add(new ThumbnailGroup { Members = { "Fixture Grouped" } });
        s.EveManager = new AhkEveManager
        {
            CharNameCache = new Dictionary<string, AhkCharCacheEntry> { ["2112000003"] = new AhkCharCacheEntry { Name = "Fixture Cached" } },
        };
        var names = BugReportSources.Characters(s, new[] { "Fixture Running", "fixture placed" });
        Assert.Equal("Fixture Running", names[0]);
        foreach (var n in new[] { "Fixture Hotkey", "Fixture Member", "Fixture Cycler", "Fixture Labelled", "Fixture Stats", "Fixture Slotted", "Fixture Grouped", "Fixture Cached" })
            Assert.Contains(n, names);
        Assert.Single(names, n => n.Equals("Fixture Placed", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void TheCard_IsOnDiagnostics_WithItsHelp_AndTheNoticeOffersIt()
    {
        Assert.Equal("app.diagnostics", SettingsRegistry.PageOf("app.diagnostics.bugReport")!.Id);
        Assert.Equal(("app.diagnostics", "report"), (HelpTopics.ForSetting("app.diagnostics.bugReport")!.PageId, HelpTopics.ForSetting("app.diagnostics.bugReport")!.Id));
        var app = SourceText.Code("App.xaml.cs");
        int at = app.IndexOf("private void ShowUncleanExitNotice(DateTime started)", StringComparison.Ordinal);
        var body = app[at..app.IndexOf("\n    }", at, StringComparison.Ordinal)];
        Assert.Contains("LocalizationService.Str(\"L.Start.Crash.Report\", \"Create a bug report\")", body);
        Assert.Contains("else if (notice.Choice == 1) OpenBugReport();", body);
        Assert.Contains("\"BugReportWindow.cs\"", File.ReadAllText(RepoPaths.File("tests", "EveMultiPreview.Tests", "LookScanTests.cs")));
    }

    [Fact]
    public void TheWordsAndTheHelp_AreInNineLanguages() => NewKeys.InNineLanguages(
        "L.S.Sec.app.diagnostics.report", "L.S.app.diagnostics.bugReport", "L.S.app.diagnostics.bugReport.Desc",
        "L.S.Act.app.diagnostics.createReport", "L.Report.Title", "L.Report.Intro", "L.Report.MaskNames", "L.Report.Note",
        "L.Report.Save", "L.Report.Close", "L.Report.Saved", "L.Report.Failed", "L.Report.BuildFailed", "L.Report.ZipFilter",
        "L.Start.Crash.Report", "L.Help.app.diagnostics.report.Title", "L.Help.app.diagnostics.report.Body");

    /// <summary>Ruling F11: the Save dialog's filter is a catalog text, and every language keeps the pattern after the bar.</summary>
    [Fact]
    public void TheSaveDialogsFilter_IsTranslated_AndKeepsItsPattern()
    {
        foreach (var language in new[] { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" })
        {
            var parts = TestStrings.Load(language)["L.Report.ZipFilter"].Split('|');
            Assert.True(parts.Length == 2 && parts[0].Trim().Length > 0 && parts[1] == "*.zip", language);
        }
        Assert.Contains("Filter = LocalizationService.Str(\"L.Report.ZipFilter\", \"" + TestStrings.English()["L.Report.ZipFilter"] + "\")",
            SourceText.Code("SettingsUi", "Pages", "BugReportSources.cs"));
    }
}
