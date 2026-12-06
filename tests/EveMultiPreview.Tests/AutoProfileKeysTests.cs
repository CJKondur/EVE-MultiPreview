using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #11: the switch (off) and each profile's characters (none), their cards on App settings › Profiles &amp;
/// backups, and what copying, forgetting and the bug report do with the characters.</summary>
public class AutoProfileKeysTests
{
    private const string A = "Fixture Alpha", B = "Fixture Bravo";

    [Fact]
    public void TheKeys_HaveTheirDefaults_TheirCards_AndAnOlderFileLoadsThem()
    {
        var s = new AppSettings();
        Assert.Equal((false, ""), (s.AutoSelectProfile, s.Profiles["Default"].AutoSelectCharacters));
        var toggle = SettingsRegistry.Settings.Single(d => d.Id == "app.profiles.autoSelect");
        Assert.Equal((SettingKind.Toggle, "AppSettings.AutoSelectProfile"), (toggle.Kind, toggle.Binds.Single()));
        var editor = SettingsRegistry.Items.OfType<EditorItem>().Single(e => e.Id == AutoProfileEditor.ItemId);
        Assert.Equal(new[] { "Profile.AutoSelectCharacters" }, editor.Binds);
        Assert.False(editor.ShowIf!(new AppSettings()));
        Assert.True(editor.ShowIf!(new AppSettings { AutoSelectProfile = true }));
        foreach (var id in new[] { "app.profiles.autoSelect", AutoProfileEditor.ItemId })
        {
            Assert.Equal("app.profiles", SettingsRegistry.PageOf(id)!.Id);
            var topic = HelpTopics.ForSetting(id)!;
            Assert.Equal(("app.profiles", "auto"), (topic.PageId, topic.Id));
        }
        Assert.True(AutoProfile.IsOn(new AppSettings { AutoSelectProfile = true }));
        Assert.False(AutoProfile.IsOn(s) || AutoProfile.IsOn(null));
        NewKeys.OlderFileLoads("AutoSelectProfile", x => x.AutoSelectProfile, false, x => x.AutoSelectProfile = true, true);
        NewKeys.OlderFileLoads("AutoSelectCharacters", x => x.Profiles["Default"].AutoSelectCharacters, "",
            x => x.Profiles["Default"].AutoSelectCharacters = A + "," + B, A + "," + B);
    }

    [Fact]
    public void TheCandidates_AreTheProfilesThatNameCharacters()
    {
        var s = new AppSettings();
        s.Profiles["Mining"] = new Profile { AutoSelectCharacters = A + ", " + B };
        s.Profiles["PvP"] = new Profile();
        var candidates = AutoProfile.Candidates(s);
        Assert.Equal(new[] { "Mining" }, candidates.Select(c => c.Profile));
        Assert.Equal(new[] { A, B }, candidates[0].Characters);
    }

    [Fact]
    public void TheCard_AddsAndRemovesTheCurrentProfilesCharacters_Only() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var s = t.Service.Settings;
        s.Profiles["PvP"] = new Profile { AutoSelectCharacters = B };
        var editor = new AutoProfileEditor(t.Ctx);
        Assert.Empty(editor.Names);
        Assert.False(t.Timer.Armed);                                                       // building it writes nothing
        t.Host.CharacterAnswer = A;
        editor.Add();
        t.Host.CharacterAnswer = "fixture alpha";
        editor.Add();                                                                      // already there, any case
        t.Host.CharacterAnswer = "Fixture One, Fixture Two";
        editor.Add();
        Assert.Equal(new[] { SettingsContext.Str("L.S.AutoProfile.BadName") }, t.Host.Toasts);
        Assert.Equal(new[] { A }, editor.Names);
        Assert.Equal(A, s.Profiles["Default"].AutoSelectCharacters);
        Assert.Equal(B, s.Profiles["PvP"].AutoSelectCharacters);                            // another profile is not touched
        editor.Remove("FIXTURE ALPHA");
        Assert.Empty(editor.Names);
        Assert.Equal("", s.Profiles["Default"].AutoSelectCharacters);
        t.Timer.Elapse();
        Assert.Equal(new[] { "save", "applied" }, t.Calls);
    });

    /// <summary>Review Focus 5: two profiles with the same characters would tie for ever.</summary>
    [Fact]
    public void ACopy_KeepsTheTargetsCharacters()
    {
        var s = new AppSettings();
        var src = s.Profiles["Default"];
        src.AutoSelectCharacters = A;
        src.ThumbnailOpacity = 200;
        var dst = new Profile { AutoSelectCharacters = B };
        s.Profiles["PvP"] = dst;
        ProfileCopy.CopyFull(s, src, dst);
        Assert.Equal((200, B), (dst.ThumbnailOpacity, dst.AutoSelectCharacters));
        Assert.Same(dst, s.Profiles["PvP"]);
    }

    /// <summary>Review Focus 5.</summary>
    [Fact]
    public void ForgetThisCharacter_TakesItOutOfEveryProfile_AndTheBugReportMasksIt()
    {
        var s = new AppSettings();
        s.Profiles["Default"].AutoSelectCharacters = A + "," + B;
        s.Profiles["PvP"] = new Profile { AutoSelectCharacters = "fixture alpha" };
        Assert.Contains(A, BugReportSources.Characters(s, Array.Empty<string>()));
        CharacterForget.Purge(s, A);
        Assert.Equal((B, ""), (s.Profiles["Default"].AutoSelectCharacters, s.Profiles["PvP"].AutoSelectCharacters));
    }

    [Fact]
    public void TheWordsAndTheHelp_AreInNineLanguages() => NewKeys.InNineLanguages(
        "L.S.Sec.app.profiles.auto", "L.S.app.profiles.autoSelect", "L.S.app.profiles.autoSelect.Desc",
        "L.S.app.profiles.autoCharacters", "L.S.app.profiles.autoCharacters.Desc", "L.S.AutoProfile.Add",
        "L.S.AutoProfile.AddRunning", "L.S.AutoProfile.None", "L.S.AutoProfile.PickTitle", "L.S.AutoProfile.BadName",
        "L.Help.app.profiles.auto.Title", "L.Help.app.profiles.auto.Body");
}
