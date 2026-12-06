using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #58: the key, its card on Alerts › Sounds, the help, and the two lines of App that use it.</summary>
public class GroupSoundsCardTests
{
    private const string A = "Fixture Alpha", B = "Fixture Bravo Two";
    private static string AppCode => File.ReadAllText(RepoPaths.File("App.xaml.cs"));

    [Fact]
    public void TheKey_IsEmpty_HasACard_AndAnOlderFileLoadsItEmpty()
    {
        Assert.Equal("", new AppSettings().GroupAlertSounds);
        var card = SettingsRegistry.Items.OfType<EditorItem>().Single(item => item.Id == GroupSoundsEditor.ItemId);
        Assert.Equal(new[] { "AppSettings.GroupAlertSounds" }, card.Binds);
        Assert.Equal(AlertsPages.SoundsId, SettingsRegistry.PageOf(GroupSoundsEditor.ItemId)!.Id);
        Assert.Equal("groups", HelpTopics.ForSetting(GroupSoundsEditor.ItemId)!.Id);

        LegacyConfigGuard.ThrowIfPresent();
        using var dir = new TempDir();
        var path = dir.File("EVE MultiPreview.json");
        var older = Regex.Replace(SettingsService.Canonical(new AppSettings()), "\\s*\"GroupAlertSounds\": [^\\r\\n]*,", "");
        Assert.DoesNotContain("GroupAlertSounds", older);
        File.WriteAllText(path, older);
        var first = new SettingsService(path);
        first.Load();
        Assert.Equal("", first.Settings.GroupAlertSounds);
        first.Settings.GroupAlertSounds = GroupSoundChoices.Set("", "Miners", "*", @"C:\Sounds\ding.wav");
        first.Save();
        var second = new SettingsService(path);
        second.Load();
        Assert.Equal(@"C:\Sounds\ding.wav", GroupSoundChoices.Read(second.Settings.GroupAlertSounds)["Miners"]["*"]);
    }

    [Fact]
    public void App_PublishesThePicture_WhereItHandsOutTheSwitches_AndPlaysTheGroupsSound()
    {
        var code = AppCode;
        int apply = code.IndexOf("private void ApplyAlertSwitches()", StringComparison.Ordinal);
        int end = code.IndexOf("\n    }", apply, StringComparison.Ordinal);
        Assert.Contains("_groupSounds.Publish(", code[apply..end]);
        int play = code.IndexOf("private SoundResult PlayAlertSound(", StringComparison.Ordinal);
        Assert.Contains("_groupSounds.For(character, alertType)", code[play..code.IndexOf("\n    }", play, StringComparison.Ordinal)]);
    }

    [Fact]
    public void ARenameOrADelete_OnEveryGroupPath_TakesTheSoundsAlong() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var s = t.Service.Settings;
        s.ThumbnailGroups.Add(new ThumbnailGroup { Name = "Miners", Members = new() { A } });
        s.GroupAlertSounds = GroupSoundChoices.Set("", "Miners", "*", @"C:\Sounds\ding.wav");
        var before = GroupAlertChoices.GroupNames(s);
        s.ThumbnailGroups[0].Name = "Diggers";
        GroupAlertChoices.Follow(s, before, "Miners", "Diggers");          // the one helper every group path calls
        Assert.True(GroupSoundChoices.Read(s.GroupAlertSounds).ContainsKey("Diggers"));

        before = GroupAlertChoices.GroupNames(s);
        s.ThumbnailGroups.Clear();
        GroupAlertChoices.Follow(s, before);
        Assert.Empty(GroupSoundChoices.Read(s.GroupAlertSounds));

        // The Groups page's own delete (MergedGroups.Delete) forgets a group's sounds when no group goes by the name.
        s.ThumbnailGroups.Add(new ThumbnailGroup { Name = "Haulers", Members = new() { A } });
        s.GroupAlertSounds = GroupSoundChoices.Set("", "Haulers", "*", @"C:\Sounds\ding.wav");
        MergedGroups.Delete(s, MergedGroups.Build(s).Single(g => g.Name == "Haulers"), everywhere: true);
        Assert.Empty(GroupSoundChoices.Read(s.GroupAlertSounds));

        // Deleting a rule of the player's own (CustomRulesEditor.Delete) takes what every group chose for it, and saves.
        Assert.True(t.Ctx.CustomAlerts.Save(new[] { new CustomAlertRule { Id = "ab12cd34", Name = "Fixture rule", Enabled = true, Pattern = "cyno" } }));
        s.GroupAlertSounds = GroupSoundChoices.Set(GroupSoundChoices.Set("", "Scouts", "*", @"C:\Sounds\ding.wav"), "Scouts", "custom:ab12cd34", @"C:\Sounds\bell.wav");
        var rules = new CustomRulesEditor(t.Ctx) { ChannelNames = () => System.Array.Empty<string>(), RunListing = (list, done) => done(list()), PlaySound = (_, _) => false };
        t.Host.ConfirmAnswer = true;
        rules.Delete("ab12cd34");
        Assert.Equal(new[] { "*" }, GroupSoundChoices.Read(s.GroupAlertSounds)["Scouts"].Keys);
        Assert.True(t.Timer.Armed);
    });

    [Fact]
    public void ASoundOnAnotherComputer_IsNeverHandedOut_OrPicked() => Sta.Run(() =>
    {
        const string unc = @"\\host\share\x.wav";
        using var t = new TestSettings();
        var s = t.Service.Settings;
        s.ThumbnailGroups.Add(new ThumbnailGroup { Name = "Miners", Members = new() { A } });
        s.GroupAlertSounds = "{\"Miners\":{\"*\":\"" + unc.Replace("\\", "\\\\") + "\"}}";          // a settings file from elsewhere
        Assert.Empty(GroupSoundChoices.Read(s.GroupAlertSounds));
        var sounds = new GroupSounds();
        sounds.Publish(s);
        Assert.Null(sounds.For(A, "attack"));
        Assert.False(sounds.Any);

        s.GroupAlertSounds = "";
        var card = new GroupSoundsEditor(t.Ctx);
        t.Host.FileAnswer = unc;                                             // picked in the file dialog
        card.Change(GroupSoundChoices.EveryEvent);
        Assert.Equal("", s.GroupAlertSounds);
        Assert.Single(t.Host.Toasts);
    });

    /// <summary>Plan 27 final review F1: a name Windows keeps for a device is refused with its own reason, the file on
    /// another computer with the old one; the group's sounds stay as they were.</summary>
    [Fact]
    public void ADeviceNamedSound_IsRefusedWithItsReason_AndNotKept() => Sta.Run(() =>
    {
        var en = TestStrings.English();
        var before = LocalizationService.DetachedStrings;
        LocalizationService.DetachedStrings = key => en.TryGetValue(key, out var text) ? text : null;
        try
        {
            using var t = new TestSettings();
            var s = t.Service.Settings;
            s.ThumbnailGroups.Add(new ThumbnailGroup { Name = "Miners", Members = new() { A } });
            var card = new GroupSoundsEditor(t.Ctx);

            t.Host.FileAnswer = @"C:\Sounds\con.wav";
            card.Change(GroupSoundChoices.EveryEvent);
            Assert.Equal(new[] { en["L.S.Rules.SoundDeviceName"] }, t.Host.Toasts);
            Assert.Equal("", s.GroupAlertSounds);
            t.Host.Toasts.Clear();

            t.Host.FileAnswer = @"\\server\share\x.wav";
            card.Change(GroupSoundChoices.EveryEvent);
            Assert.Equal(new[] { en["L.S.Rules.SoundNotLocal"] }, t.Host.Toasts);
            Assert.Equal("", s.GroupAlertSounds);
            Assert.False(t.Timer.Armed);
        }
        finally { LocalizationService.DetachedStrings = before; }
    });

    [Fact]
    public void TheCard_PicksClearsAndNamesWhoElseDecides() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        t.Service.Settings.ThumbnailGroups.Add(new ThumbnailGroup { Name = "Miners", Members = new() { A, B } });
        t.Service.Settings.ThumbnailGroups.Add(new ThumbnailGroup { Name = "PvP", Members = new() { A } });
        var card = new GroupSoundsEditor(t.Ctx);
        Assert.Equal(new[] { "Miners", "PvP" }, card.Groups);
        Assert.Equal("Miners", card.Selected);
        Assert.Equal(GroupSoundChoices.EveryEvent, card.Keys[0]);
        Assert.Equal(AlertEvents.Listed.Select(e => e.Key), card.Keys.Skip(1).Take(AlertEvents.Listed.Count));

        t.Host.FileAnswer = @"C:\Sounds\ding.wav";
        card.Change(GroupSoundChoices.EveryEvent);
        Assert.Equal(@"C:\Sounds\ding.wav", GroupSoundChoices.Read(t.Service.Settings.GroupAlertSounds)["Miners"]["*"]);
        Assert.True(t.Timer.Armed);                                          // a save was asked for

        card.Select("PvP");
        Assert.Equal(new[] { A }, card.Members);
        Assert.Equal(new[] { (A, "Miners") }, card.Overlapping);             // Miners comes first and has a sound

        card.Select("Miners");
        card.Clear(GroupSoundChoices.EveryEvent);
        Assert.Empty(GroupSoundChoices.Read(t.Service.Settings.GroupAlertSounds));
        Assert.False(card.Play("attack"));                                   // nothing of the group's to play: says so
        Assert.Single(t.Host.Toasts);
    });

    [Fact]
    public void WithoutAGroup_TheCardSaysWhereToMakeOne() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var card = new GroupSoundsEditor(t.Ctx);
        Assert.True(card.SaysNoGroups);
        Assert.Empty(card.Groups);
    });

    /// <summary>IDEAS P88: the sound card's group list ends a long group name in an ellipsis too (the checks are the alert
    /// card's own).</summary>
    [Fact]
    public void TheGroupList_EndsALongNameInAnEllipsis_AndHasTheWholeNameAsItsTooltip() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        string name = "Fixture " + new string('W', 150);
        t.Service.Settings.ThumbnailGroups.Add(new ThumbnailGroup { Name = name, Members = new() { A, B } });
        t.Service.Settings.ThumbnailGroups.Add(new ThumbnailGroup { Name = "Miners", Members = new() { A } });
        using var h = new ShellHarness(t.Service, ShellHarness.English());
        h.Open(AlertsPages.SoundsId);
        var card = (GroupSoundsEditor)((EditorVM)h.Shell.Vm.Current!.Find(GroupSoundsEditor.ItemId)!).Element;
        Assert.Equal(name, card.Selected);
        GroupAlertsCardTests.ClipsALongName(card, name);
    });

    [Fact]
    public void TheCardsWords_AndTheHelp_AreInNineLanguages()
    {
        string[] keys =
        {
            "L.S.Sec.alerts.sounds.groups", "L.S.alerts.sounds.groups", "L.S.alerts.sounds.groups.Desc", "L.S.GroupSounds.Group",
            "L.S.GroupSounds.Every", "L.S.GroupSounds.UsesEvent", "L.S.GroupSounds.NoGroups", "L.S.GroupSounds.Members",
            "L.S.GroupSounds.Overlap", "L.Help.alerts.sounds.groups.Title", "L.Help.alerts.sounds.groups.Body",
        };
        foreach (var language in new[] { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" })
        {
            var strings = TestStrings.Load(language);
            foreach (var key in keys) Assert.False(string.IsNullOrWhiteSpace(strings[key]), language + ": " + key);
        }
        var file = File.ReadAllText(RepoPaths.File("Resources", "Strings.de.xaml"));
        Assert.Contains("x:Key=\"L.S.GroupSounds.Overlap\">", file);
        Assert.Matches("x:Key=\"L.S.GroupSounds.Overlap\">[^\\r\\n]*<!-- draft -->", file);
    }
}
