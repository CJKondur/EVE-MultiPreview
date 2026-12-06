using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #31, the second half: a group's choices are stored in one settings key, stay with their group on
/// the Groups page, are made on a card under the event table, and reach the gate, the log monitor, the repeats and
/// "Left behind" through App.</summary>
public class GroupAlertsTests
{
    private const string A = "Fixture Alpha", B = "Fixture Bravo Two", C = "Fixture Charlie";

    private static void Colour(AppSettings s, string name, params string[] members) =>
        s.ThumbnailGroups.Add(new ThumbnailGroup { Name = name, Color = "#00FF00", Members = members.ToList() });

    private static void Keys(AppSettings s, string name, params string[] members) =>
        s.HotkeyGroups[name] = new HotkeyGroup { Characters = members.ToList() };

    // ── the setting ──────────────────────────────────────────────────────────

    [Fact]
    public void TheChoices_AreOneSettingsKey_EmptyAtFirst_WithACard_AndAnOlderFileLoadsItEmpty()
    {
        Assert.Equal("", new AppSettings().GroupAlertProfiles);
        var card = SettingsRegistry.Items.OfType<EditorItem>().Single(e => e.Id == GroupAlertsEditor.ItemId);
        Assert.Equal("AppSettings.GroupAlertProfiles", card.Binds.Single());
        Assert.Equal(AlertsPages.EventsId, SettingsRegistry.PageOf(GroupAlertsEditor.ItemId)!.Id);
        Assert.Equal("groups", HelpTopics.ForSetting(GroupAlertsEditor.ItemId)!.Id);

        LegacyConfigGuard.ThrowIfPresent();
        using var dir = new TempDir();
        var path = dir.File("EVE MultiPreview.json");
        var older = Regex.Replace(SettingsService.Canonical(new AppSettings()), "\\s*\"GroupAlertProfiles\": [^\\r\\n]*,", "");
        Assert.DoesNotContain("GroupAlertProfiles", older);
        File.WriteAllText(path, older);
        var first = new SettingsService(path);
        first.Load();
        Assert.Equal("", first.Settings.GroupAlertProfiles);
        Assert.False(new AlertProfiles().Any);
        Colour(first.Settings, "Miners \"A\"", A);
        first.Settings.GroupAlertProfiles = GroupAlertChoices.Set("", "Miners \"A\"", "attack", false);
        first.Save();

        // One line in the file, as every new key is; and it comes back as it went.
        var saved = File.ReadAllLines(path).Where(l => l.Contains("\"GroupAlertProfiles\"")).ToList();
        Assert.Single(saved);
        var second = new SettingsService(path);
        second.Load();
        var profiles = new AlertProfiles();
        profiles.Publish(second.Settings);
        Assert.False(profiles.IsOn(A, "attack"));
        Assert.True(profiles.IsOn(B, "attack"));
        Assert.NotNull(AlertProfiles.MonitorSet(second.Settings));
        Assert.Null(AlertProfiles.MonitorSet(new AppSettings()));
    }

    // ── the Groups page keeps the choices with their group ───────────────────

    [Fact]
    public void RenamingAGroup_TakesItsChoicesAlong_AndDeletingItRemovesThem() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var s = t.Service.Settings;
        Colour(s, "Miners", A);
        Keys(s, "Miners", A);
        Keys(s, "Fleet", B);
        s.GroupAlertProfiles = GroupAlertChoices.Set(GroupAlertChoices.Set("", "Miners", "attack", false), "Fleet", "decloak", false);

        var miners = MergedGroups.Build(s).Single(g => g.Name == "Miners");
        Assert.True(MergedGroups.Rename(s, miners, "Ore"));
        Assert.Equal(new[] { "Fleet", "Ore" }, GroupAlertChoices.Read(s.GroupAlertProfiles).Keys.OrderBy(k => k, StringComparer.Ordinal));
        Assert.False(MergedGroups.Rename(s, miners, "Fleet"));                       // a name that is taken: nothing moves
        Assert.True(GroupAlertChoices.Read(s.GroupAlertProfiles).ContainsKey("Ore"));

        // Only this profile's keys go: the colour group is still there under that name, and so are its choices.
        MergedGroups.Delete(s, miners, everywhere: false);
        Assert.True(GroupAlertChoices.Read(s.GroupAlertProfiles).ContainsKey("Ore"));
        MergedGroups.Delete(s, MergedGroups.Build(s).Single(g => g.Name == "Ore"), everywhere: true);
        Assert.False(GroupAlertChoices.Read(s.GroupAlertProfiles).ContainsKey("Ore"));
        Assert.True(GroupAlertChoices.Read(s.GroupAlertProfiles).ContainsKey("Fleet"));
    });

    /// <summary>RE1-m4. Two colour groups can go by one name (the old settings window allows it); they share one
    /// set of choices. The new window's rename moved the choices to the new name outright: the twin that still went
    /// by the old name lost them, an "on" as an "off". It goes through the helper now (the names in use before, then
    /// Follow): a group still goes by the old name, so both have the choices, and the rename changes nobody's alerts.</summary>
    [Fact]
    public void RenamingOneOfTwoColourGroupsThatShareAName_LeavesTheOthersChoicesWhereTheyAre()
    {
        var s = new AppSettings();
        Colour(s, "Twins", A);
        Colour(s, "Twins", B);
        Colour(s, "Solo", C);
        s.EnabledAlertTypes["mine_cargo_full"] = false;                              // off for everyone; the twins switched it on
        s.GroupAlertProfiles = Text(("Twins", "attack", false), ("Twins", "mine_cargo_full", true), ("Solo", "decloak", false), ("Left over", "attack", false));
        var twins = new Dictionary<string, bool> { ["attack"] = false, ["mine_cargo_full"] = true };

        var first = MergedGroups.Build(s).First(g => g.Name == "Twins");
        Assert.True(MergedGroups.Rename(s, first, "Ore"));
        Assert.Equal(new[] { "Ore", "Twins", "Solo" }, MergedGroups.Build(s).Select(g => g.Name));
        var chosen = GroupAlertChoices.Read(s.GroupAlertProfiles);
        Assert.Equal(new[] { "Ore", "Solo", "Twins" }, chosen.Keys.OrderBy(k => k, StringComparer.Ordinal));   // what no group has is forgotten, as on every path
        Assert.Equal(twins, chosen["Ore"]);
        Assert.Equal(twins, chosen["Twins"]);                                        // the twin kept its choices
        Assert.False(IsOn(s, B, "attack"));                                          // so nobody's alerts changed: Bravo, still a twin …
        Assert.True(IsOn(s, B, "mine_cargo_full"));
        Assert.False(IsOn(s, A, "attack"));                                          // … and Alpha, under the new name
        Assert.True(IsOn(s, A, "mine_cargo_full"));

        // A group that is alone under its name: the choices move, and nothing stays behind (as before).
        Assert.True(MergedGroups.Rename(s, MergedGroups.Build(s).Single(g => g.Name == "Solo"), "Single"));
        Assert.Equal(new[] { "Ore", "Single", "Twins" }, Chosen(s));
        Assert.False(IsOn(s, C, "decloak"));
        // A name that is taken, and the name it has: nothing moves.
        Assert.False(MergedGroups.Rename(s, MergedGroups.Build(s).Single(g => g.Name == "Single"), "Ore"));
        Assert.True(MergedGroups.Rename(s, MergedGroups.Build(s).Single(g => g.Name == "Single"), " Single "));
        Assert.Equal(new[] { "Ore", "Single", "Twins" }, Chosen(s));
    }

    // ── groups and profiles come and go (T8-I6): the choices stay with their group, and what a group that is gone
    //    left behind never comes back to life under a new group of its name. One test per path. ──────────────────

    private static string Text(params (string Group, string Event, bool On)[] choices)
    {
        string text = "";
        foreach (var (group, evt, on) in choices) text = GroupAlertChoices.Set(text, group, evt, on);
        return text;
    }

    private static string[] Chosen(AppSettings s) => GroupAlertChoices.Read(s.GroupAlertProfiles).Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();

    private static bool IsOn(AppSettings s, string who, string evt)
    {
        var profiles = new AlertProfiles();
        profiles.Publish(s);
        return profiles.IsOn(who, evt);
    }

    /// <summary>The new window's "New group" (MergedGroups.New): a group that comes into being under a name that is
    /// free in every profile starts with no choices, whatever an earlier group left under that name.</summary>
    [Fact]
    public void ANewGroup_StartsWithNoChoices_WhateverWasLeftUnderItsName()
    {
        var s = new AppSettings();
        Colour(s, "Fleet", C);
        s.GroupAlertProfiles = Text(("Scouts", "attack", false), ("Fleet", "decloak", false));   // "Scouts" is nobody's: a left-over
        var scouts = MergedGroups.New(s, "Scouts")!;
        MergedGroups.AddMember(scouts, B);
        Assert.Equal(new[] { "Fleet" }, Chosen(s));
        Assert.True(IsOn(s, B, "attack"));
        Assert.False(IsOn(s, C, "decloak"));                                         // a group that is there keeps its choices
        Assert.Null(MergedGroups.New(s, "Fleet"));                                   // a name that is taken: nothing is made, nothing forgotten
        Assert.Equal(new[] { "Fleet" }, Chosen(s));
    }

    /// <summary>SettingsService.DeleteProfile, and the review's story: the profile Roam holds the key group Scouts,
    /// with "Under attack" off. Roam is deleted, and later a new group is named Scouts. It starts with no choices.</summary>
    [Fact]
    public void DeletingAProfile_ForgetsTheChoicesOfTheGroupsOnlyItHad()
    {
        using var t = new TestSettings();
        var s = t.Service.Settings;
        Colour(s, "Miners", A);                                                      // every profile's
        Keys(s, "Fleet", C);                                                         // this profile's, and Roam's too
        s.Profiles["Roam"] = new Profile { HotkeyGroups = { ["Scouts"] = new HotkeyGroup { Characters = { B } }, ["Fleet"] = new HotkeyGroup { Characters = { B } } } };
        s.GroupAlertProfiles = Text(("Scouts", "attack", false), ("Fleet", "decloak", false), ("Miners", "regroup", false));

        Assert.True(t.Service.DeleteProfile("Roam"));
        Assert.Equal(new[] { "Fleet", "Miners" }, Chosen(s));
        var again = new SettingsService(t.Service.SettingsPath);                     // what the file holds is what the next start reads
        again.Load();
        Assert.Equal(new[] { "Fleet", "Miners" }, Chosen(again.Settings));

        var scouts = MergedGroups.New(s, "Scouts")!;
        MergedGroups.AddMember(scouts, B);
        Assert.True(IsOn(s, B, "attack"));
        Assert.False(t.Service.DeleteProfile("Default"));                            // the last profile stays, and so do the choices
        Assert.False(t.Service.DeleteProfile("No such profile"));
        Assert.Equal(new[] { "Fleet", "Miners" }, Chosen(s));
    }

    /// <summary>SettingsService.CreateProfile (the old window's button): the new profile is the one in use and has
    /// no groups. The groups of the other profiles keep their choices; what no group has in any profile is forgotten.</summary>
    [Fact]
    public void CreatingAProfile_KeepsTheChoicesOfEveryProfilesGroups_AndForgetsWhatNoGroupHas()
    {
        using var t = new TestSettings();
        var s = t.Service.Settings;
        Keys(s, "Fleet", C);                                                         // a key group of the profile "Default"
        Colour(s, "Miners", A);
        s.GroupAlertProfiles = Text(("Fleet", "decloak", false), ("Miners", "attack", false), ("Nobody's", "attack", false));
        t.Service.CreateProfile("Second");
        Assert.Equal("Second", s.LastUsedProfile);
        Assert.Empty(s.HotkeyGroups);
        Assert.Equal(new[] { "Fleet", "Miners" }, Chosen(s));
        var again = new SettingsService(t.Service.SettingsPath);
        again.Load();
        Assert.Equal(new[] { "Fleet", "Miners" }, Chosen(again.Settings));
        t.Service.SwitchProfile("Default");
        Assert.False(IsOn(s, C, "decloak"));                                         // Fleet's choice is there when its profile is back
    }

    /// <summary>ProfileCopy.CopyFull: a whole profile copied over another takes that profile's key groups away. Their
    /// choices go with them, unless another profile has a group of that name. A copy of positions only changes none.</summary>
    [Fact]
    public void CopyingAWholeProfileOverAnother_ForgetsTheChoicesOfTheGroupsThatGoWithIt()
    {
        using var t = new TestSettings();
        var s = t.Service.Settings;
        Keys(s, "Fleet", C);
        s.Profiles["Roam"] = new Profile { HotkeyGroups = { ["Scouts"] = new HotkeyGroup { Characters = { B } }, ["Haulers"] = new HotkeyGroup { Characters = { B } } } };
        s.Profiles["Third"] = new Profile { HotkeyGroups = { ["Haulers"] = new HotkeyGroup { Characters = { A } } } };
        s.GroupAlertProfiles = Text(("Scouts", "attack", false), ("Fleet", "decloak", false), ("Haulers", "regroup", false));

        Assert.Equal(1, ProfileActions.CopyLayout(t.Ctx, "Default", "Roam", full: false));       // positions only: no group goes
        Assert.Equal(new[] { "Fleet", "Haulers", "Scouts" }, Chosen(s));
        Assert.Equal(1, ProfileActions.CopyLayout(t.Ctx, "Default", "Roam", full: true));
        Assert.Equal(new[] { "Fleet" }, s.Profiles["Roam"].HotkeyGroups.Keys);
        Assert.Equal(new[] { "Fleet", "Haulers" }, Chosen(s));                       // Haulers is still Third's

        // The old window's Copy Profile goes the same way; and a copy without settings is still a copy.
        Assert.Contains("private void CopyProfileFull(Profile src, Profile dst) => ProfileCopy.CopyFull(S, src, dst);",
            File.ReadAllText(RepoPaths.File("Views", "SettingsWindow.Panels2.cs")));
        var target = new Profile();
        ProfileCopy.CopyFull(null!, s.Profiles["Third"], target);
        Assert.Equal(new[] { "Haulers" }, target.HotkeyGroups.Keys);
    }

    private static HashSet<string> Names(params string[] names) => new(names, StringComparer.Ordinal);

    private static IReadOnlyDictionary<string, IReadOnlyDictionary<string, bool>> Followed(string text, HashSet<string> before, HashSet<string> now, string? from = null, string? to = null) =>
        GroupAlertChoices.Read(GroupAlertChoices.Follow(text, before, now, from, to));

    /// <summary>The helper every path calls, on the text: a group that is made, and groups that go.</summary>
    [Fact]
    public void Follow_ANewGroupStartsWithNoChoices_AndWhatNoGroupHasIsForgotten()
    {
        var text = Text(("Scouts", "attack", false), ("Miners", "regroup", false), ("Gone", "decloak", true));

        // Made under a name that was free: what was left under it is dropped (and so is what no group has at all).
        Assert.Equal(new[] { "Miners" }, Followed(text, Names("Miners"), Names("Miners", "Scouts")).Keys);
        // "Made" under a name a group of another profile has already: it is that group, and its choices stay.
        Assert.Equal(new[] { "Miners", "Scouts" }, Followed(text, Names("Miners", "Scouts"), Names("Miners", "Scouts")).Keys.OrderBy(k => k, StringComparer.Ordinal));
        // Deleted, and no group of any profile goes by the name now.
        Assert.Equal(new[] { "Gone", "Miners" }, Followed(text, Names("Gone", "Miners", "Scouts"), Names("Gone", "Miners")).Keys.OrderBy(k => k, StringComparer.Ordinal));
        Assert.True(Followed(text, Names("Gone", "Miners", "Scouts"), Names("Gone", "Miners"))["Gone"]["decloak"]);
        // Deleted here, but another profile still has a group of that name: nothing is forgotten, and the text is the same text.
        Assert.Equal(text, GroupAlertChoices.Follow(text, Names("Gone", "Miners", "Scouts"), Names("Gone", "Miners", "Scouts")));
        // Every group is gone.
        Assert.Equal("", GroupAlertChoices.Follow(text, Names("Gone", "Miners", "Scouts"), Names()));
        // A text that is not the choices text is left as it is, and nothing is thrown for nothing.
        Assert.Equal("not json", GroupAlertChoices.Follow("not json", Names("Miners"), Names()));
        Assert.Equal("", GroupAlertChoices.Follow(null, Names(), Names()));
        Assert.Equal(text, GroupAlertChoices.Follow(text, null!, null!));
        GroupAlertChoices.Follow(null!, Names());
        Assert.Empty(GroupAlertChoices.GroupNames(null!));
    }

    /// <summary>The helper on the text: a rename. The choices move, an "on" as an "off" (the old window's rename lost
    /// them), and the new name never inherits. The old window can also rename a colour group while keys of the same
    /// name stay behind: both groups have the choices then, and the rename changes nobody's alerts.</summary>
    [Fact]
    public void Follow_ARenamedGroupTakesItsChoicesAlong_AndNeverInherits()
    {
        var text = Text(("Haulers", "decloak", true), ("Haulers", "attack", false), ("Miners", "regroup", false), ("Freight", "attack", true));   // "Freight": a left-over
        var haulers = new Dictionary<string, bool> { ["attack"] = false, ["decloak"] = true };

        // The new name was free: the choices move, and what was left under the new name is dropped.
        var moved = Followed(text, Names("Haulers", "Miners"), Names("Freight", "Miners"), "Haulers", "Freight");
        Assert.Equal(new[] { "Freight", "Miners" }, moved.Keys.OrderBy(k => k, StringComparer.Ordinal));
        Assert.Equal(haulers, moved["Freight"]);
        // A group without choices takes the name: it has none afterwards either.
        var none = Followed(text, Names("Empty", "Haulers", "Miners"), Names("Freight", "Haulers", "Miners"), "Empty", "Freight");
        Assert.Equal(new[] { "Haulers", "Miners" }, none.Keys.OrderBy(k => k, StringComparer.Ordinal));
        // A group still goes by the old name (its keys stayed where they were): both have the choices now.
        var both = Followed(text, Names("Haulers", "Miners"), Names("Freight", "Haulers", "Miners"), "Haulers", "Freight");
        Assert.Equal(new[] { "Freight", "Haulers", "Miners" }, both.Keys.OrderBy(k => k, StringComparer.Ordinal));
        Assert.Equal(haulers, both["Freight"]);
        Assert.Equal(haulers, both["Haulers"]);
        // A name that can hold no choices takes none, and none stays behind.
        string tooLong = new string('n', GroupAlertChoices.MaxName + 1);
        Assert.Equal(new[] { "Miners" }, Followed(text, Names("Haulers", "Miners"), Names(tooLong, "Miners"), "Haulers", tooLong).Keys);
        // "Renamed" to the name it has: nothing moves (the left-over, which no group has, still goes).
        Assert.Equal(new[] { "Haulers", "Miners" }, Followed(text, Names("Haulers", "Miners"), Names("Haulers", "Miners"), "Haulers", "Haulers").Keys.OrderBy(k => k, StringComparer.Ordinal));
    }

    /// <summary>The helper on the text: the old window can rename a colour group onto a name another group has. The
    /// two are one group then, and what the player wants of it is not known, so the alert happens: "on" where either
    /// said "on", "off" only where both said "off", and no choice where one said "off" and the other nothing, also
    /// when that other had no choices at all. Nobody is silenced by a rename.</summary>
    [Fact]
    public void Follow_TwoGroupsThatBecomeOne_KeepAnOffOnlyWhereBothSaidOff()
    {
        var two = Text(("Haulers", "attack", true), ("Haulers", "decloak", false), ("Haulers", "regroup", false), ("Haulers", "fleet_invite", false),
            ("Fleet", "attack", false), ("Fleet", "decloak", false), ("Fleet", "system_change", false), ("Fleet", "convo_request", true), ("Fleet", "fleet_invite", true));
        var one = Followed(two, Names("Fleet", "Haulers"), Names("Fleet"), "Haulers", "Fleet");
        Assert.Equal(new[] { "Fleet" }, one.Keys);
        Assert.Equal(new Dictionary<string, bool>
        {
            ["attack"] = true,                 // on against off: on
            ["decloak"] = false,               // off and off: off
            ["convo_request"] = true,          // on against nothing: on
            ["fleet_invite"] = true,           // off against on: on
        }, one["Fleet"]);                      // "regroup" (off against nothing) and "system_change" (nothing against off): no choice
    }

    /// <summary>...and so when one of the two had no choices at all: of the other's, only an "on" is left.</summary>
    [Fact]
    public void Follow_TwoGroupsThatBecomeOne_WhenOneOfThemHadNoChoices_OnlyAnOnIsLeft()
    {
        // The group that had the name had none.
        var quiet = Followed(Text(("Haulers", "attack", true), ("Haulers", "decloak", false)), Names("Fleet", "Haulers"), Names("Fleet"), "Haulers", "Fleet");
        Assert.Equal(new Dictionary<string, bool> { ["attack"] = true }, quiet["Fleet"]);
        Assert.Empty(Followed(Text(("Haulers", "decloak", false)), Names("Fleet", "Haulers"), Names("Fleet"), "Haulers", "Fleet"));
        // The renamed group had none: the members it brings along are not silenced by the other's "off".
        var fleet = Text(("Fleet", "attack", false), ("Fleet", "decloak", true));
        var joined = Followed(fleet, Names("Fleet", "Haulers"), Names("Fleet"), "Haulers", "Fleet");
        Assert.Equal(new Dictionary<string, bool> { ["decloak"] = true }, joined["Fleet"]);
    }

    /// <summary>What is no rename takes nothing from a group that is there: a "from" that no group had, and a group
    /// that is merely made beside it.</summary>
    [Fact]
    public void Follow_WhatIsNoRename_LeavesAGroupsChoicesAsTheyAre()
    {
        var fleet = Text(("Fleet", "attack", false), ("Fleet", "decloak", true));
        Assert.Equal(fleet, GroupAlertChoices.Follow(fleet, Names("Fleet"), Names("Fleet"), "Nobody's", "Fleet"));
        Assert.Equal(fleet, GroupAlertChoices.Follow(fleet, Names("Fleet"), Names("Fleet", "Haulers")));
        Assert.Equal(fleet, GroupAlertChoices.Follow(fleet, Names("Fleet"), Names("Fleet"), "Fleet", "Fleet"));
        Assert.Equal(fleet, GroupAlertChoices.Follow(fleet, Names("Fleet"), Names("Fleet"), null, "Fleet"));
    }

    /// <summary>RE1-m2: the helper at the text's limits. Where the text after the change would not read back whole
    /// (more groups than are read; longer than a text may be), the WHOLE result is refused: the old text comes back
    /// to the letter. Nothing is done by halves: what the same call would have forgotten is still there too. The
    /// case is the old window's rename of a colour group whose keys of the same name stay behind: both groups would
    /// have the choices, one set more than before.</summary>
    [Fact]
    public void Follow_AtTheTextsLimits_RefusesTheWholeResult_AndForgetsNothing()
    {
        // As many groups as are read, every one of them in use.
        var groups = Enumerable.Range(0, GroupAlertChoices.MaxGroups).Select(i => "Group " + i.ToString("000")).ToArray();
        string full = "";
        foreach (var name in groups) full = GroupAlertChoices.Set(full, name, "attack", false);
        Assert.Equal(GroupAlertChoices.MaxGroups, GroupAlertChoices.Read(full).Count);
        string after = GroupAlertChoices.Follow(full, Names(groups), Names(groups.Append("Renamed").ToArray()), "Group 000", "Renamed");
        Assert.Equal(full, after);                                                   // one group more than are read: refused
        Assert.Equal(groups, GroupAlertChoices.Read(after).Keys.OrderBy(k => k, StringComparer.Ordinal));

        // A text near its longest: two groups with many long event keys, and a left-over that no group goes by.
        static Dictionary<string, bool> Many(int events) => Enumerable.Range(0, events).ToDictionary(i => new string('k', 190) + i.ToString("000"), _ => false);
        string longText = System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, Dictionary<string, bool>>
        {
            ["Haulers"] = Many(150), ["Left over"] = new() { ["decloak"] = true }, ["Miners"] = Many(150),
        });
        Assert.InRange(longText.Length, GroupAlertChoices.MaxText * 2 / 3, GroupAlertChoices.MaxText);
        Assert.Equal(new[] { 150, 1, 150 }, new[] { "Haulers", "Left over", "Miners" }.Select(name => GroupAlertChoices.Read(longText)[name].Count));
        string kept = GroupAlertChoices.Follow(longText, Names("Haulers", "Miners"), Names("Freight", "Haulers", "Miners"), "Haulers", "Freight");
        Assert.Equal(longText, kept);                                                // three such sets would be longer than a text may be: refused
        Assert.True(GroupAlertChoices.Read(kept).ContainsKey("Left over"));          // and the forgetting of the same call is not done either

        // The same call where the result fits: the choices are on both names, and the left-over is forgotten.
        string small = Text(("Haulers", "attack", false), ("Left over", "decloak", true), ("Miners", "regroup", false));
        Assert.Equal(new[] { "Freight", "Haulers", "Miners" },
            Followed(small, Names("Haulers", "Miners"), Names("Freight", "Haulers", "Miners"), "Haulers", "Freight").Keys.OrderBy(k => k, StringComparer.Ordinal));
    }

    private static string Handler(string file, string signature)
    {
        var code = File.ReadAllText(RepoPaths.File("Views", file)).Replace("\r\n", "\n");
        int at = code.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(at > 0, signature);
        return code[at..code.IndexOf("\n    }", at, StringComparison.Ordinal)];
    }

    /// <summary>In a handler: the names are taken before the change, and the choices follow after it.
    /// RE1-m1: the ORDER of the three texts alone did not hold that the helper runs. A helper called only where a
    /// group is made (and not where one is renamed), or behind a condition that is never true, kept that order. So
    /// the call must be a whole line of its own, at the indentation of the line that took the names (it runs exactly
    /// when the names were taken: in no branch of the change, behind no condition of its own), and the lines of the
    /// change must stand directly above it, at that indentation too.</summary>
    /// <param name="change">The lines of the change, in order: each as the text its line begins with.</param>
    private static void AssertFollows(string handler, string follow, params string[] change)
    {
        const string names = "var before = EveMultiPreview.Services.GroupAlertChoices.GroupNames(S);";
        var lines = handler.Split('\n');
        int taken = Array.FindIndex(lines, line => line.TrimStart() == names);
        Assert.True(taken > 0, "the names in use are not taken in a line of their own");
        string indent = lines[taken][..^names.Length];
        int followed = Array.FindIndex(lines, line => line == indent + follow);
        Assert.True(followed > taken, "the choices do not follow in a line of their own, at the indentation where the names were taken: " + follow);
        Assert.Equal(1, lines.Count(line => line.Contains("GroupAlertChoices.Follow(", StringComparison.Ordinal)));
        Assert.True(followed - change.Length > taken, "the change does not stand between the names and the choices");
        for (int i = 0; i < change.Length; i++)
        {
            string line = lines[followed - change.Length + i];
            Assert.True(line.StartsWith(indent + change[i], StringComparison.Ordinal), "directly above the choices, at their indentation: " + change[i] + ", but there stands: " + line.Trim());
        }
    }

    // The old settings window (the fallback when the new one fails) makes, renames and deletes groups by its own
    // buttons. It can't run in a test (its name box is a dialog): each handler is read, and what it does is done to
    // settings of the test's own, in the handler's own order. One test per handler.

    /// <summary>What OnHotkeyGroupNew does.</summary>
    private static void OldWindowNewKeys(AppSettings s, string name)
    {
        var before = GroupAlertChoices.GroupNames(s);
        s.HotkeyGroups[name] = new HotkeyGroup();
        GroupAlertChoices.Follow(s, before);
    }

    /// <summary>What OnHotkeyGroupDelete does.</summary>
    private static void OldWindowDeleteKeys(AppSettings s, string name)
    {
        var before = GroupAlertChoices.GroupNames(s);
        s.HotkeyGroups.Remove(name);
        GroupAlertChoices.Follow(s, before);
    }

    /// <summary>What OnGroupSave does: the group at that place in the list is renamed, or a new one is made.</summary>
    private static void OldWindowSaveColour(AppSettings s, int idx, string name)
    {
        var before = GroupAlertChoices.GroupNames(s);
        string? was = null;
        if (idx >= 0 && idx < s.ThumbnailGroups.Count) { was = s.ThumbnailGroups[idx].Name; s.ThumbnailGroups[idx].Name = name; }
        else s.ThumbnailGroups.Add(new ThumbnailGroup { Name = name, Color = "#00FF00", Members = new List<string> { B } });
        GroupAlertChoices.Follow(s, before, was, name);
    }

    /// <summary>What OnGroupDelete does.</summary>
    private static void OldWindowDeleteColour(AppSettings s, int idx)
    {
        var before = GroupAlertChoices.GroupNames(s);
        s.ThumbnailGroups.RemoveAt(idx);
        GroupAlertChoices.Follow(s, before);
    }

    /// <summary>The old window's "New" for a group with keys (OnHotkeyGroupNew).</summary>
    [Fact]
    public void TheOldWindow_ANewGroupWithKeys_StartsWithNoChoices()
    {
        AssertFollows(Handler("SettingsWindow.Panels1.cs", "private void OnHotkeyGroupNew("),
            "EveMultiPreview.Services.GroupAlertChoices.Follow(S, before);", "S.HotkeyGroups[name] = new HotkeyGroup();");

        var s = new AppSettings();
        Colour(s, "Miners", A);
        s.Profiles["Roam"] = new Profile { HotkeyGroups = { ["Fleet"] = new HotkeyGroup { Characters = { B } } } };
        s.GroupAlertProfiles = Text(("Scouts", "attack", false), ("Miners", "decloak", false), ("Fleet", "regroup", false));   // "Scouts" is nobody's
        OldWindowNewKeys(s, "Scouts");                                               // a name that was free: the left-over is dropped
        Assert.Equal(new[] { "Fleet", "Miners" }, Chosen(s));
        s.HotkeyGroups["Scouts"].Characters.Add(C);
        Assert.True(IsOn(s, C, "attack"));
        OldWindowNewKeys(s, "Miners");                                               // keys for a colour group: the same group, its choices stay
        OldWindowNewKeys(s, "Fleet");                                                // keys of a name another profile has: its choices stay
        Assert.Equal(new[] { "Fleet", "Miners" }, Chosen(s));
    }

    /// <summary>The old window's "Delete" for a group with keys (OnHotkeyGroupDelete).</summary>
    [Fact]
    public void TheOldWindow_DeletingAGroupWithKeys_ForgetsItsChoices_OnceNoGroupGoesByTheName()
    {
        AssertFollows(Handler("SettingsWindow.Panels1.cs", "private void OnHotkeyGroupDelete("),
            "EveMultiPreview.Services.GroupAlertChoices.Follow(S, before);", "S.HotkeyGroups.Remove(name);");

        var s = new AppSettings();
        Colour(s, "Miners", A);
        Keys(s, "Miners", A);
        Keys(s, "Fleet", C);
        Keys(s, "Solo", C);
        s.Profiles["Roam"] = new Profile { HotkeyGroups = { ["Fleet"] = new HotkeyGroup { Characters = { B } } } };
        s.GroupAlertProfiles = Text(("Solo", "attack", false), ("Miners", "decloak", false), ("Fleet", "regroup", true));
        OldWindowDeleteKeys(s, "Solo");                                              // no group goes by the name now
        Assert.Equal(new[] { "Fleet", "Miners" }, Chosen(s));
        OldWindowDeleteKeys(s, "Miners");                                            // the colour group is still there
        OldWindowDeleteKeys(s, "Fleet");                                             // and so are Roam's keys of that name
        Assert.Equal(new[] { "Fleet", "Miners" }, Chosen(s));
        OldWindowNewKeys(s, "Solo");                                                 // made again: nothing comes back
        Assert.Equal(new[] { "Fleet", "Miners" }, Chosen(s));
    }

    /// <summary>The old window's "Save Group" (OnGroupSave): it makes a colour group, or renames the one picked by
    /// its place in the list. A rename takes the choices along, an "on" as an "off" (it lost both), and where it
    /// leaves keys of the old name behind, both keep them.</summary>
    [Fact]
    public void TheOldWindow_SavingAColourGroup_MakesItWithoutChoices_OrTakesItsChoicesToItsNewName()
    {
        var save = Handler("SettingsWindow.Panels2.cs", "private void OnGroupSave(");
        // The change is an if and its else, a line each: the group at that place is renamed, or a new one is made.
        // The choices follow behind BOTH, in a line of their own (not inside the else, where only a made group
        // would be followed and a renamed one would lose its choices).
        AssertFollows(save, "EveMultiPreview.Services.GroupAlertChoices.Follow(S, before, was, name);",
            "if (idx >= 0 && idx < S.ThumbnailGroups.Count)",
            "{ was = S.ThumbnailGroups[idx].Name; S.ThumbnailGroups[idx].Name = name;",   // the name it had, taken before it is changed
            "else S.ThumbnailGroups.Add(new ThumbnailGroup { Name = name,");

        var s = new AppSettings();
        Keys(s, "Haulers", A);                                                       // keys of a name, which this window's colour groups leave alone
        s.GroupAlertProfiles = Text(("Haulers", "decloak", true), ("Wing", "regroup", false));   // "Wing" is nobody's: a left-over
        OldWindowSaveColour(s, -1, "Wing");                                          // made under a name that was free: no choices
        Assert.Equal(new[] { "Haulers" }, Chosen(s));
        OldWindowSaveColour(s, -1, "Haulers");                                       // a colour for the keys of that name: the same group
        Assert.Equal(new[] { "Haulers" }, Chosen(s));
        s.GroupAlertProfiles = GroupAlertChoices.Set(s.GroupAlertProfiles, "Wing", "attack", false);
        OldWindowSaveColour(s, 0, "Squad");                                          // renamed: its "off" goes with it
        Assert.Equal(new[] { "Haulers", "Squad" }, Chosen(s));
        Assert.False(GroupAlertChoices.Read(s.GroupAlertProfiles)["Squad"]["attack"]);
        OldWindowSaveColour(s, 1, "Freight");                                        // renamed: its "on" goes with it, and the keys still named Haulers keep theirs
        Assert.Equal(new[] { "Freight", "Haulers", "Squad" }, Chosen(s));
        Assert.True(GroupAlertChoices.Read(s.GroupAlertProfiles)["Freight"]["decloak"]);
        Assert.True(GroupAlertChoices.Read(s.GroupAlertProfiles)["Haulers"]["decloak"]);
        OldWindowSaveColour(s, 0, "Squad");                                          // saved under the name it has: nothing moves
        Assert.Equal(new[] { "Freight", "Haulers", "Squad" }, Chosen(s));
        // Renamed onto a name another group has: the two are one group, and an "off" stays only where both said "off".
        s.GroupAlertProfiles = GroupAlertChoices.Set(s.GroupAlertProfiles, "Freight", "attack", false);
        OldWindowSaveColour(s, 0, "Freight");                                        // Squad (attack off) joins Freight (attack off, decloak on)
        Assert.Equal(new[] { "Freight", "Haulers" }, Chosen(s));
        Assert.Equal(new Dictionary<string, bool> { ["attack"] = false, ["decloak"] = true }, GroupAlertChoices.Read(s.GroupAlertProfiles)["Freight"]);
    }

    /// <summary>The old window's "Delete Group" (OnGroupDelete).</summary>
    [Fact]
    public void TheOldWindow_DeletingAColourGroup_ForgetsItsChoices_OnceNoGroupGoesByTheName()
    {
        AssertFollows(Handler("SettingsWindow.Panels2.cs", "private void OnGroupDelete("),
            "EveMultiPreview.Services.GroupAlertChoices.Follow(S, before);", "S.ThumbnailGroups.RemoveAt(idx);");

        var s = new AppSettings();
        Colour(s, "Squad", B);
        Colour(s, "Haulers", A);
        Keys(s, "Haulers", A);                                                       // keys of the same name stay when the colour group goes
        s.GroupAlertProfiles = Text(("Squad", "attack", false), ("Haulers", "decloak", true));
        OldWindowDeleteColour(s, 1);                                                 // Haulers: its keys are still there, and so are its choices
        Assert.Equal(new[] { "Haulers", "Squad" }, Chosen(s));
        OldWindowDeleteColour(s, 0);                                                 // Squad: no group goes by the name now
        Assert.Equal(new[] { "Haulers" }, Chosen(s));
        OldWindowSaveColour(s, -1, "Squad");                                         // made again: nothing comes back
        Assert.Equal(new[] { "Haulers" }, Chosen(s));
        Assert.True(IsOn(s, B, "attack"));
    }

    /// <summary>T8-m1 and the things that may be missing (mutants D5, D15, D16, D18): AlertProfiles.Apply hands the
    /// settings to the gate and to the log monitor in the order that lets nothing through in between. While a choice
    /// counts the gate is first; when none counts (the last choice was cleared) the log monitor is first, so that an
    /// event that is off for everyone does not pass in the moment the gate has opened and the log monitor still
    /// raises it. The log monitor is the delegate here, which looks at the gate when it is told.</summary>
    [Fact]
    public void Apply_HandsOutToTheGateAndTheLogMonitor_InTheOrderThatLetsNothingThrough()
    {
        var s = new AppSettings();
        Colour(s, "Miners", A);
        s.EnabledAlertTypes["attack"] = false;                                       // off for everyone
        var profiles = new AlertProfiles();
        var told = new List<(Dictionary<string, bool> Table, bool GateHadAPicture, bool BravoPassesTheGate)>();
        void Monitor(Dictionary<string, bool> table) => told.Add((table, profiles.Any, profiles.IsOn(B, "attack")));

        profiles.Apply(s, Monitor);                                                  // no choice: the settings' own table, as it always was
        Assert.Same(s.EnabledAlertTypes, told[^1].Table);
        Assert.False(profiles.Any);

        s.GroupAlertProfiles = Text(("Miners", "attack", true));                     // a choice comes: the gate first
        profiles.Apply(s, Monitor);
        Assert.NotSame(s.EnabledAlertTypes, told[^1].Table);
        Assert.True(told[^1].Table["attack"]);                                       // the miners want it, so it is raised
        Assert.True(told[^1].GateHadAPicture, "the gate has its picture before the log monitor raises what only a group wants");
        Assert.False(told[^1].BravoPassesTheGate);
        Assert.True(profiles.IsOn(A, "attack"));

        s.GroupAlertProfiles = "";                                                   // the last choice goes: the log monitor first
        profiles.Apply(s, Monitor);
        Assert.Same(s.EnabledAlertTypes, told[^1].Table);
        Assert.True(told[^1].GateHadAPicture, "the log monitor stops raising it before the gate opens for everybody");
        Assert.False(told[^1].BravoPassesTheGate);
        Assert.False(profiles.Any);                                                  // and then the gate
        Assert.Equal(3, told.Count);
    }

    private static (AppSettings S, AlertProfiles Profiles) MinersWithoutDecloak()
    {
        var s = new AppSettings();
        Colour(s, "Miners", A);
        s.GroupAlertProfiles = Text(("Miners", "decloak", false));
        return (s, new AlertProfiles());
    }

    /// <summary>D16: no log monitor yet (a profile switch in the first moments of a start). The gate has its picture
    /// all the same.</summary>
    [Fact]
    public void Apply_WithoutALogMonitor_StillHandsTheGateItsPicture()
    {
        var (s, profiles) = MinersWithoutDecloak();
        profiles.Apply(s, null);
        Assert.True(profiles.Any);
        Assert.False(profiles.IsOn(A, "decloak"));
    }

    /// <summary>D15: no settings. Nothing happens, and nothing is thrown; what was handed out before stays.</summary>
    [Fact]
    public void Apply_WithoutSettings_DoesNothing()
    {
        var (s, profiles) = MinersWithoutDecloak();
        int told = 0;
        profiles.Apply(s, _ => told++);
        profiles.Apply(null, _ => told++);
        Assert.Equal(1, told);
        Assert.False(profiles.IsOn(A, "decloak"));
        new AlertProfiles().Apply(null, null);
    }

    /// <summary>D18: settings that hold no table. The log monitor is not told: handed nothing, it would take that
    /// for "everything is on".</summary>
    [Fact]
    public void Apply_WhenTheSettingsHoldNoTable_DoesNotTellTheLogMonitor()
    {
        int told = 0;
        var profiles = new AlertProfiles();
        profiles.Apply(new AppSettings { EnabledAlertTypes = null! }, _ => told++);
        Assert.Equal(0, told);
        Assert.False(profiles.Any);
    }

    // ── the card ─────────────────────────────────────────────────────────────

    [Fact]
    public void TheCard_ListsTheGroupsAndEveryEvent_AndStoresAChoicePerGroupAndEvent() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var s = t.Service.Settings;
        Colour(s, "Miners", A, B);
        Keys(s, "Fleet", A, C);
        s.EnabledAlertTypes["mine_cargo_full"] = false;
        var editor = new GroupAlertsEditor(t.Ctx);

        Assert.False(editor.SaysNoGroups);
        Assert.Equal(new[] { "Miners", "Fleet" }, editor.Groups);                    // in the Groups page's order
        Assert.Equal("Miners", editor.Selected);
        Assert.Equal(AlertEvents.Listed.Select(e => e.Key), editor.Keys);            // every built-in event; no rule is on
        Assert.Equal(new[] { A, B }, editor.Members);
        Assert.NotEqual("", editor.MembersLine);
        Assert.Contains("{0}", TestStrings.English()["L.S.GroupAlerts.Members"]);    // the names go in as an argument, never as the format
        Assert.Null(editor.Choice("attack"));
        Assert.False(t.Timer.Armed);                                                 // showing the card writes nothing

        editor.Choose("mine_cargo_full", true);
        editor.Choose("attack", false);
        Assert.Equal((true, false), (editor.Choice("mine_cargo_full"), editor.Choice("attack")));
        Assert.Equal(new Dictionary<string, bool> { ["attack"] = false, ["mine_cargo_full"] = true }, GroupAlertChoices.Read(s.GroupAlertProfiles)["Miners"]);
        Assert.True(t.Timer.Armed);                                                  // a change is saved

        editor.Choose("attack", null);                                               // back to "as everyone"
        Assert.Null(editor.Choice("attack"));
        t.Host.ChoiceAnswer = true;                                                  // Clear asks first (T8-m6), and the answer is the first button
        editor.ClearGroup();
        Assert.Equal("", s.GroupAlertProfiles);
    });

    /// <summary>Review Focus 2: a character in two groups. The rule is ON WINS: where its groups disagree about an
    /// event, the event is on, whatever the order of the groups. Under its rows the card lists each member of the
    /// shown group who gets something other than this group's row says, with the event, what the member gets and a
    /// group that says so. It asks the rule for that: every entry is the gate's own answer, for the rows the card
    /// shows (T8-I1).</summary>
    [Fact]
    public void TheCard_ListsEachMemberWhoGetsSomethingElseThanItsRowsSay_WithAGroupThatSaysSo_AndSaysWhenAGroupHasNoMembers() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var s = t.Service.Settings;
        Colour(s, "Miners", A, B);
        Keys(s, "Fleet", A, C);
        Colour(s, "Empty");
        var editor = new GroupAlertsEditor(t.Ctx);
        Assert.Empty(editor.Overridden);
        Assert.Equal("", editor.WarningLine);

        editor.Choose("attack", false);                                              // Miners
        Assert.Empty(editor.Overridden);                                             // nobody else chose: the miners' "off" holds for both miners
        Assert.Equal("", editor.WarningLine);
        editor.Select("Fleet");
        Assert.Equal(new[] { (A, "attack", false, "Miners") }, editor.Overridden);   // Fleet's row says "as everyone" (on), and Alpha, a miner too, gets the miners' "off"
        Assert.NotEqual("", editor.WarningLine);
        editor.Choose("attack", true);
        Assert.Empty(editor.Overridden);                                             // Fleet's "on" holds for all of Fleet: on wins
        Assert.Equal("", editor.WarningLine);
        editor.Select("Miners");
        Assert.Equal(new[] { (A, "attack", true, "Fleet") }, editor.Overridden);     // the miners' "off" does not hold for Alpha: Fleet says "on"
        Assert.NotEqual("", editor.WarningLine);

        // The card asks the rule: its list is the rule's, and what it says a member gets is the gate's own answer.
        Assert.Equal(AlertProfiles.Overridden(s, "Miners"), editor.Overridden);
        Assert.All(editor.Overridden, o => Assert.Equal(o.On, IsOn(s, o.Member, o.Event)));
        // For the rows it shows, that is: a rule that is switched off has no row, though the rule answers for it too.
        Assert.True(t.Ctx.CustomAlerts.Save(new[] { new CustomAlertRule { Id = "ef56ab78", Name = "Fixture rule off", Enabled = false, Pattern = "bubble" } }));
        s.GroupAlertProfiles = GroupAlertChoices.Set(s.GroupAlertProfiles, "Fleet", "custom:ef56ab78", false);
        editor.Refresh();
        Assert.Contains(AlertProfiles.Overridden(s, "Miners"), o => o.Event == "custom:ef56ab78");
        Assert.Equal(new[] { (A, "attack", true, "Fleet") }, editor.Overridden);

        editor.Select("Empty");
        Assert.Empty(editor.Members);
        Assert.Equal(SettingsContext.Str("L.S.GroupAlerts.NoMembers"), editor.MembersLine);
        editor.Select("No such group");                                              // not offered: nothing changes
        Assert.Equal("Empty", editor.Selected);
    });

    [Fact]
    public void WithoutGroups_TheCardSaysSo_AndARuleOfThePlayersOwnIsListedOnlyWhileItIsOn() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var empty = new GroupAlertsEditor(t.Ctx);
        Assert.True(empty.SaysNoGroups);
        Assert.Empty(empty.Groups);
        Assert.Null(empty.Selected);
        empty.Choose("attack", false);                                               // no group: nothing is stored
        Assert.Equal("", t.Service.Settings.GroupAlertProfiles);

        Colour(t.Service.Settings, "Miners", A);
        Assert.True(t.Ctx.CustomAlerts.Save(new[]
        {
            new CustomAlertRule { Id = "ab12cd34", Name = "Fixture rule", Enabled = true, Pattern = "cyno" },
            new CustomAlertRule { Id = "ef56ab78", Name = "Fixture rule off", Enabled = false, Pattern = "bubble" },
        }));
        var editor = new GroupAlertsEditor(t.Ctx);
        Assert.Contains("custom:ab12cd34", editor.Keys);
        Assert.DoesNotContain("custom:ef56ab78", editor.Keys);
        editor.Choose("custom:ab12cd34", true);                                      // a rule can't be switched on for a group: that is "as everyone"
        Assert.Null(editor.Choice("custom:ab12cd34"));
        editor.Choose("custom:ab12cd34", false);
        Assert.False(editor.Choice("custom:ab12cd34"));
    });

    /// <summary>T8-m5: a rule of the player's own that is DELETED takes every group's choice about it along (its id
    /// never comes back, so the choice could never be seen or changed again). A rule that is only switched off keeps
    /// them: it may be switched on again.</summary>
    [Fact]
    public void DeletingARuleOfThePlayersOwn_ForgetsEveryGroupsChoiceAboutIt_AndSwitchingItOffKeepsThem() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var s = t.Service.Settings;
        Colour(s, "Miners", A);
        Keys(s, "Fleet", B);
        Assert.True(t.Ctx.CustomAlerts.Save(new[]
        {
            new CustomAlertRule { Id = "ab12cd34", Name = "Fixture rule", Enabled = true, Pattern = "cyno" },
            new CustomAlertRule { Id = "ef56ab78", Name = "Fixture rule two", Enabled = true, Pattern = "bubble" },
        }));
        foreach (var (group, key) in new[] { ("Miners", "custom:ab12cd34"), ("Miners", "custom:ef56ab78"), ("Miners", "attack"), ("Fleet", "custom:ab12cd34") })
            s.GroupAlertProfiles = GroupAlertChoices.Set(s.GroupAlertProfiles, group, key, false);
        int Choices() => GroupAlertChoices.Read(s.GroupAlertProfiles).Values.Sum(g => g.Count);
        var rules = new CustomRulesEditor(t.Ctx) { ChannelNames = () => Array.Empty<string>(), RunListing = (list, done) => done(list()), PlaySound = (_, _) => false };

        rules.SetOn("ab12cd34", false);                                              // only switched off: its choices stay
        Assert.Equal(4, Choices());
        t.Host.ConfirmAnswer = false;
        rules.Delete("ab12cd34");                                                    // asked, and the answer was no
        Assert.Equal(4, Choices());
        Assert.False(t.Timer.Armed);

        t.Host.ConfirmAnswer = true;
        // RE1-m3: the answer was yes, but the rule could not be deleted (another program holds the rules file). The
        // rule is still there, and so is what the groups chose about it; nothing of the settings is saved.
        using (new FileStream(Path.Combine(t.Service.ConfigDirectory, CustomAlertStore.FileName), FileMode.Open, FileAccess.Read, FileShare.None))
            rules.Delete("ab12cd34");
        Assert.Contains(t.Ctx.CustomAlerts.Rules, rule => rule.Id == "ab12cd34");
        Assert.Equal(4, Choices());
        Assert.False(t.Timer.Armed);

        rules.Delete("ab12cd34");
        var left = GroupAlertChoices.Read(s.GroupAlertProfiles);
        Assert.Equal(new[] { "Miners" }, left.Keys);                                 // Fleet had no other choice: nothing of it is left
        Assert.Equal(new[] { "attack", "custom:ef56ab78" }, left["Miners"].Keys.OrderBy(k => k, StringComparer.Ordinal));
        Assert.True(t.Timer.Armed);                                                  // the settings are saved with it
        rules.Delete("no such rule");                                                // nothing to delete: nothing changes
        Assert.Equal(2, Choices());
    });

    // ── "Left behind" looks while some group wants it ────────────────────────

    [Fact]
    public void LeftBehind_IsLookedFor_WhileItIsOnForEveryoneOrForSomeGroup()
    {
        var s = new AppSettings();
        int asked = 0;
        bool wanted = false;
        var alerts = new StragglerAlerts(new StragglerWatch(), () => s, () => { asked++; return new[] { A }; }, _ => "Jita",
            new AlertTargets(), null, _ => { }, _ => wanted);
        alerts.Look(new DateTime(2026, 10, 11, 12, 0, 0, DateTimeKind.Utc));
        Assert.Equal(0, asked);                                                      // nobody wants it: nothing is asked of anybody
        wanted = true;
        alerts.Look(new DateTime(2026, 10, 11, 12, 0, 1, DateTimeKind.Utc));
        Assert.Equal(1, asked);

        // Without the new argument it is what it was: the switch for everyone.
        var old = new StragglerAlerts(new StragglerWatch(), () => s, () => { asked++; return new[] { A }; }, _ => "Jita", new AlertTargets(), null, _ => { });
        old.Look(new DateTime(2026, 10, 11, 12, 0, 2, DateTimeKind.Utc));
        Assert.Equal(1, asked);
        s.EnabledAlertTypes[StragglerWatch.EventKey] = true;
        old.Look(new DateTime(2026, 10, 11, 12, 0, 3, DateTimeKind.Utc));
        Assert.Equal(2, asked);
    }

    /// <summary>App hands the gate its picture and the log monitor its table in one place, at startup, after every
    /// settings change and at a profile switch; and asks the gate where it asked the settings. Read, because App
    /// can't run in a test.</summary>
    [Fact]
    public void App_HandsOutTheSwitchesInOnePlace_AndAsksTheGateWhereItAskedTheSettings()
    {
        var app = File.ReadAllText(RepoPaths.File("App.xaml.cs")).Replace("\r\n", "\n");
        Assert.Contains("private readonly AlertProfiles _alertProfiles = new();", app);
        Assert.Contains("IsOn = (charName, alertType) => _alertProfiles.IsOn(charName, alertType),", app);

        int apply = app.IndexOf("private void ApplyAlertSwitches()", StringComparison.Ordinal);
        var body = app[apply..app.IndexOf("\n    }", apply, StringComparison.Ordinal)];
        // AlertProfiles.Apply hands out both (Apply_HandsOutToTheGateAndTheLogMonitor_InTheOrderThatLetsNothingThrough
        // holds what it hands out and in which order). App gives it the settings, if there are any, and the log
        // monitor's own method, if there is a log monitor yet.
        Assert.Contains("_alertProfiles.Apply(_settings?.Settings, _logMonitor == null ? null : _logMonitor.SetEnabledAlertTypes);", body);
        Assert.Equal(1, app.Split("_alertProfiles.Apply(").Length - 1);
        Assert.Equal(1, app.Split("_logMonitor.SetEnabledAlertTypes").Length - 1);   // the one place the log monitor is told
        Assert.DoesNotContain("_alertProfiles.Publish(", app);                       // and the gate's picture is made nowhere else
        Assert.Equal(3, app.Split("ApplyAlertSwitches();").Length - 1);              // startup, a settings change, a profile switch
        int live = app.IndexOf("Action applyLiveSettings = () =>", StringComparison.Ordinal);
        Assert.Contains("ApplyAlertSwitches();", app[live..app.IndexOf("\n        };", live, StringComparison.Ordinal)]);
        int switched = app.IndexOf("_settings.ProfileSwitched += name =>", StringComparison.Ordinal);
        Assert.Contains("ApplyAlertSwitches();", app[switched..app.IndexOf("\n        };", switched, StringComparison.Ordinal)]);

        Assert.Contains("private bool LeftBehindOn(EveMultiPreview.Models.AppSettings s) =>", app);
        Assert.Contains("StragglerWatch.IsOn(s) || _alertProfiles.OnForSomeone(StragglerWatch.EventKey);", app);
        Assert.Equal(1, app.Split("StragglerWatch.IsOn(").Length - 1);               // and nothing else asks the switch for everyone alone
    }

    /// <summary>T7-I1, read, because App can't run in a test. Everything ApplyAlertSwitches does stands in one try:
    /// what is thrown there is reported by its type alone (a message may quote a name a player wrote), and the caller
    /// goes on: startup with the alert handler, the log monitor's start, the tray and the hub; a profile switch with
    /// the new profile's hotkeys; a settings change with what follows.</summary>
    [Fact]
    public void App_AThrowWhereTheSwitchesAreHandedOut_IsReportedByItsType_AndCostsNothingElse()
    {
        var app = File.ReadAllText(RepoPaths.File("App.xaml.cs")).Replace("\r\n", "\n");
        int apply = app.IndexOf("private void ApplyAlertSwitches()", StringComparison.Ordinal);
        var method = app[apply..(app.IndexOf("\n    }", apply, StringComparison.Ordinal) + "\n    }".Length)];
        Assert.StartsWith("private void ApplyAlertSwitches()\n    {\n        try\n        {\n", method);
        Assert.EndsWith("        }\n    }", method);
        Assert.Equal(1, method.Split("try\n").Length - 1);
        int caught = method.IndexOf("        catch (Exception ex)\n        {\n", StringComparison.Ordinal);
        Assert.True(caught > 0, "one catch for everything the method does");
        var handler = method[caught..];
        Assert.Contains("LogError(new InvalidOperationException(", handler);
        Assert.Contains("ex.GetType().Name", handler);
        Assert.DoesNotContain("ex.Message", handler);
        Assert.DoesNotContain("LogError(ex)", handler);
        Assert.DoesNotContain("throw", handler);
        // Nothing of the method stands outside the try.
        Assert.Equal(new[] { "private void ApplyAlertSwitches()", "    {", "        try", "        {" }, method.Split('\n').Take(4));
        Assert.Contains("\n        }\n        catch (Exception ex)\n", method);
    }

    /// <summary>T8-I3 and the mutants D14 and D17, read. Wherever the switches are handed out, the one-second timer
    /// is followed AFTER them, in all three places: whether "Left behind" is looked for depends on the groups of the
    /// profile that is now in use, and the timer asks what the switches handed out. A profile switch from the tray or
    /// by its hotkey followed no timer at all.</summary>
    [Fact]
    public void App_FollowsTheTimerAfterTheSwitches_AtStartup_AfterASettingsChange_AndAtAProfileSwitch()
    {
        var app = File.ReadAllText(RepoPaths.File("App.xaml.cs")).Replace("\r\n", "\n");
        var problems = new List<string>();
        int switched = app.IndexOf("_settings.ProfileSwitched += name =>", StringComparison.Ordinal);
        int startup = app.IndexOf("deferTimer.Tick += (_, _) =>", StringComparison.Ordinal);
        int live = app.IndexOf("Action applyLiveSettings = () =>", StringComparison.Ordinal);
        Assert.True(switched > 0 && switched < startup && startup < live, "the three places stand in this order in the file");
        var blocks = new[]
        {
            (Where: "a profile switch", Text: app[switched..app.IndexOf("\n        };", switched, StringComparison.Ordinal)]),
            (Where: "startup", Text: app[startup..live]),
            (Where: "a settings change", Text: app[live..app.IndexOf("\n        };", live, StringComparison.Ordinal)]),
        };
        foreach (var (where, text) in blocks)
        {
            int handed = text.IndexOf("ApplyAlertSwitches();", StringComparison.Ordinal), followed = text.IndexOf("FollowAlertTimer();", StringComparison.Ordinal);
            if (handed < 0) problems.Add(where + ": the switches are not handed out");
            else if (followed < 0) problems.Add(where + ": the timer is not followed");
            else if (followed < handed) problems.Add(where + ": the timer is followed BEFORE the switches are handed out");
            // RE1-m1: each call is the first thing on its line. Behind a condition ("only while shutting down") the
            // two texts stood in the same order, and the call never ran.
            foreach (var call in new[] { "ApplyAlertSwitches();", "FollowAlertTimer();" })
                foreach (var line in text.Split('\n').Where(l => l.Contains(call, StringComparison.Ordinal)))
                    if (!line.TrimStart().StartsWith(call, StringComparison.Ordinal)) problems.Add(where + ": " + call + " stands behind something: " + line.Trim());
            // FX-m9: nor behind a condition on the line above ("if (shuttingDown)" and the call below it).
            foreach (var call in new[] { "ApplyAlertSwitches();", "FollowAlertTimer();" })
                for (int at = text.IndexOf(call, StringComparison.Ordinal); at >= 0; at = text.IndexOf(call, at + call.Length, StringComparison.Ordinal))
                    if (!SourceText.StandsAlone(text, at)) problems.Add(where + ": " + call + " stands behind the line above it");
        }
        Assert.True(problems.Count == 0, string.Join("; ", problems));
        Assert.Equal(3, app.Split("FollowAlertTimer();").Length - 1);
        // After a profile switch the new profile's hotkeys are registered behind both, as they were.
        Assert.True(blocks[0].Text.IndexOf("FollowAlertTimer();", StringComparison.Ordinal) < blocks[0].Text.IndexOf("_hotkeyService?.RegisterFromSettings(", StringComparison.Ordinal));
    }
}
