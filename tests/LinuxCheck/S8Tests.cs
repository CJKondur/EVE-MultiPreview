using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using EveMultiPreview.Linux;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.LinuxChecks;

/// <summary>S8: the last NotYet cards ported (text template, playtime, version picker, bug report, EVE settings tool,
/// quick-switch wheel).</summary>
public sealed class S8Tests
{
    private static string Repo([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
    private static string Source(string relative) => File.ReadAllText(Path.Combine(Repo(), relative));

    private static IEnumerable<PageItem> Shown(string? characterPage = null) =>
        (characterPage == null ? LinuxSupport.Pages : LinuxSupport.Pages.Append(LinuxSupport.Dynamic(CharacterPage.IdFor(characterPage))!))
            .SelectMany(p => p.Sections).SelectMany(s => s.Items);

    [Fact]
    public void TextTemplateAndPlaytimeCardsAreSupported_WithTheEditor()
    {
        foreach (var id in new[] { "thumbs.text.template", "app.diagnostics.trackPlaytime", "app.diagnostics.playtimeHistory" })
            Assert.Equal(LinuxSupport.Support.Supported, LinuxSupport.Items[id]);
        Assert.Contains(EditorIds.TextTemplateEditor, LinuxEditors.Ids);
    }

    [Fact]
    public void TemplateExamplesAreTheWindowsOnes()
    {
        var code = Source(Path.Combine("SettingsUi", "Pages", "Thumbnails", "TextTemplateEditor.cs"));
        var list = Regex.Match(code, @"ExampleTemplates\s*=\s*\{(?<l>[^}]*(\}[^}]*)*?)\};").Groups["l"].Value;
        var windows = Regex.Matches(list, "\"((?:[^\"\\\\]|\\\\.)*)\"").Select(m => m.Groups[1].Value).ToArray();
        Assert.NotEmpty(windows);
        Assert.Equal(windows, SettingsEditors.TextTemplateExamples);
    }

    [Fact]
    public void ClearPlaytimeAndForgetRunTheLinuxBodies()
    {
        // The shared bodies empty the running app's ledger through ThumbnailManager, which Linux has not: each would leave the
        // ledger to write the names back at its next save.
        var clear = Shown().OfType<ActionRow>().Single(r => r.Id == "app.diagnostics.playtimeHistory").Actions.Single(a => a.Id == "app.diagnostics.clearPlaytime");
        Assert.Equal(typeof(LinuxSupport), Outer(clear.Run.Method.DeclaringType!));
        var forget = Shown("Fixture Pilot").OfType<ActionRow>().Single(r => r.Id == "character.forgetRow").Actions.Single(a => a.Id == "character.forget");
        Assert.Equal(typeof(LinuxSupport), Outer(forget.Run.Method.DeclaringType!));
    }

    [Fact]
    public void VersionPickerIsSupported_AndItsHelpLeavesTheWindowsMarkerOut()
    {
        Assert.Equal(LinuxSupport.Support.Supported, LinuxSupport.Items["app.about.installVersion"]);
        Assert.Contains("app.about.installVersion", LinuxEditors.Ids);
        Assert.Equal("L.Linux.Help.Updates", LinuxSupport.Key("L.Help.app.about.updates.Body"));
        foreach (var code in new[] { "en", "de", "fr", "es", "it", "ru", "zh", "ja", "ko" })
        {
            LocalizationService.SetLanguage(code);
            string windows = LocalizationService.Str("L.Help.app.about.updates.Body", ""), linux = LocalizationService.Str("L.Linux.Help.Updates", "");
            Assert.NotEqual("", linux);
            Assert.True(windows.StartsWith(linux, StringComparison.Ordinal) && windows.Length > linux.Length, code);   // the last paragraph is gone
        }
        LocalizationService.SetLanguage("en");
    }

    [Fact]
    public void BugReportIsSupported_ReadsWhatWindowsReads_AndSaysNoWindowsWords()
    {
        Assert.Equal(LinuxSupport.Support.Supported, LinuxSupport.Items["app.diagnostics.bugReport"]);
        var create = Shown().OfType<ActionRow>().Single(r => r.Id == "app.diagnostics.bugReport").Actions.Single(a => a.Id == "app.diagnostics.createReport");
        Assert.Equal(typeof(LinuxSupport), Outer(create.Run.Method.DeclaringType!));

        // The same character stores masked, and the same own logs, as the Windows gatherer (BugReportSources).
        static List<string> Stores(string code) => Regex.Matches(code, @"names\.AddRange\((.*?)\);").Select(m => m.Groups[1].Value).ToList();
        string windows = Source(Path.Combine("SettingsUi", "Pages", "BugReportSources.cs")), linux = Source(Path.Combine("Linux", "LinuxBugReport.cs"));
        Assert.True(Stores(windows).Count > 20);
        Assert.Equal(Stores(windows), Stores(linux));
        static string OwnLog(string code) => Regex.Match(code, "OwnLog = new\\(@\"(.*?)\"").Groups[1].Value;
        Assert.NotEqual("", OwnLog(windows));
        Assert.Equal(OwnLog(windows), OwnLog(linux));
        Assert.DoesNotContain("playtime", linux, StringComparison.OrdinalIgnoreCase);   // PlaytimeTests' rule for the Windows gatherer
        Assert.Equal(new[] { "debug_alerts.log", "error_log.txt" }, LinuxBugReport.LogFileNames(new[] { "error_log.txt", "notes.txt", "debug_alerts.log", "playtime.json" }));

        foreach (var key in new[] { "L.Help.app.diagnostics.report.Body", "L.Report.Note" })
        {
            Assert.NotEqual(key, LinuxSupport.Key(key));
            foreach (var code in new[] { "en", "de", "fr", "es", "it", "ru", "zh", "ja", "ko" })
            {
                LocalizationService.SetLanguage(code);
                var text = LocalizationService.Str(LinuxSupport.Key(key), "");
                Assert.NotEqual("", text);
                Assert.DoesNotContain("Windows", text);
            }
        }
        LocalizationService.SetLanguage("en");
    }

    [Fact]
    public void TheLinuxReportKeepsTheSharedRules()
    {
        // Made-up values through the shared Build the Linux gatherer calls: the webhook, the user's folder and the PC's name go.
        var files = BugReport.Build(new[] { "Settings folder: /home/fixtureuser/.config/EVE MultiPreview" }, Array.Empty<string>(),
            "{ \"PushDiscordWebhook\": \"https://discord.com/api/webhooks/1/x\" }",
            new[] { new BugReportLog("error_log.txt", new[] { "FIXTURE-PC: Fixture Pilot at /home/fixtureuser/x" }) },
            "fixtureuser", "/home/fixtureuser", "FIXTURE-PC", new[] { "Fixture Pilot" }, maskNames: true);
        var all = string.Join("\n", files.Select(f => f.Text));
        Assert.DoesNotContain("fixtureuser", all);
        Assert.DoesNotContain("FIXTURE-PC", all);
        Assert.DoesNotContain("discord.com", all);
        Assert.DoesNotContain("Fixture Pilot", all);
        Assert.Contains("/home/" + BugReport.UserMark + "/", all);
    }

    [Fact]
    public void EveSettingsToolIsSupported_AndFindsTheProtonFolderAsWindowsChoosesIt()
    {
        Assert.Equal(LinuxSupport.Support.Supported, LinuxSupport.Items["tools.eve.editor"]);
        Assert.Contains("tools.eve.editor", LinuxEditors.Ids);
        var dir = Path.Combine(Path.GetTempPath(), "evemp-s8-eve-" + Guid.NewGuid().ToString("N"));
        try
        {
            string missing = Path.Combine(dir, "nothing"), root = Path.Combine(dir, "CCP", "EVE");
            string singularity = Path.Combine(root, "c_ccp_eve_sisi_singularity"), tq = Path.Combine(root, "c_ccp_eve_tq_tranquility");
            Directory.CreateDirectory(Path.Combine(singularity, "settings_Default"));
            Assert.Equal("", EveLogs.FindEveDir("", new[] { missing }));
            Assert.Equal(singularity, EveLogs.FindEveDir("", new[] { missing, root }));
            Directory.CreateDirectory(Path.Combine(tq, "settings_Default"));
            Directory.CreateDirectory(Path.Combine(root, "EVEMPBackups", "settings_x"));   // no underscore: never the install folder
            Directory.SetLastWriteTimeUtc(singularity, DateTime.UtcNow.AddHours(1));   // newer, and still not chosen
            Assert.Equal(tq, EveLogs.FindEveDir("", new[] { root }));   // Tranquility first, as on Windows
            // A folder the player chose wins; a chosen settings_ profile means its parent.
            Assert.Equal(singularity, EveLogs.FindEveDir(singularity, new[] { root }));
            Assert.Equal(singularity, EveLogs.FindEveDir(Path.Combine(singularity, "settings_Default"), new[] { root }));
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
        Assert.All(EveLogs.ProtonSettingsRoots("/home/fixture"), r => Assert.EndsWith("compatdata/8500/pfx/drive_c/users/steamuser/AppData/Local/CCP/EVE", r));

        Assert.Equal("L.Linux.Eve.NotFound", LinuxSupport.Key("L.S.Eve.NotFound"));
        foreach (var code in new[] { "en", "de", "fr", "es", "it", "ru", "zh", "ja", "ko" })
        {
            LocalizationService.SetLanguage(code);
            var text = LocalizationService.Str("L.Linux.Eve.NotFound", "");
            Assert.Contains("compatdata/8500", text);
            Assert.DoesNotContain("%LOCALAPPDATA%", text);
        }
        LocalizationService.SetLanguage("en");
    }

    [Fact]
    public void QuickSwitchIsSupported_AndOrdersTheCardsAsWindows()
    {
        Assert.Equal(LinuxSupport.Support.Supported, LinuxSupport.Items["clients.hotkeys.quickSwitch"]);
        // The saved order's running characters first (in the saved spelling), then the other running ones by name; a saved
        // character that isn't running and a login screen ("") have no card.
        Assert.Equal(new[] { "Fixture Cee", "fixture alpha", "Fixture Bee", "Fixture Dee" },
            QuickSwitchWindow.Order(new[] { "Fixture Dee", "Fixture Alpha", "", "Fixture Bee", "Fixture Cee" }, new[] { "Fixture Gone", "Fixture Cee", "fixture alpha" }));
        Assert.Empty(QuickSwitchWindow.Order(Array.Empty<string>(), new[] { "Fixture Cee" }));
        // The shared layout the Linux wheel places its cards by: a ring on a big screen, rows on a small one.
        Assert.True(EveMultiPreview.Views.QuickSwitchLayout.For(6, new System.Windows.Size(1700, 900)).Ring);
        var rows = EveMultiPreview.Views.QuickSwitchLayout.For(20, new System.Windows.Size(700, 500));
        Assert.False(rows.Ring);
        Assert.Equal(0, rows.SlotAt(new System.Windows.Point(1, 1)));
    }

    private static Type Outer(Type t)
    {
        while (t.DeclaringType != null) t = t.DeclaringType;
        return t;
    }
}
