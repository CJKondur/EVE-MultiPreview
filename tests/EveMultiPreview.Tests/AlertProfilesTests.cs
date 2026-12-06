using System.Collections.Generic;
using System.IO;
using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #31: a group can have its own choice of which events are on. The rule (whose alert is it, and is
/// it on for them), the one gate every alert passes, and what the log monitor must raise for it.</summary>
public class AlertProfilesTests
{
    private const string A = "Fixture Alpha", B = "Fixture Bravo Two", C = "Fixture Charlie", D = "Fixture Delta";

    private static AppSettings Settings() => new();

    private static void Colour(AppSettings s, string name, params string[] members) =>
        s.ThumbnailGroups.Add(new ThumbnailGroup { Name = name, Color = "#00FF00", Members = members.ToList() });

    private static void Keys(AppSettings s, string name, params string[] members) =>
        s.HotkeyGroups[name] = new HotkeyGroup { Characters = members.ToList() };

    private static string Choices(params (string Group, string Event, bool On)[] choices)
    {
        string text = "";
        foreach (var (group, evt, on) in choices) text = GroupAlertChoices.Set(text, group, evt, on);
        return text;
    }

    private static AlertProfiles Published(AppSettings s, string choices)
    {
        var profiles = new AlertProfiles();
        profiles.Publish(s, choices);
        return profiles;
    }

    // ── the rule ─────────────────────────────────────────────────────────────

    /// <summary>What every player has until they make a group choice: no picture is built, everything is "on" as
    /// far as the gate goes (the log monitor does not raise what is off for everyone), and the log monitor is handed
    /// the settings' own table.</summary>
    [Fact]
    public void WithNoGroupChoice_TheGateLetsEverythingThrough_AndTheLogMonitorGetsTheSettingsOwnTable()
    {
        var s = Settings();
        Colour(s, "Miners", A, B);
        s.EnabledAlertTypes["attack"] = false;
        foreach (var none in new[] { "", null, "   ", "{}", "not json" })
        {
            var profiles = Published(s, none!);
            Assert.False(profiles.Any);
            Assert.True(profiles.IsOn(A, "attack"));
            Assert.True(profiles.IsOn("", "anything"));
            Assert.False(profiles.OnForSomeone("attack"));
            Assert.Null(AlertProfiles.MonitorSet(s, none));
        }
        Assert.False(new AlertProfiles().Any);                           // before anything was published
        Assert.True(new AlertProfiles().IsOn(A, "attack"));
    }

    [Fact]
    public void AGroupsChoice_CountsForItsMembers_AndEveryoneElseHasTheSwitchForEveryone()
    {
        var s = Settings();
        Colour(s, "Miners", A, B);
        s.EnabledAlertTypes["mine_cargo_full"] = false;                  // off for everyone
        var profiles = Published(s, Choices(("Miners", "mine_cargo_full", true), ("Miners", "attack", false)));
        Assert.True(profiles.Any);

        Assert.True(profiles.IsOn(A, "mine_cargo_full"));                // switched on for the miners
        Assert.True(profiles.IsOn(B.ToUpperInvariant(), "mine_cargo_full"));   // whatever the case of the name
        Assert.False(profiles.IsOn(C, "mine_cargo_full"));               // not for a character in no group
        Assert.False(profiles.IsOn(A, "attack"));                        // switched off for the miners
        Assert.True(profiles.IsOn(C, "attack"));
        Assert.True(profiles.IsOn(A, "decloak"));                        // no choice: as everyone
        Assert.True(profiles.OnForSomeone("mine_cargo_full"));
        Assert.False(profiles.OnForSomeone("attack"));
    }

    /// <summary>Review Focus 2: a character in two groups (the owner's decision: ON WINS). For each event one "on"
    /// among its groups is enough; an "off" holds only while none of them says "on"; a group that says nothing about
    /// the event counts for nothing; and where none of them chose, the switch for everyone decides. Which of the
    /// groups comes first on the Groups page changes no answer.</summary>
    [Fact]
    public void ACharacterInTwoGroups_GetsAnEventWhenOneOfThemSaysOn_WhateverTheirOrder()
    {
        foreach (bool minersFirst in new[] { true, false })
        {
            var s = Settings();
            if (minersFirst) { Colour(s, "Miners", A, B); Colour(s, "Fleet", A, C); }
            else { Colour(s, "Fleet", A, C); Colour(s, "Miners", A, B); }
            Assert.Equal(minersFirst ? "Miners" : "Fleet", MergedGroups.Build(s)[0].Name);
            s.EnabledAlertTypes["mine_cargo_full"] = false;                  // off for everyone
            var choices = Choices(("Miners", "attack", false), ("Fleet", "attack", true),              // they disagree
                ("Fleet", "decloak", false),                                                            // only one of them chose
                ("Miners", "warp_scramble", false), ("Fleet", "warp_scramble", false),                  // both say off
                ("Miners", "mine_cargo_full", true));                                                   // on, where it is off for everyone
            var profiles = Published(s, choices);

            Assert.True(profiles.IsOn(A, "attack"), "they disagree: on");
            Assert.False(profiles.IsOn(B, "attack"));                        // only a miner: the miners' off
            Assert.True(profiles.IsOn(C, "attack"));
            Assert.False(profiles.IsOn(A, "decloak"));                       // only Fleet chose: Fleet decides
            Assert.True(profiles.IsOn(B, "decloak"));
            Assert.False(profiles.IsOn(A, "warp_scramble"));                 // none of them says on
            Assert.True(profiles.IsOn(A, "mine_cargo_full"));
            Assert.False(profiles.IsOn(C, "mine_cargo_full"));               // Fleet says nothing about it: as everyone
            Assert.True(profiles.IsOn(D, "attack"));                         // in no group
        }
    }

    /// <summary>The whole rule as the review's table of 72 rows: the switch for everyone, the groups the character is
    /// in, and what each of two groups says about the event. An alert happens when one of the character's groups says
    /// "on"; else not when one of them says "off"; else as the switch for everyone says. The log monitor raises the
    /// event at all when it is on for everyone or some group that counts says "on", wherever that group stands.</summary>
    [Fact]
    public void TheRule_AsATable()
    {
        var says = new bool?[] { null, true, false };
        int rows = 0;
        foreach (bool everyone in new[] { true, false })
            foreach (var (inFirst, inSecond) in new[] { (false, false), (true, false), (false, true), (true, true) })
                foreach (var first in says)
                    foreach (var second in says)
                    {
                        var s = Settings();
                        s.EnabledAlertTypes["attack"] = everyone;
                        Colour(s, "First", inFirst ? new[] { B, A } : new[] { B });      // Bravo keeps the group counting
                        Keys(s, "Second", inSecond ? new[] { C, A } : new[] { C });
                        string choices = "";
                        if (first != null) choices = GroupAlertChoices.Set(choices, "First", "attack", first);
                        if (second != null) choices = GroupAlertChoices.Set(choices, "Second", "attack", second);
                        var profiles = Published(s, choices);

                        var theirs = new List<bool>();
                        if (inFirst && first != null) theirs.Add(first.Value);
                        if (inSecond && second != null) theirs.Add(second.Value);
                        bool happens = theirs.Contains(true) || (!theirs.Contains(false) && everyone);
                        bool raised = everyone || first == true || second == true;
                        string row = $"everyone {everyone}, in the first {inFirst}, in the second {inSecond}, the first says {first?.ToString() ?? "-"}, the second says {second?.ToString() ?? "-"}";
                        Assert.True(raised == (AlertProfiles.MonitorSet(s, choices) ?? s.EnabledAlertTypes)["attack"], "raised: " + row);
                        Assert.True(happens == (raised && profiles.IsOn(A, "attack")), "happens: " + row);
                        rows++;
                    }
        Assert.Equal(72, rows);
    }

    /// <summary>The story the review told. Fleet says "on", Miners says "off", one character is in both, and both are
    /// groups with keys only. Giving Miners a colour moves it in front of Fleet on the Groups page. The choices text
    /// is the same before and after, and so is every answer: picking a colour silences nothing.</summary>
    [Fact]
    public void GivingAGroupAColour_ChangesNoAnswer()
    {
        var s = Settings();
        Keys(s, "Fleet", A, C);
        Keys(s, "Miners", A, B);
        var choices = Choices(("Fleet", "attack", true), ("Miners", "attack", false), ("Miners", "decloak", false));
        string[] who = { A, B, C, D }, events = { "attack", "decloak", "warp_scramble" };
        List<bool> Answers()
        {
            var profiles = Published(s, choices);
            return who.SelectMany(c => events.Select(e => profiles.IsOn(c, e))).ToList();
        }
        var before = Answers();
        Assert.Equal(new[] { "Fleet", "Miners" }, MergedGroups.Build(s).Select(g => g.Name));
        Assert.True(before[0]);                                              // Alpha, under attack: on

        MergedGroups.SetColor(s, MergedGroups.Build(s).Single(g => g.Name == "Miners"), "#00FF00");
        Assert.Equal(new[] { "Miners", "Fleet" }, MergedGroups.Build(s).Select(g => g.Name));   // the colour moved it to the front
        Assert.Equal(before, Answers());
    }

    /// <summary>What the editor is told about a group (T7-m5, T8-I1): which of its members get, for which event,
    /// something other than the group's own row says, what they get, and which group decides that. A member whose
    /// "off" does not hold because another of its groups says "on"; a member whose "as everyone" is decided by another
    /// group's choice. Only where the two really differ; the deciding group may stand before or behind this one.</summary>
    [Fact]
    public void Overridden_NamesTheMemberTheEventWhatItGets_AndTheGroupThatDecides()
    {
        var s = Settings();
        Colour(s, "Miners", A, B);                                           // first on the page
        Keys(s, "Fleet", A.ToUpperInvariant(), C);                           // the same character, spelt in capitals
        s.EnabledAlertTypes["mine_cargo_full"] = false;                      // off for everyone

        // Miners says "off" and Fleet says "on": the character in both gets it, and Fleet (behind Miners) decides.
        var disagree = Choices(("Miners", "attack", false), ("Fleet", "attack", true));
        Assert.Equal(new[] { (A, "attack", true, "Fleet") }, Differences(s, disagree, "Miners"));
        Assert.Empty(Differences(s, disagree, "Fleet"));                     // Fleet's "on" holds for every member of Fleet

        // Fleet chose nothing: its row says "as everyone" (on), and its member who is a miner too gets the miners' "off".
        var oneChose = Choices(("Miners", "attack", false));
        Assert.Equal(new[] { (A.ToUpperInvariant(), "attack", false, "Miners") }, Differences(s, oneChose, "Fleet"));
        Assert.Empty(Differences(s, oneChose, "Miners"));

        // "As everyone" that is off, where another group says "on".
        Assert.Equal(new[] { (A, "mine_cargo_full", true, "Fleet") }, Differences(s, Choices(("Fleet", "mine_cargo_full", true)), "Miners"));

        // Several events come in the order of the Events page; of several groups that say the same, the first on the page is named.
        Keys(s, "Scouts", A);
        var several = Choices(("Miners", "decloak", false), ("Miners", "attack", false), ("Scouts", "decloak", true), ("Fleet", "decloak", true),
            ("Fleet", "attack", true), ("Scouts", "custom:ab12cd34", false));
        Assert.Equal(new[] { (A, "attack", true, "Fleet"), (A, "decloak", true, "Fleet"), (A, "custom:ab12cd34", false, "Scouts") },
            Differences(s, several, "Miners"));

        // No difference, no line.
        Assert.Empty(Differences(s, Choices(("Miners", "attack", false), ("Fleet", "attack", false)), "Miners"));   // both say off
        Assert.Empty(Differences(s, Choices(("Fleet", "attack", true)), "Miners"));                 // "on", as everyone has it
        Assert.Empty(Differences(s, Choices(("Fleet", "mine_cargo_full", false)), "Miners"));       // "off", as everyone has it
        Assert.Empty(Differences(s, Choices(("Miners", "attack", true), ("Fleet", "attack", false)), "Miners"));    // this group's "on" holds
        Assert.Empty(Differences(s, disagree, "No such group"));
        Assert.Empty(Differences(s, "", "Miners"));
        Assert.Empty(Differences(s, "not json", "Miners"));
    }

    private static (string Member, string Event, bool On, string Group)[] Differences(AppSettings s, string choices, string group) =>
        AlertProfiles.Overridden(s, choices, group).ToArray();

    /// <summary>The same answer with the choices the settings hold, which is what the editor asks.</summary>
    [Fact]
    public void Overridden_ReadsTheChoicesTheSettingsHold()
    {
        var s = Settings();
        Colour(s, "Miners", A, B);
        Keys(s, "Fleet", A, C);
        s.GroupAlertProfiles = Choices(("Miners", "attack", false), ("Fleet", "attack", true));
        var differs = Assert.Single(AlertProfiles.Overridden(s, "Miners"));
        Assert.Equal((A, "attack", true, "Fleet"), (differs.Member, differs.Event, differs.On, differs.Group));
    }

    /// <summary>T8-m5 (the text's half): an event that is gone for good takes every group's choice about it along.</summary>
    [Fact]
    public void AnEventThatIsGone_IsForgottenInEveryGroup()
    {
        var text = Choices(("Miners", "custom:ab12cd34", false), ("Miners", "attack", false), ("Fleet", "custom:ab12cd34", false), ("Scouts", "decloak", true));
        var read = GroupAlertChoices.Read(GroupAlertChoices.ForgetEvent(text, "custom:ab12cd34"));
        Assert.Equal(new[] { "Miners", "Scouts" }, read.Keys.OrderBy(k => k, StringComparer.Ordinal));   // Fleet had no other choice
        Assert.Equal(new[] { "attack" }, read["Miners"].Keys);
        Assert.Equal(text, GroupAlertChoices.ForgetEvent(text, "custom:ffffffff"));       // no group chose about it: nothing changes
        Assert.Equal("", GroupAlertChoices.ForgetEvent(null, null!));
        Assert.Equal("", GroupAlertChoices.ForgetEvent(Choices(("Miners", "attack", false)), "attack"));
    }

    [Fact]
    public void LeftBehind_IsOffUnlessSwitchedOn_AndAGroupCanSwitchItOnOrOff()
    {
        var s = Settings();
        Colour(s, "Pack", A, B, C);
        var on = Published(s, Choices(("Pack", StragglerWatch.EventKey, true)));
        Assert.True(on.IsOn(A, StragglerWatch.EventKey));
        Assert.False(on.IsOn(D, StragglerWatch.EventKey));               // off for everyone: a missing key is off for this event
        Assert.True(on.OnForSomeone(StragglerWatch.EventKey));

        s.EnabledAlertTypes[StragglerWatch.EventKey] = true;
        var off = Published(s, Choices(("Pack", StragglerWatch.EventKey, false)));
        Assert.False(off.IsOn(A, StragglerWatch.EventKey));
        Assert.True(off.IsOn(D, StragglerWatch.EventKey));
    }

    /// <summary>A choice counts only while its group is there and has a member: the choices of a deleted group, of
    /// an emptied one, and of a name no group has do nothing.</summary>
    [Fact]
    public void TheChoicesOfAGroupThatIsGoneOrEmpty_DoNothing()
    {
        var s = Settings();
        Colour(s, "Empty");
        Colour(s, "Miners", A);
        var choices = Choices(("Empty", "attack", false), ("Deleted", "attack", false), ("Miners", "decloak", false));
        var profiles = Published(s, choices);
        Assert.True(profiles.IsOn(A, "attack"));
        Assert.False(profiles.IsOn(A, "decloak"));

        var onlyGone = Published(s, Choices(("Empty", "attack", false), ("Deleted", "attack", false)));
        Assert.False(onlyGone.Any);
        Assert.Null(AlertProfiles.MonitorSet(s, Choices(("Deleted", "attack", true))));
    }

    [Fact]
    public void ACustomRule_CanBeSwitchedOffForAGroup_AndAnEventNobodyKnowsIsOn()
    {
        var s = Settings();
        Colour(s, "Miners", A);
        var profiles = Published(s, Choices(("Miners", "custom:ab12cd34", false)));
        Assert.False(profiles.IsOn(A, "custom:ab12cd34"));
        Assert.True(profiles.IsOn(B, "custom:ab12cd34"));
        Assert.True(profiles.IsOn(A, "custom:ffffffff"));
        Assert.True(profiles.IsOn(A, "an event of a later version"));
    }

    /// <summary>What the log monitor may raise: what is on for everyone, and what a group with a member switches
    /// on. Entries the settings hold for other keys are handed on as they are.</summary>
    [Fact]
    public void TheLogMonitor_RaisesWhatIsOnForEveryone_OrForSomeGroup()
    {
        var s = Settings();
        Colour(s, "Miners", A);
        Colour(s, "Fleet", B);                                           // a later group is heard as the first one is
        Keys(s, "Scouts", C);
        s.EnabledAlertTypes["attack"] = false;
        s.EnabledAlertTypes["mine_cargo_full"] = false;
        s.EnabledAlertTypes["mine_crystal_broken"] = false;
        s.EnabledAlertTypes["fleet_invite"] = false;
        s.EnabledAlertTypes["convo_request"] = false;
        s.EnabledAlertTypes["something else"] = false;
        var set = AlertProfiles.MonitorSet(s, Choices(("Miners", "mine_cargo_full", true), ("Miners", "decloak", false),
            ("Fleet", "mine_crystal_broken", true), ("Scouts", "fleet_invite", true), ("Scouts", "convo_request", false)))!;
        Assert.True(set["mine_cargo_full"]);                             // a group wants it
        Assert.True(set["mine_crystal_broken"]);                         // the second group wants it
        Assert.True(set["fleet_invite"]);                                // and the third
        Assert.False(set["attack"]);                                     // nobody does
        Assert.False(set["convo_request"]);                              // a group's "off" asks for nothing
        Assert.True(set["decloak"]);                                     // on for everyone; the miners' "off" is the gate's business
        Assert.False(set["something else"]);
        Assert.False(set[StragglerWatch.EventKey]);
        Assert.NotSame(s.EnabledAlertTypes, set);
        Assert.False(s.EnabledAlertTypes["mine_cargo_full"]);            // the settings are not changed
        foreach (var e in AlertEvents.Listed) Assert.True(set.ContainsKey(e.Key), e.Key);
    }

    /// <summary>For what follows an alert that was shown (the repeats): is its event still on for that character?
    /// Without group choices that is the old question; with them, the gate's.</summary>
    [Fact]
    public void StillOn_IsTheOldQuestionWithoutGroupChoices_AndTheGatesWithThem()
    {
        var s = Settings();
        Colour(s, "Miners", A);
        s.EnabledAlertTypes["attack"] = false;
        var none = Published(s, "");
        Assert.False(none.StillOn(s, A, "attack"));
        Assert.True(none.StillOn(s, A, "decloak"));

        var some = Published(s, Choices(("Miners", "attack", true), ("Miners", "decloak", false)));
        Assert.True(some.StillOn(s, A, "attack"));                       // off for everyone, on for the miners
        Assert.False(some.StillOn(s, B, "attack"));
        Assert.False(some.StillOn(s, A, "decloak"));
        Assert.False(some.StillOn(s, A, "custom:ab12cd34"));             // a rule that is not there any more
        try
        {
            CustomAlertTypes.Publish(new[]
            {
                new CustomAlertRule { Id = "ab12cd34", Name = "Fixture rule", Enabled = false, Pattern = "cyno" },
                new CustomAlertRule { Id = "ef56ab78", Name = "Fixture rule two", Enabled = true, Pattern = "bubble" },
            });
            Assert.False(some.StillOn(s, A, "custom:ab12cd34"));         // a rule that is there, but switched off
            Assert.True(some.StillOn(s, A, "custom:ef56ab78"));          // a rule that is there and on
        }
        finally { CustomAlertTypes.Publish(Array.Empty<CustomAlertRule>()); }
    }

    // ── the choices as text ──────────────────────────────────────────────────

    [Fact]
    public void TheChoices_AreOneLineOfText_SetClearedRenamedAndForgotten()
    {
        var text = Choices(("Miners", "attack", false), ("Miners", "mine_cargo_full", true), ("Fleet \"A\" & <B>", "decloak", false));
        Assert.DoesNotContain("\n", text);
        var read = GroupAlertChoices.Read(text);
        Assert.Equal(new[] { "Fleet \"A\" & <B>", "Miners" }, read.Keys.OrderBy(k => k, StringComparer.Ordinal));
        Assert.Equal(new Dictionary<string, bool> { ["attack"] = false, ["mine_cargo_full"] = true }, read["Miners"]);

        var cleared = GroupAlertChoices.Set(text, "Miners", "attack", null);              // back to "as everyone"
        Assert.Equal(new[] { "mine_cargo_full" }, GroupAlertChoices.Read(cleared)["Miners"].Keys);
        Assert.False(GroupAlertChoices.Read(GroupAlertChoices.Set(cleared, "Miners", "mine_cargo_full", null)).ContainsKey("Miners"));

        var renamed = GroupAlertChoices.Rename(text, "Miners", "Ore");
        Assert.Equal(2, GroupAlertChoices.Read(renamed)["Ore"].Count);
        Assert.False(GroupAlertChoices.Read(renamed).ContainsKey("Miners"));
        // A name that an older, deleted group left choices under is not inherited by the group that takes the name.
        var taken = GroupAlertChoices.Rename(Choices(("Old", "attack", false), ("New", "decloak", false)), "Old", "New");
        Assert.Equal(new[] { "attack" }, GroupAlertChoices.Read(taken)["New"].Keys);
        Assert.Equal(text, GroupAlertChoices.Rename(text, "No such group", "Ore"));

        Assert.Equal("", GroupAlertChoices.Forget(Choices(("Miners", "attack", false)), "Miners"));
        Assert.Equal("", GroupAlertChoices.Set("", "Miners", "attack", null));
        Assert.Equal("", GroupAlertChoices.Set("", "", "attack", true));                  // a group has a name
    }

    /// <summary>T7-I3: a group that takes a name never inherits what an earlier group left under it, also when the
    /// renamed group has no choices of its own.</summary>
    [Fact]
    public void ARenamedGroup_NeverInheritsWhatWasLeftUnderItsNewName()
    {
        var left = Choices(("Old", "attack", false), ("Other", "decloak", true));
        var renamed = GroupAlertChoices.Rename(left, "Fresh", "Old");                     // Fresh has no choices
        Assert.Equal(new[] { "Other" }, GroupAlertChoices.Read(renamed).Keys);
        Assert.Equal(left, GroupAlertChoices.Rename(left, "Old", "Old"));                 // to its own name: nothing happens
        Assert.Equal(left, GroupAlertChoices.Rename(left, "No such group", "Nor this"));
        // An "on" moves as an "off" does.
        Assert.Equal(new Dictionary<string, bool> { ["decloak"] = true }, GroupAlertChoices.Read(GroupAlertChoices.Rename(left, "Other", "Old"))["Old"]);
        // A name that can hold no choices takes none, and none stays behind under the old name.
        foreach (var unusable in new[] { "", new string('n', GroupAlertChoices.MaxName + 1) })
            Assert.Equal(new[] { "Other" }, GroupAlertChoices.Read(GroupAlertChoices.Rename(left, "Old", unusable)).Keys);
        Assert.True(GroupAlertChoices.Read(GroupAlertChoices.Rename(left, "Old", new string('n', GroupAlertChoices.MaxName))).ContainsKey(new string('n', GroupAlertChoices.MaxName)));
    }

    // T7-m1: the text has limits (its length, the groups, the events of a group, the length of a name), and reading
    // stops at them. A change that would cross one is not made: the old text comes back, whole. A table that is full
    // never reads as empty, to be written over by the next choice. One test per limit.

    private static string LongKey(int i) => i.ToString("D3") + new string('k', GroupAlertChoices.MaxName - 3);

    /// <summary>One group as the choices text holds it, with so many events switched off, each key as long as a key may be.</summary>
    private static string GroupText(string name, int events) =>
        "\"" + name + "\":{" + string.Join(",", Enumerable.Range(0, events).Select(i => "\"" + LongKey(i) + "\":false")) + "}";

    [Fact]
    public void TheText_NeverGrowsPastTheLengthThatIsRead()
    {
        // Two groups whose choices fill the text almost to its end.
        var text = "{" + GroupText("A", 200) + "," + GroupText("B", 100) + "}";
        Assert.True(text.Length < GroupAlertChoices.MaxText);
        int made = 0;
        for (int i = 100; i < 200; i++)
        {
            var next = GroupAlertChoices.Set(text, "B", LongKey(i), false);
            if (next == text) break;                                                      // refused: nothing changed
            Assert.True(next.Length <= GroupAlertChoices.MaxText, "a text was written that is longer than a text may be");
            text = next;
            made++;
        }
        Assert.InRange(made, 1, 99);                                                      // some fitted, then one did not
        var read = GroupAlertChoices.Read(text);
        Assert.Equal((200, 100 + made), (read["A"].Count, read["B"].Count));              // and everything is still there
        Assert.Equal(text, GroupAlertChoices.Rename(text, "B", new string('n', GroupAlertChoices.MaxName)));   // a longer name would not fit either
        Assert.Equal(100 + made, GroupAlertChoices.Read(GroupAlertChoices.Rename(text, "B", "C"))["C"].Count);
    }

    [Fact]
    public void MoreGroupsThanAreRead_AreNotTaken()
    {
        string full = "";
        for (int i = 0; i < GroupAlertChoices.MaxGroups; i++) full = GroupAlertChoices.Set(full, $"Group {i:D3}", "attack", false);
        Assert.Equal(GroupAlertChoices.MaxGroups, GroupAlertChoices.Read(full).Count);
        Assert.Equal(full, GroupAlertChoices.Set(full, "Alpha", "attack", false));        // whatever its place in the alphabet
        Assert.Equal(full, GroupAlertChoices.Set(full, "Zulu", "attack", false));
        Assert.True(GroupAlertChoices.Read(GroupAlertChoices.Set(full, "Group 099", "decloak", false))["Group 099"].ContainsKey("decloak"));   // a group that is in it still changes
        Assert.Equal(GroupAlertChoices.MaxGroups - 1, GroupAlertChoices.Read(GroupAlertChoices.Forget(full, "Group 050")).Count);
    }

    [Fact]
    public void MoreEventsThanAreRead_AreNotTaken_AndReadingStopsThere()
    {
        Assert.Equal(GroupAlertChoices.MaxEvents, GroupAlertChoices.Read("{" + GroupText("A", GroupAlertChoices.MaxEvents + 50) + "}")["A"].Count);
        string events = "{" + GroupText("A", GroupAlertChoices.MaxEvents) + "}";
        Assert.Equal(GroupAlertChoices.MaxEvents, GroupAlertChoices.Read(events)["A"].Count);
        Assert.Equal(events, GroupAlertChoices.Set(events, "A", "attack", false));
        Assert.Equal(events, GroupAlertChoices.Set(events, "A", "zz", true));
        Assert.Equal(GroupAlertChoices.MaxEvents - 1, GroupAlertChoices.Read(GroupAlertChoices.Set(events, "A", LongKey(7), null))["A"].Count);   // one can still be taken away
    }

    [Fact]
    public void AGroupNameThatIsEmptyOrTooLong_HoldsNoChoices()
    {
        string longest = new string('n', GroupAlertChoices.MaxName), tooLong = longest + "n";
        Assert.Empty(GroupAlertChoices.Read("{\"" + tooLong + "\":{\"attack\":false}}"));  // a limit of reading
        Assert.Single(GroupAlertChoices.Read("{\"" + longest + "\":{\"attack\":false}}"));
        var one = Choices(("Miners", "attack", false));
        Assert.Equal(one, GroupAlertChoices.Set(one, tooLong, "attack", false));           // and so of writing
        Assert.Equal(one, GroupAlertChoices.Set(one, "", "attack", false));
        Assert.True(GroupAlertChoices.Read(GroupAlertChoices.Set(one, longest, "attack", true))[longest]["attack"]);
        Assert.Equal("", GroupAlertChoices.Set(null, null!, null!, true));                 // nothing where a name is expected
        Assert.Equal("", GroupAlertChoices.Rename(null, null!, null!));
        Assert.Equal("", GroupAlertChoices.Forget(null, null!));
    }

    [Fact]
    public void AnEventKeyThatIsEmptyOrTooLong_IsNoChoice()
    {
        string longest = new string('n', GroupAlertChoices.MaxName), tooLong = longest + "n";
        Assert.Empty(GroupAlertChoices.Read("{\"Miners\":{\"" + tooLong + "\":false}}"));  // a limit of reading
        Assert.Single(GroupAlertChoices.Read("{\"Miners\":{\"" + longest + "\":false}}"));
        var one = Choices(("Miners", "attack", false));
        Assert.Equal(one, GroupAlertChoices.Set(one, "Miners", tooLong, false));           // and so of writing
        Assert.Equal(one, GroupAlertChoices.Set(one, "Miners", "", false));
        Assert.True(GroupAlertChoices.Read(GroupAlertChoices.Set(one, "Miners", longest, true))["Miners"][longest]);
    }

    /// <summary>Group names are compared exactly, as the Groups page compares them: choices under "miners" are not
    /// the choices of "Miners".</summary>
    [Fact]
    public void AGroupsName_IsComparedExactly()
    {
        var s = Settings();
        Colour(s, "Miners", A);
        var text = Choices(("miners", "attack", false));
        Assert.False(GroupAlertChoices.Read(text).ContainsKey("Miners"));
        Assert.False(Published(s, text).Any);
        Assert.Null(AlertProfiles.MonitorSet(s, text));
        Assert.Equal(2, GroupAlertChoices.Read(GroupAlertChoices.Set(text, "Miners", "attack", true)).Count);
    }

    /// <summary>T8-m10: the rest of the settings file writes a switch as 1 or 0, so a choice written that way is read
    /// as on or off. No other number is a choice.</summary>
    [Fact]
    public void ZeroAndOne_AreReadAsOffAndOn()
    {
        var read = GroupAlertChoices.Read("{\"Miners\":{\"attack\":0,\"decloak\":1,\"regroup\":2,\"follow_warp\":-1,\"fleet_invite\":0.5,\"convo_request\":\"1\",\"system_change\":1.0}}");
        Assert.Equal(new Dictionary<string, bool> { ["attack"] = false, ["decloak"] = true }, read["Miners"]);
        // The card's next change keeps them, written as it writes every choice.
        Assert.Equal("{\"Miners\":{\"attack\":false,\"decloak\":true,\"regroup\":false}}",
            GroupAlertChoices.Set("{\"Miners\":{\"attack\":0,\"decloak\":1}}", "Miners", "regroup", false));
    }

    /// <summary>Whatever the key holds, reading it never throws, and nothing but true or false (or 1 or 0) under a
    /// group's name is a choice.</summary>
    [Fact]
    public void AnythingThatIsNotTheChoicesText_IsNoChoice()
    {
        foreach (var bad in new[] { null, "", "[]", "5", "{\"Miners\":5}", "{\"Miners\":{\"attack\":\"no\"}}", "{\"Miners\":{\"attack\":2}}", "{\"Miners\":{\"attack\":null}}",
                     "{\"\":{\"attack\":false}}", "{\"Miners\":{\"\":false}}", "{\"Miners\":[false]}", "{\"Miners\":{\"attack\":false}", new string('x', 70000) })
            Assert.Empty(GroupAlertChoices.Read(bad));
        var tooLong = "{\"Miners\":{\"attack\":false}}" + new string(' ', GroupAlertChoices.MaxText);
        Assert.Empty(GroupAlertChoices.Read(tooLong));

        var many = "{" + string.Join(",", Enumerable.Range(0, 150).Select(i => $"\"g{i}\":{{\"attack\":false}}")) + "}";
        Assert.Equal(GroupAlertChoices.MaxGroups, GroupAlertChoices.Read(many).Count);
    }

    private static string Kept(string? text) =>
        string.Join(";", GroupAlertChoices.Read(text).OrderBy(g => g.Key, System.StringComparer.Ordinal)
            .SelectMany(g => g.Value.OrderBy(e => e.Key, System.StringComparer.Ordinal).Select(e => g.Key + "/" + e.Key + "=" + e.Value)));

    /// <summary>T7-I1, as Plan 25 (IDEAS P88) changed it: half a character in a name, as a file damaged by hand can
    /// hold it, written out as an escape. Only the entry with that name is lost: the other groups and the other
    /// events are kept, exactly, and nothing that reads the text throws. The next change that writes the text leaves
    /// the damaged entry out. The half itself, as .NET can't take such a text at all, is still no choices, and
    /// nothing of it is kept. The two halves are made here, in code.</summary>
    [Fact]
    public void ANameWithHalfACharacter_LosesOnlyItsOwnEntry_AndNothingThrows()
    {
        string half = ((char)0xD83D).ToString();                                          // the first half of a two-part character, alone
        string escaped = "\\" + "u" + "D83D";                                             // the same, as JSON writes it out
        var damaged = new (string Text, string Kept, bool AttackOffForA, string Next, string Forgotten)[]
        {
            // in a group's name, after, before and between good groups
            ("{\"Miners\":{\"attack\":false},\"M" + escaped + "\":{\"attack\":false}}", "Miners/attack=False", true,
                "{\"Miners\":{\"attack\":false,\"decloak\":true}}", ""),
            ("{\"M" + escaped + "\":{\"decloak\":true},\"Miners\":{\"attack\":false}}", "Miners/attack=False", true,
                "{\"Miners\":{\"attack\":false,\"decloak\":true}}", ""),
            ("{\"Miners\":{\"attack\":false},\"M" + escaped + "\":{\"attack\":false},\"Ore\":{\"decloak\":true}}", "Miners/attack=False;Ore/decloak=True", true,
                "{\"Miners\":{\"attack\":false,\"decloak\":true},\"Ore\":{\"decloak\":true}}", "{\"Ore\":{\"decloak\":true}}"),
            // in an event's key: the group's other events stay
            ("{\"Miners\":{\"attack\":false,\"x" + escaped + "\":false}}", "Miners/attack=False", true,
                "{\"Miners\":{\"attack\":false,\"decloak\":true}}", ""),
            ("{\"Miners\":{\"a\":true,\"x" + escaped + "\":false,\"b\":false}}", "Miners/a=True;Miners/b=False", false,
                "{\"Miners\":{\"a\":true,\"b\":false,\"decloak\":true}}", ""),
        };
        foreach (var (text, kept, attackOff, next, forgotten) in damaged)
        {
            Assert.Equal(kept, Kept(text));
            var s = Settings();
            Colour(s, "Miners", A);
            var profiles = Published(s, text);
            Assert.True(profiles.Any);
            Assert.NotNull(AlertProfiles.MonitorSet(s, text));
            Assert.Equal(!attackOff, profiles.IsOn(A, "attack"));                                      // the good entry counts
            Assert.True(profiles.IsOn(B, "attack"));                                                   // a character in no group: as everyone
            Assert.Empty(AlertProfiles.Overridden(s, text, "Miners"));
            Assert.Equal(next, GroupAlertChoices.Set(text, "Miners", "decloak", true));              // the next write leaves the damaged entry out
            Assert.Equal(forgotten, GroupAlertChoices.Forget(text, "Miners"));
        }

        // A rename is a write too: it leaves the damaged entry out (the text that was read, written again).
        Assert.Equal("{\"Ore\":{\"attack\":false}}", GroupAlertChoices.Rename(damaged[0].Text, "Miners", "Ore"));

        // The half as it is: .NET can't take the text, and nothing of it is kept (not the groups before the damaged name either).
        var texts = new[]
        {
            "{\"Miners\":{\"attack\":false},\"M" + half + "\":{\"attack\":false}}",         // in a group's name
            "{\"Miners\":{\"attack\":false,\"x" + half + "\":false}}",                      // in an event's key
        };
        foreach (var text in texts)
        {
            Assert.Empty(GroupAlertChoices.Read(text));
            var s = Settings();
            Colour(s, "Miners", A);
            var profiles = Published(s, text);
            Assert.False(profiles.Any);
            Assert.True(profiles.IsOn(A, "attack"));
            Assert.Null(AlertProfiles.MonitorSet(s, text));
            Assert.Empty(AlertProfiles.Overridden(s, text, "Miners"));
            Assert.Equal(text, GroupAlertChoices.Rename(text, "Miners", "Ore"));
            Assert.Equal(text, GroupAlertChoices.Forget(text, "Miners"));
        }
        // A name the card is handed with half a character can't be written as it is, so no choice is stored under it.
        var one = Choices(("Miners", "attack", false));
        Assert.Equal(one, GroupAlertChoices.Set(one, "M" + half, "attack", false));
        Assert.Equal(one, GroupAlertChoices.Set(one, "Miners", "x" + half, false));
    }

    /// <summary>T7-m2: nothing where a name is expected. A character without a name, an event without a key and a
    /// group with a member that is nothing never throw: an alert nobody can place happens.</summary>
    [Fact]
    public void NothingWhereANameIsExpected_NeverThrows()
    {
        var s = Settings();
        s.ThumbnailGroups.Add(new ThumbnailGroup { Name = "Miners", Color = "#00FF00", Members = new List<string> { null!, "", A } });
        s.EnabledAlertTypes["decloak"] = false;
        var profiles = Published(s, Choices(("Miners", "attack", false), ("Miners", "decloak", true)));   // a member that is nothing is skipped
        Assert.True(profiles.Any);
        Assert.False(profiles.IsOn(A, "attack"));
        foreach (var nobody in new[] { null, "" })
        {
            Assert.True(profiles.IsOn(nobody!, "attack"));                                // not a miner: as everyone
            Assert.False(profiles.IsOn(nobody!, "decloak"));
            Assert.False(profiles.StillOn(s, nobody!, "decloak"));
        }
        Assert.True(profiles.IsOn(A, null!));                                             // an event without a key: on
        Assert.True(profiles.IsOn(null!, null!));
        Assert.True(profiles.IsOn(A, ""));
        Assert.True(new AlertProfiles().IsOn(null!, null!));                              // and with no picture
        s.HotkeyGroups["Fleet"] = new HotkeyGroup { Characters = new List<string> { null!, A } };
        Assert.Equal(new[] { (A, "attack", true, "Fleet") }, Differences(s, Choices(("Miners", "attack", false), ("Fleet", "attack", true)), "Miners"));
        Assert.Empty(Differences(s, Choices(("Miners", "attack", false)), null!));
    }

    // ── the gate ─────────────────────────────────────────────────────────────

    /// <summary>Review Focus 2: an event that is off for a character is no alert for that character. Nothing is
    /// asked, shown or played, no further way is told, and the answer says so.</summary>
    [Fact]
    public void AnEventThatIsOffForACharacter_IsNoAlertAtAll()
    {
        var calls = new List<string>();
        var targets = new AlertTargets
        {
            IsOn = (who, type) => { calls.Add($"on? {who} {type}"); return who != A; },
            ActiveCharacters = () => { calls.Add("active?"); return new[] { A, B }; },
            IsMuted = _ => { calls.Add("muted?"); return false; },
            Flash = (_, _, _) => calls.Add("flash"),
            Sound = (_, _, _) => calls.Add("sound"),
            Ways = (_, _, _, _) => calls.Add("ways"),
        };
        Assert.Equal(AlertOutcome.Off, AlertDispatcher.Dispatch(new AppSettings(), targets, A, "attack", "critical"));
        Assert.Equal(new[] { "on? " + A + " attack" }, calls);           // asked first, and nothing after it

        calls.Clear();
        Assert.Equal(AlertOutcome.NoToast, AlertDispatcher.Dispatch(new AppSettings(), targets, B, "attack", "critical"));
        Assert.Equal(new[] { "on? " + B + " attack", "active?", "muted?", "flash", "sound", "ways" }, calls);

        // A dispatcher nobody told about groups lets everything through, as before.
        Assert.Equal(AlertOutcome.NoToast, AlertDispatcher.Dispatch(new AppSettings(), new AlertTargets { ActiveCharacters = () => new[] { A } }, A, "attack", "critical"));
    }

    /// <summary>"Off" is never written to the history: by the alert that MultiPreview raises itself, and (read) by
    /// the alerts of the log monitor.</summary>
    [Fact]
    public void AnAlertThatIsOff_IsNotWrittenToTheHistory()
    {
        using var dir = new TempDir();
        var at = new DateTime(2026, 10, 11, 12, 0, 0, DateTimeKind.Utc);
        using var history = new AlertHistory(dir.File("History"), new ErrorLog(() => dir.File("error_log.txt")), () => at, _ => true) { Enabled = true };
        bool on = false;
        var alerts = new StragglerAlerts(new StragglerWatch(), () => new AppSettings(), () => new[] { A }, _ => "Jita",
            new AlertTargets { ActiveCharacters = () => new[] { A }, IsOn = (_, _) => on }, history, _ => { });

        Assert.Equal(AlertOutcome.Off, alerts.Raise(at, A, StragglerWatch.EventKey, StragglerWatch.Severity, "Jita → Perimeter 3/4"));
        Assert.Empty(history.Recent());
        on = true;
        Assert.Equal(AlertOutcome.NoToast, alerts.Raise(at, A, StragglerWatch.EventKey, StragglerWatch.Severity, "Jita → Perimeter 3/4"));
        Assert.Single(history.Recent());

        // And the history itself keeps no entry whose outcome is "off", whoever hands it one (T7-m6): everything
        // that reads the history would show it as an alert that was shown.
        int told = 0;
        history.Added += _ => told++;
        history.Record(AlertHistory.Entry(at, B, "attack", "critical", "Jita", AlertOutcome.Off));
        Assert.Single(history.Recent());
        Assert.Equal(0, told);
        history.Record(AlertHistory.Entry(at, B, "attack", "critical", "Jita", AlertOutcome.Muted));
        Assert.Equal(2, history.Recent().Count);
        Assert.Equal(1, told);

        var app = File.ReadAllText(RepoPaths.File("App.xaml.cs"));
        Assert.Contains("if (outcome == AlertOutcome.Off) return;", app);
    }

    /// <summary>The gate is the first statement of Dispatch, before any line that names the character in a log.</summary>
    [Fact]
    public void TheGate_IsTheFirstThingTheDispatcherDoes()
    {
        var code = File.ReadAllText(RepoPaths.File("Services", "AlertDispatcher.cs")).Replace("\r\n", "\n");
        int dispatch = code.IndexOf("public static AlertOutcome Dispatch(", StringComparison.Ordinal);
        int gate = code.IndexOf("if (!to.IsOn(charName, alertType))", dispatch, StringComparison.Ordinal);
        int first = code.IndexOf("Debug.WriteLine(", dispatch, StringComparison.Ordinal);
        Assert.True(gate > dispatch && gate < first, "the gate comes before the first line that names the character");
    }

    /// <summary>T7-m7: an alert that is off leaves one line in the alerts debug log, so that "why did nothing happen"
    /// has an answer. The line names the event and no character.</summary>
    [Fact]
    public void TheDebugLineOfAnAlertThatIsOff_IsWritten_AndNamesNoCharacter()
    {
        using var dir = new TempDir();
        var folder = AppPaths.ConfigDir;
        var settings = DiagnosticsService.GlobalSettings;
        try
        {
            AppPaths.Use(dir.Path);
            DiagnosticsService.Initialize();
            DiagnosticsService.GlobalSettings = new AppSettings { EnableDebugLogging_Alerts = true };
            var targets = new AlertTargets { IsOn = (_, _) => false, ActiveCharacters = () => new[] { A } };
            Assert.Equal(AlertOutcome.Off, AlertDispatcher.Dispatch(new AppSettings(), targets, A, "mine_asteroid_depleted", "info"));

            var lines = File.ReadAllLines(Path.Combine(AppPaths.LogsDir, "debug_alerts.log"));
            var line = Assert.Single(lines, l => l.Contains("mine_asteroid_depleted"));
            Assert.Contains("OFF", line);
            Assert.All(lines, l => Assert.DoesNotContain("Fixture", l));
        }
        finally
        {
            DiagnosticsService.GlobalSettings = settings;
            AppPaths.Use(folder);
        }
    }
}
