using System.Collections.Generic;
using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #27 and #28 in the real log monitor, on real English lines of the fixtures: a hit by an NPC, a hit by
/// a player, an incoming armor, shield and capacitor repair, an outgoing one.</summary>
public class CombatEventsTests
{
    private static readonly Dictionary<string, bool> BothOn = new() { [CombatWatch.DpsHigh] = true, [CombatWatch.RepsStopped] = true };

    private static string Real(string shape, string? amount = null) =>
        LogFixtures.English.First(l => l.Shape == shape && (amount == null || l.Line.Contains("<b>" + amount + "</b>"))).Line;

    private static string NpcHit => Real("combat.hit.in.npc.weapon", "123");

    private static GoldenLog Log(Dictionary<string, bool>? on, bool pveMode = true, AppSettings? settings = null)
    {
        var golden = new GoldenLog(pveMode);
        golden.Monitor.SetSettings(settings ?? new AppSettings { DpsAlertThreshold = 100, DpsAlertSeconds = 3, RepsStoppedSeconds = 5 });
        if (on != null) golden.Monitor.SetEnabledAlertTypes(on);
        return golden;
    }

    private static IEnumerable<string> Alerts(IEnumerable<string> raised) => raised.Where(t => t.StartsWith("alert:", StringComparison.Ordinal));

    [Fact]
    public void BothAreOff_UntilSwitchedOn_EachByItsOwnSwitch()
    {
        foreach (var on in new Dictionary<string, bool>?[] { null, new(), new() { ["attack"] = true }, new() { [CombatWatch.DpsHigh] = false, [CombatWatch.RepsStopped] = false } })
        {
            using var off = Log(on);
            var clock = new ReaderClock(off);
            off.Game(Real("combat.rep.in.armor"));
            for (int s = 0; s <= 8; s++)
            {
                Assert.Empty(Alerts(off.Game(NpcHit)));
                clock.Pass(1);
            }
        }
        Assert.False(AlertFields.IsOn(new AppSettings(), CombatWatch.DpsHigh));
        Assert.False(AlertFields.IsOn(new AppSettings(), CombatWatch.RepsStopped));
    }

    [Fact]
    public void SustainedNpcFire_RaisesIncomingDpsHigh_InPvEMode_ThenWaitsItsQuietTime()
    {
        using var golden = Log(new() { [CombatWatch.DpsHigh] = true });
        var clock = new ReaderClock(golden);
        var raised = new List<string>();
        for (int s = 0; s <= 40; s++)
        {
            raised.AddRange(Alerts(golden.Game(NpcHit)).Select(a => s + " s: " + a));
            clock.Pass(1);
        }
        Assert.Equal(new[] { "3 s: alert:dps_high:critical", "33 s: alert:dps_high:critical" }, raised);
    }

    [Fact]
    public void AHitAfterTheRepsStopped_RaisesRepsStopped_AndCapacitorOrOutgoingRepsAreNoReps()
    {
        using (var golden = Log(new() { [CombatWatch.RepsStopped] = true }))
        {
            var clock = new ReaderClock(golden);
            Assert.Empty(Alerts(golden.Game(Real("combat.rep.in.shield"))));
            clock.Pass(4);
            Assert.Empty(Alerts(golden.Game(NpcHit)));
            clock.Pass(1);
            Assert.Equal(new[] { "alert:reps_stopped:critical" }, Alerts(golden.Game(NpcHit)));
            clock.Pass(1);
            Assert.Empty(Alerts(golden.Game(NpcHit)));
        }
        foreach (var notARep in new[] { "combat.rep.in.cap", "combat.rep.out.armor", "combat.rep.out.shield" })
        {
            using var golden = Log(new() { [CombatWatch.RepsStopped] = true });
            var clock = new ReaderClock(golden);
            golden.Game(Real(notARep));
            clock.Pass(6);
            Assert.Empty(Alerts(golden.Game(NpcHit)));
        }
    }

    [Fact]
    public void WithBothOn_EveryEnglishLine_RaisesOnlyWhatItsShapeSays()
    {
        // One line, one monitor: no single line is sustained fire or a hit after reps, so nothing new may be raised.
        var shapes = LogFixtures.Shapes.ToDictionary(s => s.Id);
        var wrong = new List<string>();
        foreach (var entry in LogFixtures.English)
        {
            if (!shapes.TryGetValue(entry.Shape, out var shape)) continue;
            var slots = LogFixtures.Slots(shape.Template, entry.Line);
            if (slots == null) continue;
            foreach (bool pveMode in new[] { false, true })
            {
                var expected = LogFixtures.Resolve(shape.Expected(pveMode), slots).ToList();
                using var golden = new GoldenLog(pveMode);
                golden.Monitor.SetEnabledAlertTypes(BothOn);
                var raised = shape.Log == "chat" ? golden.Chat(entry.Line) : golden.Game(entry.Line);
                if (!expected.SequenceEqual(raised)) wrong.Add(shape.Id + (pveMode ? " in PvE mode" : ""));
            }
        }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong.Distinct()));
    }

    [Fact]
    public void TheTwoEvents_AreListedBehindJammed_WithTheirNamesInNineLanguages()
    {
        Assert.Equal(12, AlertEvents.All.Count);
        Assert.Equal(new[] { "neutralized", "jammed", "dps_high", "reps_stopped", "drones_returning", "logi_idle" }, AlertEvents.OptIn.Select(e => e.Key));   // P13 added the fifth, P109 the sixth
        Assert.All(AlertEvents.OptIn.Skip(2).Take(2), e => Assert.Equal(("critical", "combat"), (e.Severity, e.Group)));
        Assert.True(AlertEvents.IsOptIn("dps_high") && AlertEvents.IsOptIn("reps_stopped"));
        Assert.Equal(24, AlertEvents.Listed.Count);                  // batch 13 added the sixth derived event, Client ready; P13 the fifth opt-in, Drones returning; P109 the sixth, Logi idle
        Assert.Equal(("Incoming DPS high", "Reps stopped"), (AlertHub.EventDisplayName("dps_high"), AlertHub.EventDisplayName("reps_stopped")));
        foreach (var language in new[] { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" })
        {
            var strings = TestStrings.Load(language);
            Assert.False(string.IsNullOrWhiteSpace(strings["L.AlertEvt.dps_high"]) || string.IsNullOrWhiteSpace(strings["L.AlertEvt.reps_stopped"]), language);
        }
        var old = System.IO.File.ReadAllText(RepoPaths.File("Views", "SettingsWindow.Panels2.cs"));
        Assert.Contains("(\"dps_high\",", old);
        Assert.Contains("(\"reps_stopped\",", old);
        Assert.Empty(new AppSettings().EnabledAlertTypes.Keys.Where(k => k is "dps_high" or "reps_stopped"));
    }

    [Fact]
    public void WhileBothAreOff_ACombatLineCostsOneReadOfOneField()
    {
        var code = System.IO.File.ReadAllText(RepoPaths.File("Services", "LogMonitorService.cs"));
        Assert.Contains("if (_combatOn != 0) CombatFromHit(character, amount);", code);
        Assert.Contains("if (_combatOn != 0 && isIncoming && repairType != \"capacitor\") _combatWatch.Repaired(character, _alertClock(), _combatOn);", code);
        Assert.Contains("_combatOn = CombatWatch.Bits(_enabledAlertTypes);", code);
        // The hit is seen before PvE mode returns: NPC damage counts for these two.
        int branch = code.IndexOf("if (colorCode == \"0xffcc0000\")", StringComparison.Ordinal);
        int hook = code.IndexOf("CombatFromHit(character, amount);", branch, StringComparison.Ordinal);
        int pve = code.IndexOf("if (PveMode && isNpc)", branch, StringComparison.Ordinal);
        Assert.True(branch > 0 && hook > branch && hook < pve);
    }
}
