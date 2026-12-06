using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #28 and P109: "Logi idle". A character of a group marked as logi has sent no remote repair for 20 s
/// while another of the player's own characters in the same system takes damage. The logs carry no fleet membership,
/// so the fleet is the player's own characters in the same system. The rule is pure (IdleLogi, a clock handed in); the
/// reader tests drive the real log monitor with two characters on real English lines of the fixtures. A group is
/// marked as logi by setting the event to on for it (the existing alerts-per-group text, no new key).</summary>
public class IdleLogiTests
{
    private static readonly DateTime T0 = new(2026, 10, 25, 0, 30, 0, DateTimeKind.Utc);
    private const string Logi = "Fixture Logi One", Other = "Fixture Logi Two", Tank = "Fixture Tank";

    private static DateTime At(double seconds) => T0 + TimeSpan.FromSeconds(seconds);

    private static string? Jita(string name) => "Jita";

    // ── the rule ─────────────────────────────────────────────

    [Fact]
    public void ALogiThatRepairsNothingWhileASameSystemCharacterIsHit_IsToldOnceAfterTwentySeconds_ThenAfterItsQuietTime()
    {
        Assert.Equal((20, 30), (IdleLogi.IdleSeconds, IdleLogi.QuietSeconds));
        var rule = new IdleLogi();
        var told = new List<string>();
        for (int s = 0; s <= 60; s++)
            told.AddRange(rule.Hit(Tank, At(s), new[] { Logi }, Jita).Select(n => s + " s: " + n));
        Assert.Equal(new[] { "20 s: " + Logi, "50 s: " + Logi }, told);
    }

    [Fact]
    public void ALogiThatKeepsRepairing_IsNeverTold_AndOneThatStopsIsToldTwentySecondsAfterItsLastRepair()
    {
        var rule = new IdleLogi();
        for (int s = 0; s <= 100; s++)
        {
            if (s % 5 == 0 && s <= 60) rule.Repaired(Logi, At(s));
            var told = rule.Hit(Tank, At(s), new[] { Logi }, Jita);
            if (s < 80) Assert.Empty(told);                      // the last repair was at 60 s
            else if (s == 80) Assert.Equal(new[] { Logi }, told);
        }
    }

    [Fact]
    public void OnlyTheIdleLogiIsTold_NotOneThatRepairs_NorTheDamagedCharacterItself_NorOneInAnotherSystem()
    {
        var rule = new IdleLogi();
        string? Where(string name) => name == "Fixture Far Away" ? "Amarr" : "Jita";
        var logis = new[] { Logi, Other, Tank, "Fixture Far Away" };
        var told = new List<string>();
        for (int s = 0; s <= 25; s++)
        {
            rule.Repaired(Other, At(s));
            told.AddRange(rule.Hit(Tank, At(s), logis, Where));
        }
        Assert.Equal(new[] { Logi }, told);                      // Other repairs, Tank is the one hit, Far Away is elsewhere
    }

    [Fact]
    public void AnUnknownSystem_OfTheDamagedCharacterOrTheLogi_IsNowhere_SoNothingIsToldForIt()
    {
        var rule = new IdleLogi();
        for (int s = 0; s <= 40; s++)
        {
            Assert.Empty(rule.Hit(Tank, At(s), new[] { Logi }, name => name == Tank ? null : "Jita"));
            Assert.Empty(rule.Hit(Tank, At(s), new[] { Logi }, name => name == Logi ? "" : "Jita"));
            Assert.Empty(rule.Hit(Tank, At(s), new[] { Logi }, name => name == Tank ? "" : "Jita"));
        }
    }

    [Fact]
    public void APauseInTheDamage_BeginsANewFight_SoTheLogiGetsTwentySecondsAgain()
    {
        var rule = new IdleLogi();
        var logis = new[] { Logi };
        for (int s = 0; s < 10; s++) Assert.Empty(rule.Hit(Tank, At(s), logis, Jita));
        Assert.Empty(rule.Hit(Tank, At(45), logis, Jita));       // 36 s since the last hit: a new fight begins here
        Assert.Empty(rule.Hit(Tank, At(64), logis, Jita));
        Assert.Equal(new[] { Logi }, rule.Hit(Tank, At(65), logis, Jita));
    }

    [Fact]
    public void AHitExactlyTwentySecondsAfterThePreviousOne_IsTheSameFight_OneSecondMoreBeginsANewOne()
    {
        var logis = new[] { Logi };
        var same = new IdleLogi();
        Assert.Empty(same.Hit(Tank, At(0), logis, Jita));
        Assert.Equal(new[] { Logi }, same.Hit(Tank, At(20), logis, Jita));       // 20 s is not a longer pause: the fight began at 0 s
        var apart = new IdleLogi();
        Assert.Empty(apart.Hit(Tank, At(0), logis, Jita));
        Assert.Empty(apart.Hit(Tank, At(21), logis, Jita));                      // 21 s is: a new fight begins here
        Assert.Equal(new[] { Logi }, apart.Hit(Tank, At(41), logis, Jita));
    }

    [Fact]
    public void ARepairStampedAheadOfNow_ByAClockSetBack_IsNotTakenForAFreshRepair()
    {
        var rule = new IdleLogi();
        rule.Repaired(Logi, At(1000));
        var logis = new[] { Logi };
        for (int s = 0; s < 20; s++) Assert.Empty(rule.Hit(Tank, At(s), logis, Jita));
        Assert.Equal(new[] { Logi }, rule.Hit(Tank, At(20), logis, Jita));
        // And a fight whose own start lies ahead (the clock went back) begins again at now.
        Assert.Empty(rule.Hit(Tank, At(-100), logis, Jita));
    }

    [Fact]
    public void AnAlertStampedAheadOfNow_ByAClockSetBack_DoesNotKeepTheLogiQuiet()
    {
        var rule = new IdleLogi();
        var logis = new[] { Logi };
        for (int s = 0; s <= 20; s++) rule.Hit(Tank, At(1000 + s), logis, Jita);   // told at 1020 s
        for (int s = 0; s < 20; s++) Assert.Empty(rule.Hit(Tank, At(s), logis, Jita));
        Assert.Equal(new[] { Logi }, rule.Hit(Tank, At(20), logis, Jita));         // when in doubt, the player is told
    }

    [Fact]
    public void NoLogiAtAll_CostsNothing_AndNamesAreComparedWithoutCase()
    {
        var rule = new IdleLogi();
        for (int s = 0; s <= 25; s++) Assert.Empty(rule.Hit(Tank, At(s), Array.Empty<string>(), Jita));
        Assert.Empty(rule.Hit(Tank.ToUpperInvariant(), At(26), new[] { Tank }, Jita));   // the damaged one is never its own logi
    }

    // ── the groups ───────────────────────────────────────────

    private static AppSettings Groups(string choices, string group = "Logi", params string[] members)
    {
        var s = new AppSettings { GroupAlertProfiles = choices };
        s.ThumbnailGroups.Add(new ThumbnailGroup { Name = group, Color = "#00FF00", Members = members.ToList() });
        return s;
    }

    [Fact]
    public void AGroupIsMarkedByTheEventBeingOnForIt_AnOffOrNoWordMarksNobody_AndOnWinsAcrossGroups()
    {
        var on = GroupAlertChoices.Set("", "Logi", IdleLogi.EventKey, true);
        Assert.Equal(new[] { Logi, Other }.OrderBy(n => n), AlertProfiles.MembersSayingOn(Groups(on, "Logi", Logi, Other), IdleLogi.EventKey).OrderBy(n => n));
        Assert.Empty(AlertProfiles.MembersSayingOn(Groups(GroupAlertChoices.Set("", "Logi", IdleLogi.EventKey, false), "Logi", Logi), IdleLogi.EventKey));
        Assert.Empty(AlertProfiles.MembersSayingOn(Groups(GroupAlertChoices.Set("", "Logi", "attack", true), "Logi", Logi), IdleLogi.EventKey));   // a word about another event
        Assert.Empty(AlertProfiles.MembersSayingOn(Groups(on, "Logi"), IdleLogi.EventKey));                                                    // a group with no member
        Assert.Empty(AlertProfiles.MembersSayingOn(Groups(on, "Miners", Logi), IdleLogi.EventKey));                                            // another group's name
        Assert.Empty(AlertProfiles.MembersSayingOn(new AppSettings(), IdleLogi.EventKey));

        var s = Groups(GroupAlertChoices.Set(GroupAlertChoices.Set("", "Logi", IdleLogi.EventKey, true), "Miners", IdleLogi.EventKey, false), "Logi", Logi);
        s.ThumbnailGroups.Add(new ThumbnailGroup { Name = "Miners", Color = "#FF0000", Members = new List<string> { Logi, Tank } });
        Assert.Equal(new[] { Logi }, AlertProfiles.MembersSayingOn(s, IdleLogi.EventKey));                                                     // on wins; Tank's only group says off
    }

    [Fact]
    public void TheMarkNeedsNoNewKey_ItIsOneEntryOfTheGroupChoicesText()
    {
        var text = GroupAlertChoices.Set("", "Logi", IdleLogi.EventKey, true);
        Assert.Equal("{\"Logi\":{\"logi_idle\":true}}", text);
        Assert.True(GroupAlertChoices.Read(text)["Logi"][IdleLogi.EventKey]);
    }

    // ── the reader, two characters ───────────────────────────

    private static string Stamp => $"[ {LogFixtures.Timestamp} ] ";
    private static string Real(string shape) => LogFixtures.English.First(l => l.Shape == shape).Line;
    private static string NpcHit => Real("combat.hit.in.npc.weapon");
    private static string RepOutArmor => Real("combat.rep.out.armor");
    private static string RepOutCap => Real("combat.rep.out.cap");

    private static IEnumerable<string> Alerts(IEnumerable<string> raised) => raised.Where(t => t.StartsWith("alert:", StringComparison.Ordinal));

    /// <summary>The damaged character is the GoldenLog's own, in Jita. The logi is a second character with its own game log
    /// and Local log, in <c>logiSystem</c>. The groups and the switches are handed to the monitor as App hands them.</summary>
    private sealed class Pair : IDisposable
    {
        public readonly GoldenLog Golden = new(pveMode: true, chatBefore: Stamp + "EVE System > Channel changed to Local : Jita");
        public readonly ReaderClock Clock;
        public readonly string LogiGameLog;

        public Pair(string logiSystem, Dictionary<string, bool>? on, AppSettings? settings)
        {
            Clock = new ReaderClock(Golden);
            LogiGameLog = Path.Combine(Golden.GameFolder, "20260101_000100_9900000002.txt");
            File.WriteAllText(LogiGameLog,
                "------------------------------------------------------------\r\n  Gamelog\r\n" +
                $"  Listener: {Logi}\r\n  Session Started: 2026.01.01 00:01:00\r\n" +
                "------------------------------------------------------------\r\n", new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(Golden.ChatFolder, "Local_20260101_000100_9900000002.txt"),
                "\r\n\r\n\r\n\r\n        ---------------------------------------------------------------\r\n\r\n" +
                "          Channel ID:      local\r\n          Channel Name:    Local\r\n" +
                $"          Listener:        {Logi}\r\n          Session started: 2026.01.01 00:01:00\r\n" +
                "        ---------------------------------------------------------------\r\n\r\n" +
                "﻿" + Stamp + "EVE System > Channel changed to Local : " + logiSystem + "\r\n", Encoding.Unicode);
            Golden.Poll();
            if (settings != null) Golden.Monitor.SetSettings(settings);
            if (on != null) Golden.Monitor.SetEnabledAlertTypes(on);
            else if (settings != null) Golden.Monitor.SetEnabledAlertTypes(AlertProfiles.MonitorSet(settings) ?? settings.EnabledAlertTypes);
        }

        /// <summary>One second goes by with the damaged character hit once; the logi sends a repair first when asked to.</summary>
        public List<string> Second(string? logiLine = null)
        {
            if (logiLine != null) File.AppendAllText(LogiGameLog, logiLine + "\r\n", new UTF8Encoding(false));
            var raised = Alerts(Golden.Game(NpcHit)).ToList();
            Clock.Pass(1);
            return raised;
        }

        public void Dispose() => Golden.Dispose();
    }

    private static AppSettings Marked() => Groups(GroupAlertChoices.Set("", "Logi", IdleLogi.EventKey, true), "Logi", Logi);

    private static string Told => $"alert:{IdleLogi.EventKey}:{IdleLogi.Severity} for '{Logi}'";

    [Fact]
    public void AnIdleMarkedLogi_InTheSystemOfAHitCharacter_IsToldOnce_AndAgainAfterItsQuietTime()
    {
        using var pair = new Pair("Jita", null, Marked());
        var raised = new List<string>();
        for (int s = 0; s <= 60; s++) raised.AddRange(pair.Second().Select(a => s + " s: " + a));
        Assert.Equal(new[] { "20 s: " + Told, "50 s: " + Told }, raised);
    }

    [Fact]
    public void ALogiThatSendsRepairs_ArmorOrCapacitor_IsNeverTold_AndOneThatStops_IsTold20SecondsAfterTheLastOne()
    {
        foreach (var line in new[] { RepOutArmor, RepOutCap })
        {
            using var pair = new Pair("Jita", null, Marked());
            for (int s = 0; s <= 60; s++) Assert.Empty(pair.Second(line));
        }
        using var stops = new Pair("Jita", null, Marked());
        var raised = new List<string>();
        for (int s = 0; s <= 79; s++) raised.AddRange(stops.Second(s <= 30 ? RepOutArmor : null).Select(a => s + " s: " + a));
        Assert.Equal(new[] { "50 s: " + Told }, raised);
    }

    [Fact]
    public void ARepairTheLogiTakes_IsNoRepairItSends()
    {
        using var pair = new Pair("Jita", null, Marked());
        var raised = new List<string>();
        for (int s = 0; s <= 25; s++) raised.AddRange(pair.Second(Real("combat.rep.in.armor")).Select(a => s + " s: " + a));
        Assert.Equal(new[] { "20 s: " + Told }, raised);
    }

    [Fact]
    public void ARepairLineTheReaderCannotRead_FromAMarkedLogi_CountsAsRepairing_SoNeverAFalseAlert_AndStillStopsCounting()
    {
        // A client language without these phrases: the line is yellow like a repair but matches no pattern, so its direction is unknown.
        var unreadable = RepOutArmor.Replace("remote armor repaired to", "an unreadable repair phrase to");
        Assert.DoesNotContain("remote armor repaired", unreadable);
        Assert.Contains("0xffccff66", unreadable);
        using var pair = new Pair("Jita", null, Marked());
        var raised = new List<string>();
        for (int s = 0; s <= 79; s++) raised.AddRange(pair.Second(s <= 30 ? unreadable : null).Select(a => s + " s: " + a));
        Assert.Equal(new[] { "50 s: " + Told }, raised);                         // quiet while the lines came (to 30 s), told 20 s after the last
    }

    [Fact]
    public void WhenTheHitCharacterIsInAnotherSystem_NobodyIsTold_AndWhenTheLogiMovesIn_TheNextHitsDo()
    {
        using var pair = new Pair("Amarr", null, Marked());
        for (int s = 0; s <= 40; s++) Assert.Empty(pair.Second());
        File.AppendAllText(Path.Combine(pair.Golden.ChatFolder, "Local_20260101_000100_9900000002.txt"),
            "﻿" + Stamp + "EVE System > Channel changed to Local : Jita\r\n", new UnicodeEncoding(bigEndian: false, byteOrderMark: false));
        pair.Golden.Poll();
        var raised = new List<string>();
        for (int s = 0; s <= 25; s++) raised.AddRange(pair.Second());
        Assert.Equal(new[] { Told }, raised);
    }

    [Fact]
    public void ItIsOffUntilSwitchedOn_AFalseOrForeignKeyKeepsItOff_AndSwitchedOffAgainStops()
    {
        Assert.False(AlertFields.IsOn(new AppSettings(), IdleLogi.EventKey));
        foreach (var on in new Dictionary<string, bool>?[] { new(), new() { ["attack"] = true }, new() { [IdleLogi.EventKey] = false } })
        {
            using var pair = new Pair("Jita", on, Marked());
            for (int s = 0; s <= 40; s++) Assert.Empty(pair.Second());
        }
        using var live = new Pair("Jita", null, Marked());
        for (int s = 0; s < 20; s++) live.Second();
        live.Golden.Monitor.SetEnabledAlertTypes(new() { [IdleLogi.EventKey] = false });
        Assert.Empty(live.Second());
        live.Golden.Monitor.SetEnabledAlertTypes(AlertProfiles.MonitorSet(Marked())!);
        Assert.Equal(new[] { Told }, live.Second());
    }

    [Fact]
    public void TheEventOnForEveryone_MarksNoLogi_AndACharacterOutsideTheMarkedGroupIsNeverTold()
    {
        // The switch for everyone alone: no group is marked.
        using (var everyone = new Pair("Jita", new() { [IdleLogi.EventKey] = true }, new AppSettings()))
            for (int s = 0; s <= 40; s++) Assert.Empty(everyone.Second());
        // A group is marked, but it does not hold the character (it holds the damaged one), or the group says off.
        foreach (var settings in new[] { Groups(GroupAlertChoices.Set("", "Logi", IdleLogi.EventKey, true), "Logi", Other),
                                         Groups(GroupAlertChoices.Set("", "Logi", IdleLogi.EventKey, false), "Logi", Logi) })
        {
            using var pair = new Pair("Jita", new() { [IdleLogi.EventKey] = true }, settings);
            for (int s = 0; s <= 40; s++) Assert.Empty(pair.Second());
        }
    }

    [Fact]
    public void TheDamagedCharacterBeingTheMarkedLogiItself_RaisesNothing()
    {
        var settings = Groups(GroupAlertChoices.Set("", "Logi", IdleLogi.EventKey, true), "Logi", GoldenLog.Listener);
        using var pair = new Pair("Jita", null, settings);
        for (int s = 0; s <= 40; s++) Assert.Empty(pair.Second());
    }

    [Fact]
    public void TheGroupGate_CanStillSilenceTheLogi()
    {
        using var pair = new Pair("Jita", null, Marked());
        pair.Golden.Monitor.IsOnFor = (who, type) => !(who == Logi && type == IdleLogi.EventKey);
        for (int s = 0; s <= 40; s++) Assert.Empty(pair.Second());
    }

    [Fact]
    public void TheQuietTimeOfSettings_WhenLongerThanThirtySeconds_HoldsTheLogiQuietForThatLong()
    {
        using var pair = new Pair("Jita", null, Marked());
        pair.Golden.Monitor.SetCooldown(120);
        var raised = new List<string>();
        for (int s = 0; s <= 100; s++) raised.AddRange(pair.Second().Select(a => s + " s: " + a));
        Assert.Equal(new[] { "20 s: " + Told }, raised);                         // not again at 50 s: 120 s is longer than the rule's 30
    }

    [Fact]
    public void ALogiWhoseClientIsGone_IsNotPresent_SoNothingIsToldForIt_AndItIsAgainWhenItIsBack()
    {
        using var pair = new Pair("Jita", null, Marked());
        var asked = new List<string>();
        bool open = false;                                                       // the logi logged off: its log still says Jita
        pair.Golden.Monitor.CanReach = (who, type) => { asked.Add(who + ":" + type); return who != Logi || open; };
        for (int s = 0; s <= 40; s++) Assert.Empty(pair.Second());
        Assert.Contains(Logi + ":" + IdleLogi.EventKey, asked);
        Assert.DoesNotContain(asked, a => a.StartsWith(GoldenLog.Listener + ":", StringComparison.Ordinal));   // the hit character is live by the hit
        open = true;
        Assert.Equal(new[] { Told }, pair.Second());
    }

    // ── what the settings window says ────────────────────────

    [Fact]
    public void LogiIdleOnWithNoGroupMarked_SaysItWatchesNobody_OnTheGroupCardAndUnderTheEventTable() => Sta.Run(() =>
    {
        using var words = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        using var t = new TestSettings();
        var s = t.Service.Settings;
        s.ThumbnailGroups.Add(new ThumbnailGroup { Name = "Logi", Color = "#00FF00", Members = new List<string> { Logi } });
        var card = new GroupAlertsEditor(t.Ctx);
        var table = new EventTableEditor(t.Ctx);
        string line = words.Strings["L.S.GroupAlerts.LogiIdleNobody"];
        Assert.StartsWith("Logi idle", line);
        void Look(bool says, string why)
        {
            card.Refresh();
            table.ShowGroupsNote();
            Assert.Equal(says, card.SaysLogiIdleWatchesNobody);
            Assert.Equal(says ? line : "", table.LogiNote);
            Assert.Equal(says ? line : "", GroupAlertsEditor.LogiIdleNote(s));
            Assert.True(says == ShownLine(card, line), "card: " + why);
            Assert.True(says == ShownLine(table, line), "table: " + why);
        }

        Look(false, "off for everyone: no line");
        AlertFields.SetOn(s, IdleLogi.EventKey, true);
        Look(true, "on, and no group says on");
        s.GroupAlertProfiles = GroupAlertChoices.Set("", "Logi", IdleLogi.EventKey, false);
        Look(true, "a group that says off marks nobody");
        s.GroupAlertProfiles = GroupAlertChoices.Set("", "Logi", "attack", true);
        Look(true, "a word about another event marks nobody");
        s.GroupAlertProfiles = GroupAlertChoices.Set("", "Logi", IdleLogi.EventKey, true);
        Look(false, "a group says on: someone is watched");
        s.GroupAlertProfiles = "";
        Look(true, "the mark was cleared");
        AlertFields.SetOn(s, IdleLogi.EventKey, false);
        Look(false, "switched off again");
        Assert.False(t.Timer.Armed);                                             // showing a line writes nothing
    });

    /// <summary>Whether a text block with exactly this text is in the part and neither it nor anything it stands in is collapsed.
    /// The part is never shown in a window, so the logical tree is read, not the laid-out one.</summary>
    private static bool ShownLine(System.Windows.DependencyObject part, string line)
    {
        IEnumerable<System.Windows.DependencyObject> Below(System.Windows.DependencyObject node)
        {
            foreach (var child in System.Windows.LogicalTreeHelper.GetChildren(node).OfType<System.Windows.DependencyObject>())
            {
                yield return child;
                foreach (var deeper in Below(child)) yield return deeper;
            }
        }
        foreach (var text in Below(part).OfType<System.Windows.Controls.TextBlock>().Where(x => x.Text == line))
        {
            bool shown = true;
            for (System.Windows.DependencyObject? at = text; at != null && !ReferenceEquals(at, part); at = System.Windows.LogicalTreeHelper.GetParent(at))
                if (at is System.Windows.UIElement { Visibility: not System.Windows.Visibility.Visible }) shown = false;
            if (shown) return true;
        }
        return false;
    }

    [Fact]
    public void TheLogiIdleLine_NamesTheEvent_TheChoiceAndTheCard_InEveryLanguage()
    {
        NewKeys.InNineLanguages("L.S.GroupAlerts.LogiIdleNobody");
        foreach (var language in new[] { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" })
        {
            var strings = TestStrings.Load(language);
            var line = strings["L.S.GroupAlerts.LogiIdleNobody"];
            Assert.Contains(strings["L.AlertEvt.logi_idle"], line);
            Assert.Contains(strings["L.S.GroupAlerts.On"], line);
            Assert.Contains(strings["L.S.alerts.events.groups"], line);
        }
    }

    // ── listing, names, source ───────────────────────────────

    [Fact]
    public void TheEvent_IsTheSixthOptIn_AWarningOfTheCombatGroup_WithItsNameInNineLanguages()
    {
        Assert.Equal(new AlertEventDef("logi_idle", "warning", "combat"), AlertEvents.OptIn[^1]);
        Assert.Equal(6, AlertEvents.OptIn.Count);
        Assert.True(AlertEvents.IsOptIn("logi_idle"));
        var listed = AlertEvents.Listed.Select(e => e.Key).ToList();
        Assert.Equal(listed.IndexOf("drones_returning") + 1, listed.IndexOf("logi_idle"));
        Assert.Equal("Logi idle", AlertHub.EventDisplayName("logi_idle"));
        NewKeys.InNineLanguages("L.AlertEvt.logi_idle");
        Assert.Equal("Logi idle", TestStrings.English()["L.AlertEvt.logi_idle"]);
        // The help of the event table and of alerts per group name it by the name each language gives it.
        foreach (var language in new[] { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" })
        {
            var strings = TestStrings.Load(language);
            var name = "**" + strings["L.AlertEvt.logi_idle"] + "**";
            Assert.Contains(name, strings["L.Help.alerts.events.table.Body"]);
            Assert.Contains(name, strings["L.Help.alerts.events.groups.Body"]);
        }
    }

    [Fact]
    public void WhileItIsOff_ACombatLineCostsOneReadOfOneField()
    {
        var code = File.ReadAllText(RepoPaths.File("Services", "LogMonitorService.cs")).Replace("\r\n", "\n");
        Assert.Contains("    private volatile HashSet<string>? _logis;\n", code);
        Assert.Contains("if (_logis is { } logis) IdleLogiFromHit(character, logis);", code);
        Assert.Contains("if (!isIncoming && _logis is { } logis && logis.Contains(character)) _idleLogi.Repaired(character, _alertClock());", code);
        Assert.Contains("AlertProfiles.MembersSayingOn(_appSettings, IdleLogi.EventKey)", code);
        Assert.Equal(1, code.Split("IdleLogiFromHit(character, logis)").Length - 1);
    }
}
