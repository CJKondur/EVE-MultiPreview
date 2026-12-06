using System.Collections.Generic;
using System.Linq;
using System.Windows;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

public class AppPagesTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();

    private static SettingDescriptor Find(string id) => SettingsRegistry.Settings.Single(s => s.Id == id);

    [Fact]
    public void Language_OffersAutomaticThenEveryShippedLanguage()
    {
        var d = Find("app.general.language");
        Assert.Equal("", d.Options[0].Value);
        Assert.Null(d.Options[0].Literal);
        Assert.Equal(LocalizationService.Languages.Select(l => l.Code), d.Options.Skip(1).Select(o => (string)o.Value));
        Assert.All(d.Options.Skip(1), o => Assert.False(string.IsNullOrEmpty(o.Literal)));   // native names, never translated
    }

    [Fact]
    public void WindowSize_Covers9To20PointsAsPercentages()
    {
        var d = Find("app.general.scale");
        Assert.Equal(Enumerable.Range(9, 12), d.Options.Select(o => (int)o.Value));
        Assert.Equal("100%", d.Options.Single(o => (int)o.Value == 12).Literal);
        Assert.Equal("75%", d.Options.First().Literal);
    }

    [Fact]
    public void StartWithWindows_IsExternalAndBindsNothing()
    {
        var d = Find("app.general.startWithWindows");
        Assert.True(d.External);
        Assert.Empty(d.Binds);
    }

    [Fact]
    public void Diagnostics_HasAllFiveLogSwitches() =>
        Assert.Equal(
            new[] { "EnableDebugLogging_Injection", "EnableDebugLogging_Cycling", "EnableDebugLogging_WindowHooks", "EnableDebugLogging_DWM", "EnableDebugLogging_Alerts" },
            SettingsRegistry.Page("app.diagnostics")!.Sections.Where(s => s.Id == "app.diagnostics.logs").SelectMany(s => s.Items).OfType<SettingItem>()   // the logs card; the playtime card (IDEAS P11) has its own switch
                .Select(i => i.Setting.Binds.Single()["AppSettings.".Length..]));

    [Fact]
    public void ProfileEditor_FollowsAndSwitchesTheActiveProfile() => Sta.Run(() =>
    {
        _t.Service.Settings.Profiles["Mining"] = new Profile();
        var editor = new ProfileEditor(_t.Ctx);
        var combo = editor.ProfileList;
        Assert.Equal("Default", combo.SelectedItem);
        combo.SelectedItem = "Mining";                       // picking a profile switches to it
        Assert.Equal("Mining", _t.Service.Settings.LastUsedProfile);
        _t.Service.SwitchProfile("Default");                 // switched elsewhere (hotkey, menu)…
        editor.Refresh();                                    // …the page refresh follows it
        Assert.Equal("Default", combo.SelectedItem);
    });

    [Fact]
    public void About_ShowsTheAssemblyVersion()
    {
        var info = SettingsRegistry.Page("app.about")!.Sections.SelectMany(s => s.Items).OfType<InfoItem>().Single();
        var args = info.Args!(_t.Ctx);
        Assert.Equal(typeof(AboutActions).Assembly.GetName().Version!.ToString(3), args.Single());
    }

    [Fact]
    public void UseOldWindow_IsOnTheAboutPage() =>
        Assert.Equal(new[] { "AppSettings.UseLegacySettingsWindow" },
            SettingsRegistry.Settings.Single(s => s.Id == "app.about.useOldWindow").Binds);

    /// <summary>IDEAS #57: Profiles &amp; backups says where the settings are and opens the folder.</summary>
    [Fact]
    public void Backups_ShowTheSettingsFolder()
    {
        var items = SettingsRegistry.Page("app.profiles")!.Sections.Single(s => s.Id == "app.profiles.backups").Items;
        var folder = items.OfType<InfoItem>().Single(i => i.Id == "app.profiles.folderText");
        using var settingsFolder = new TempDir();
        var before = AppPaths.ConfigDir;
        try
        {
            AppPaths.Use(settingsFolder.Path);                    // the settings folder, which is not the exe folder
            Assert.NotEqual(AppPaths.ExeDir, settingsFolder.Path);
            Assert.Equal(new object[] { settingsFolder.Path }, folder.Args!(_t.Ctx));
        }
        finally { AppPaths.Use(before); }
        Assert.Contains("app.profiles.openFolder", items.OfType<ActionRow>().Single().Actions.Select(a => a.Id));
    }

    /// <summary>IDEAS #55: Diagnostics counts the errors handled, says when the last session didn't close, and opens the
    /// error log. The two lines show only when they have something to say.</summary>
    [Fact]
    public void Diagnostics_ShowsErrorsAndAnUnexpectedEnd()
    {
        var section = SettingsRegistry.Page("app.diagnostics")!.Sections.First();
        Assert.Equal("app.diagnostics.errors", section.Id);
        var count = section.Items.OfType<InfoItem>().Single(i => i.Id == "app.diagnostics.errorCount");
        var unclean = section.Items.OfType<InfoItem>().Single(i => i.Id == "app.diagnostics.uncleanExit");
        int handled = ErrorLog.Shared.Count;
        ErrorLog.Shared.Record(new InvalidOperationException("an error MultiPreview handled"), "App", DateTime.Now);
        Assert.Equal(handled + 1, ErrorLog.Shared.Count);
        Assert.True(count.ShowIf!(_t.Service.Settings));          // with an error handled, the line shows…
        Assert.Equal(new object[] { handled + 1 }, count.Args!(_t.Ctx));   // …and says how many
        var before = RunMarker.PreviousUncleanStart;
        try
        {
            RunMarker.PreviousUncleanStart = null;
            Assert.False(unclean.ShowIf!(_t.Service.Settings));
            var started = new DateTime(2026, 10, 9, 14, 2, 0);
            RunMarker.PreviousUncleanStart = started;
            Assert.True(unclean.ShowIf!(_t.Service.Settings));
            Assert.Equal(started.ToString("g", System.Globalization.CultureInfo.CurrentCulture), unclean.Args!(_t.Ctx)[0]);
        }
        finally { RunMarker.PreviousUncleanStart = before; }
        Assert.Equal("app.diagnostics.openErrorLog", section.Items.OfType<ActionRow>().Single().Actions.Single().Id);
    }

    /// <summary>The old window backs up and exports the settings folder's file, not the old copy beside the exe (IDEAS #57).</summary>
    [Fact]
    public void OldWindow_BacksUpTheSettingsFolder()
    {
        var code = System.IO.File.ReadAllText(RepoPaths.File("Views", "SettingsWindow.Panels2.cs"));
        Assert.DoesNotContain("Path.Combine(appDir, \"EVE MultiPreview.json\")", code);
        Assert.DoesNotContain("Path.Combine(AppDomain.CurrentDomain.BaseDirectory, \"EVE MultiPreview.json\")", code);
        // Through SettingsHome.BackupsFolder, which refuses a Backups folder that is a link.
        Assert.Contains("var backupDir = SettingsHome.BackupsFolder(_svc.ConfigDirectory);", code);
        Assert.DoesNotContain("Directory.CreateDirectory(backupDir);", code);
        // The export copies the settings folder's file, with the Discord webhook written empty (IDEAS #2).
        Assert.Contains("SettingsBackup.CopyWithoutWebhook(_svc.SettingsPath, dlg.FileName);", code);
        Assert.DoesNotContain("File.Copy(_svc.SettingsPath, dlg.FileName, true);", code);
    }
}
