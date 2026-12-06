using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #27 and #28: the three numbers of the two events, their cards on Alerts › Events, and the help.</summary>
public class CombatSettingsTests
{
    [Fact]
    public void TheThreeNumbers_HaveTheirDefaults_TheirCards_AndAnOlderFileLoadsThem()
    {
        var s = new AppSettings();
        Assert.Equal((400, 10, 10), (s.DpsAlertThreshold, s.DpsAlertSeconds, s.RepsStoppedSeconds));
        Assert.Equal(CombatOptions.Default, CombatOptions.Of(s));
        Assert.Equal(CombatOptions.Default, CombatOptions.Of(null));
        Assert.Equal(new CombatOptions(1, 120, 3), CombatOptions.Of(new AppSettings { DpsAlertThreshold = -1, DpsAlertSeconds = 999, RepsStoppedSeconds = 0 }));

        foreach (var (id, bind, min, max) in new[]
                 {
                     ("alerts.events.dpsThreshold", "AppSettings.DpsAlertThreshold", CombatOptions.MinDps, CombatOptions.MaxDps),
                     ("alerts.events.dpsSeconds", "AppSettings.DpsAlertSeconds", CombatOptions.MinSeconds, CombatOptions.MaxSeconds),
                     ("alerts.events.repsSeconds", "AppSettings.RepsStoppedSeconds", CombatOptions.MinRepsSeconds, CombatOptions.MaxRepsSeconds),
                 })
        {
            var card = SettingsRegistry.Settings.Single(d => d.Id == id);
            Assert.Equal((SettingKind.Number, bind), (card.Kind, card.Binds.Single()));
            Assert.Equal(((double)min, (double)max), ((double)card.Min!, (double)card.Max!));
            Assert.Equal(AlertsPages.EventsId, SettingsRegistry.PageOf(id)!.Id);
            Assert.Equal("combatWatch", HelpTopics.ForSetting(id)!.Id);
        }
        Assert.Equal("combatWatch", HelpTopics.ForSetting("alerts.events.combatNote")!.Id);

        LegacyConfigGuard.ThrowIfPresent();
        using var dir = new TempDir();
        var path = dir.File("EVE MultiPreview.json");
        var older = Regex.Replace(SettingsService.Canonical(new AppSettings()), "\\s*\"(?:DpsAlertThreshold|DpsAlertSeconds|RepsStoppedSeconds)\": [^\\r\\n]*,", "");
        Assert.DoesNotContain("DpsAlert", older);
        File.WriteAllText(path, older);
        var first = new SettingsService(path);
        first.Load();
        Assert.Equal((400, 10, 10), (first.Settings.DpsAlertThreshold, first.Settings.DpsAlertSeconds, first.Settings.RepsStoppedSeconds));
        first.Settings.DpsAlertThreshold = 750;
        first.Save();
        var second = new SettingsService(path);
        second.Load();
        Assert.Equal(750, second.Settings.DpsAlertThreshold);
    }

    [Fact]
    public void TheWords_AndTheHelp_AreInNineLanguages()
    {
        string[] keys =
        {
            "L.S.alerts.events.dpsThreshold", "L.S.alerts.events.dpsThreshold.Desc", "L.S.alerts.events.dpsSeconds",
            "L.S.alerts.events.dpsSeconds.Desc", "L.S.alerts.events.repsSeconds", "L.S.alerts.events.repsSeconds.Desc",
            "L.S.alerts.events.combatNote", "L.S.Unit.Dps", "L.Help.alerts.events.combatWatch.Title", "L.Help.alerts.events.combatWatch.Body",
        };
        foreach (var language in new[] { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" })
        {
            var strings = TestStrings.Load(language);
            foreach (var key in keys) Assert.False(string.IsNullOrWhiteSpace(strings[key]), language + ": " + key);
        }
    }
}
