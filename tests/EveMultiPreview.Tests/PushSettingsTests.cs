using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #2: the four settings of push, their cards on Alerts › Alert hub, and the help.</summary>
public class PushSettingsTests
{
    [Fact]
    public void TheFourSettings_AreOffCriticalAwayAndEmpty_HaveCards_AndAnOlderFileLoadsThem()
    {
        var s = new AppSettings();
        Assert.Equal((false, 0, true, ""), (s.PushAlerts, s.PushAlertsFrom, s.PushOnlyWhenAway, s.PushDiscordWebhook));
        var on = SettingsRegistry.Settings.Single(d => d.Id == "alerts.hub.push");
        Assert.Equal((SettingKind.Toggle, "AppSettings.PushAlerts"), (on.Kind, on.Binds.Single()));
        var from = SettingsRegistry.Settings.Single(d => d.Id == "alerts.hub.pushFrom");
        Assert.Equal((SettingKind.Choice, "AppSettings.PushAlertsFrom"), (from.Kind, from.Binds.Single()));
        var away = SettingsRegistry.Settings.Single(d => d.Id == "alerts.hub.pushAway");
        Assert.Equal((SettingKind.Toggle, "AppSettings.PushOnlyWhenAway"), (away.Kind, away.Binds.Single()));
        foreach (var id in new[] { on.Id, from.Id, away.Id })
        {
            Assert.Equal(AlertsPages.HubId, SettingsRegistry.PageOf(id)!.Id);
            Assert.Equal("push", HelpTopics.ForSetting(id)!.Id);
        }
        Assert.False(from.ShowIf!(new AppSettings()));
        Assert.True(away.ShowIf!(new AppSettings { PushAlerts = true }));

        LegacyConfigGuard.ThrowIfPresent();
        using var dir = new TempDir();
        var path = dir.File("EVE MultiPreview.json");
        var older = Regex.Replace(SettingsService.Canonical(new AppSettings()), "\\s*\"Push(?:Alerts|AlertsFrom|Mention|OnlyWhenAway|DiscordWebhook)\": [^\\r\\n]*,", "");
        Assert.DoesNotContain("\"Push", older);
        File.WriteAllText(path, older);
        var first = new SettingsService(path);
        first.Load();
        Assert.Equal((false, 0, true, ""), (first.Settings.PushAlerts, first.Settings.PushAlertsFrom, first.Settings.PushOnlyWhenAway, first.Settings.PushDiscordWebhook));
        first.Settings.PushAlerts = true;
        first.Settings.PushDiscordWebhook = "dpapi1:AAAA";
        first.Save();
        Assert.Single(Regex.Matches(File.ReadAllText(path), "\"PushDiscordWebhook\": \"dpapi1:AAAA\","));        // one line
        var second = new SettingsService(path);
        second.Load();
        Assert.Equal((true, "dpapi1:AAAA"), (second.Settings.PushAlerts, second.Settings.PushDiscordWebhook));
    }

    /// <summary>IDEAS #2 (batch 30): the mention is one global number, none (0) unless the owner chose @here or @everyone.</summary>
    [Fact]
    public void TheMention_IsOffByDefault_HasACardUnderPush_AndAnOlderFileLoadsIt()
    {
        Assert.Equal(0, new AppSettings().PushMention);
        var card = SettingsRegistry.Settings.Single(d => d.Id == "alerts.hub.pushMention");
        Assert.Equal((SettingKind.Choice, "AppSettings.PushMention"), (card.Kind, card.Binds.Single()));
        Assert.Equal(AlertsPages.HubId, SettingsRegistry.PageOf(card.Id)!.Id);
        Assert.Equal("push", HelpTopics.ForSetting(card.Id)!.Id);
        Assert.False(card.ShowIf!(new AppSettings()));
        Assert.True(card.ShowIf!(new AppSettings { PushAlerts = true }));
        Assert.Equal(new[] { 0, 1, 2 }, card.Options!.Select(o => Convert.ToInt32(o.Value)).ToArray());

        // The card shows the choice that is used: a stored number outside 0 to 2 is no mention.
        Assert.Equal(0, Convert.ToInt32(card.Get(new AppSettings { PushMention = 7 })));
        Assert.Equal(0, Convert.ToInt32(card.Get(new AppSettings { PushMention = -2 })));
        Assert.Equal(2, Convert.ToInt32(card.Get(new AppSettings { PushMention = 2 })));

        LegacyConfigGuard.ThrowIfPresent();
        using var dir = new TempDir();
        var path = dir.File("EVE MultiPreview.json");
        var older = Regex.Replace(SettingsService.Canonical(new AppSettings()), "\\s*\"PushMention\": [^\\r\\n]*,", "");
        Assert.DoesNotContain("\"PushMention\"", older);
        File.WriteAllText(path, older);
        var first = new SettingsService(path);
        first.Load();
        Assert.Equal(0, first.Settings.PushMention);
        first.Settings.PushMention = 2;
        first.Save();
        Assert.Single(Regex.Matches(File.ReadAllText(path), "\"PushMention\": 2,"));        // one line
        var second = new SettingsService(path);
        second.Load();
        Assert.Equal(2, second.Settings.PushMention);
    }

    /// <summary>Controller ruling R13 (spec IDEAS #2: "keep it out of the plain settings JSON and exports"): an export
    /// writes the webhook empty, and neither the live settings nor the settings file lose it.</summary>
    [Fact]
    public void AnExport_HoldsNoWebhook()
    {
        LegacyConfigGuard.ThrowIfPresent();
        using var dir = new TempDir();
        var path = dir.File("EVE MultiPreview.json");
        var svc = new SettingsService(path);
        svc.Load();
        svc.Settings.PushAlerts = true;
        svc.Settings.PushDiscordWebhook = "dpapi1:AAAA";
        var exported = dir.File("export.json");
        SettingsBackup.Export(svc, exported);

        var text = File.ReadAllText(exported);
        Assert.DoesNotContain("dpapi1:AAAA", text);
        Assert.Single(Regex.Matches(text, "\"PushDiscordWebhook\": \"\","));
        Assert.Equal("", SettingsBackup.Read(exported).PushDiscordWebhook);
        Assert.True(SettingsBackup.Read(exported).PushAlerts);
        Assert.Equal("dpapi1:AAAA", svc.Settings.PushDiscordWebhook);
        Assert.Contains("dpapi1:AAAA", File.ReadAllText(path));
        // Every other byte as the file holds it (a BOM included).
        Assert.Equal(System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(path)).Replace("dpapi1:AAAA", ""),
            System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(exported)));
    }

    [Fact]
    public void TheWords_AndTheHelp_AreInNineLanguages()
    {
        string[] keys =
        {
            "L.S.Sec.alerts.hub.push", "L.S.alerts.hub.push", "L.S.alerts.hub.push.Desc", "L.S.alerts.hub.pushFrom",
            "L.S.alerts.hub.pushFrom.Desc", "L.S.alerts.hub.pushAway", "L.S.alerts.hub.pushAway.Desc",
            "L.Help.alerts.hub.push.Title", "L.Help.alerts.hub.push.Body", "L.Push.Test", "L.Push.More",
            "L.S.alerts.hub.pushMention", "L.S.alerts.hub.pushMention.Desc",
            "L.S.Opt.PushMentionNone", "L.S.Opt.PushMentionHere", "L.S.Opt.PushMentionEveryone",
        };
        foreach (var language in new[] { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" })
        {
            var strings = TestStrings.Load(language);
            foreach (var key in keys) Assert.False(string.IsNullOrWhiteSpace(strings[key]), language + ": " + key);
            // The help names the mention card by its own title in that language, and tells that the test message is quiet.
            Assert.Contains("**" + strings["L.S.alerts.hub.pushMention"] + "**", strings["L.Help.alerts.hub.push.Body"]);
            Assert.Contains("@here", strings["L.Help.alerts.hub.push.Body"]);
            Assert.Contains("@everyone", strings["L.Help.alerts.hub.push.Body"]);
        }
        Assert.Contains("{0}", TestStrings.English()["L.Push.More"]);
    }
}
