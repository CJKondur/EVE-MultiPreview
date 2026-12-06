using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using EveMultiPreview.Models;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #30: one alert event snoozed for one character. The whole-character mute is untouched; this is
/// finer, and it must silence nothing the player did not pick.</summary>
public class EventSnoozesTests
{
    private const string Alpha = "Fixture Alpha", Bravo = "Fixture Bravo Two";
    private static readonly DateTime Noon = new(2026, 10, 11, 12, 0, 0, DateTimeKind.Utc);

    private sealed class Clock
    {
        public DateTime Now = Noon;
        public DateTime Read() => Now;
    }

    // ── the store ────────────────────────────────────────────────────────────

    /// <summary>Review Focus 3: a snooze silences the one event of the one character, and nothing else.</summary>
    [Fact]
    public void ASnooze_IsForOneEventOfOneCharacter_UntilItRunsOut()
    {
        var clock = new Clock();
        var s = new EventSnoozes(clock.Read);
        Assert.False(s.Any);
        s.Snooze(Alpha, "mine_asteroid_depleted", TimeSpan.FromMinutes(15));
        Assert.True(s.Any);
        Assert.True(s.IsSnoozed(Alpha, "mine_asteroid_depleted"));
        Assert.False(s.IsSnoozed(Alpha, "warp_scramble"));              // the same miner's scram still alerts
        Assert.False(s.IsSnoozed(Alpha, "attack"));
        Assert.False(s.IsSnoozed(Bravo, "mine_asteroid_depleted"));     // and another miner's rock too

        clock.Now = Noon.AddMinutes(15).AddSeconds(-1);
        Assert.True(s.IsSnoozed(Alpha, "mine_asteroid_depleted"));
        clock.Now = Noon.AddMinutes(15);
        Assert.False(s.IsSnoozed(Alpha, "mine_asteroid_depleted"));     // over, to the second
        Assert.False(s.Any);                                            // and forgotten
    }

    [Fact]
    public void UntilMultiPreviewRestarts_NeverRunsOut()
    {
        var clock = new Clock();
        var s = new EventSnoozes(clock.Read);
        s.Snooze(Alpha, "system_change", null);
        clock.Now = Noon.AddYears(5);
        Assert.True(s.IsSnoozed(Alpha, "system_change"));
        Assert.True(s.Active().Single().UntilRestart);
        Assert.False(new EventSnooze(Alpha, "attack", Noon).UntilRestart);
    }

    /// <summary>A window title's spelling of a name and the log's may differ in case. An event's key is MultiPreview's
    /// own and is matched exactly: "custom:ab12cd34" is one rule and no other.</summary>
    [Fact]
    public void TheCharacter_IsFoundWhateverItsCase_AndTheEventExactly()
    {
        var s = new EventSnoozes(() => Noon);
        s.Snooze(Alpha, "custom:ab12cd34", TimeSpan.FromHours(1));
        Assert.True(s.IsSnoozed("FIXTURE alpha", "custom:ab12cd34"));
        Assert.False(s.IsSnoozed(Alpha, "custom:AB12CD34"));
        Assert.False(s.IsSnoozed(Alpha, "custom:ab12cd35"));
        Assert.True(s.End("fixture ALPHA", "custom:ab12cd34"));
        Assert.False(s.Any);
    }

    [Fact]
    public void ASecondSnoozeOfTheSameEvent_ReplacesTheFirst()
    {
        var clock = new Clock();
        var s = new EventSnoozes(clock.Read);
        s.Snooze(Alpha, "attack", TimeSpan.FromHours(1));
        s.Snooze(Alpha, "attack", TimeSpan.FromMinutes(15));
        Assert.Equal(Noon.AddMinutes(15), s.Active().Single().UntilUtc);
    }

    [Fact]
    public void ThePlayersOwnChanges_AreTold_AndASnoozeRunningOutIsNot()
    {
        var clock = new Clock();
        var s = new EventSnoozes(clock.Read);
        int told = 0;
        s.Changed += () => told++;
        s.Snooze(Alpha, "attack", TimeSpan.FromMinutes(15));
        s.Snooze(Alpha, "decloak", null);
        s.Snooze(Bravo, "attack", TimeSpan.FromHours(1));
        Assert.Equal(3, told);
        Assert.True(s.End(Alpha, "attack"));
        Assert.False(s.End(Alpha, "attack"));                            // nothing left to end: nobody is told
        Assert.Equal(4, told);
        Assert.Equal(1, s.EndAll(Alpha));                                // one character's
        Assert.Equal(5, told);
        Assert.Equal(0, s.EndAll(Alpha));
        Assert.Equal(5, told);
        clock.Now = Noon.AddHours(2);
        Assert.False(s.IsSnoozed(Bravo, "attack"));                      // ran out
        Assert.Equal(5, told);
        s.Snooze(Bravo, "attack", null);
        Assert.Equal(1, s.EndAll());                                     // every snooze
        Assert.Equal(7, told);
    }

    [Fact]
    public void Active_ListsWhatIsStillOn_ByCharacterThenEvent()
    {
        var clock = new Clock();
        var s = new EventSnoozes(clock.Read);
        s.Snooze(Bravo, "attack", TimeSpan.FromHours(1));
        s.Snooze(Alpha, "system_change", TimeSpan.FromMinutes(15));
        s.Snooze(Alpha, "attack", null);
        Assert.Equal(new[] { $"{Alpha} attack", $"{Alpha} system_change", $"{Bravo} attack" },
            s.Active().Select(x => $"{x.Character} {x.EventKey}"));
        Assert.Equal(2, s.Of("FIXTURE ALPHA").Count);
        clock.Now = Noon.AddMinutes(30);
        Assert.Equal(new[] { $"{Alpha} attack", $"{Bravo} attack" }, s.Active().Select(x => $"{x.Character} {x.EventKey}"));
        Assert.Empty(s.Of(""));
    }

    [Theory]
    [InlineData("", "attack")]
    [InlineData(null, "attack")]
    [InlineData("Fixture Alpha", "")]
    [InlineData("Fixture Alpha", null)]
    public void WithoutACharacterOrAnEvent_NothingIsSnoozed(string? character, string? eventKey)
    {
        var s = new EventSnoozes(() => Noon);
        s.Snooze(character!, eventKey!, TimeSpan.FromHours(1));
        Assert.False(s.Any);
        Assert.False(s.IsSnoozed(character!, eventKey!));
        Assert.False(s.End(character!, eventKey!));
    }

    /// <summary>The bound. What it never trips for: a player with fewer snoozes than this. What it does when it trips:
    /// the new snooze is taken and the one that would have ended first is let go; the player's newest choice is never
    /// the one refused. Nobody needs to be told: the list on the settings page shows what is on.</summary>
    [Fact]
    public void WhenTheListIsFull_TheSnoozeThatEndsSoonestMakesRoom()
    {
        var s = new EventSnoozes(() => Noon);
        for (int i = 0; i < EventSnoozes.Max; i++) s.Snooze("Pilot " + i, "attack", TimeSpan.FromMinutes(i + 1));
        s.Snooze(Alpha, "attack", TimeSpan.FromHours(1));
        Assert.Equal(EventSnoozes.Max, s.Active().Count);
        Assert.True(s.IsSnoozed(Alpha, "attack"));
        Assert.False(s.IsSnoozed("Pilot 0", "attack"));                  // one minute left: it went
        Assert.True(s.IsSnoozed("Pilot 1", "attack"));
    }

    /// <summary>A timed snooze is as long as MultiPreview's own menu makes one: more than no time, an hour at most.
    /// Whatever asks for more gets the hour; no time at all snoozes nothing and tells nobody.</summary>
    [Fact]
    public void ASnoozesLength_IsHeldToAnHour_AndNoTimeAtAllSnoozesNothing()
    {
        var s = new EventSnoozes(() => Noon);
        int told = 0;
        s.Changed += () => told++;
        s.Snooze(Alpha, "attack", TimeSpan.Zero);
        s.Snooze(Alpha, "attack", TimeSpan.FromMinutes(-5));
        s.Snooze(Alpha, "attack", TimeSpan.MinValue);
        Assert.False(s.Any);
        Assert.Empty(s.Active());
        Assert.Equal(0, told);                                           // nothing changed: nobody is told

        s.Snooze(Alpha, "attack", TimeSpan.MaxValue);                    // must not throw
        s.Snooze(Bravo, "attack", TimeSpan.FromHours(3));
        Assert.Equal(2, told);
        Assert.Equal(new[] { Noon + EventSnoozes.LongestKept, Noon + EventSnoozes.LongestKept }, s.Active().Select(x => x.UntilUtc));
        s.Snooze(Bravo, "decloak", TimeSpan.FromTicks(1));               // the shortest time there is, is a time
        Assert.True(s.IsSnoozed(Bravo, "decloak"));
        Assert.Equal(3, told);
    }

    /// <summary>A timed snooze ends by the clock, and a clock can be set back. Nothing MultiPreview makes runs longer
    /// than an hour, so a timed snooze with more than that left is over: it does not grow by what the clock lost.</summary>
    [Fact]
    public void WhenTheClockIsSetBack_ATimedSnoozeEnds_RatherThanGrow()
    {
        var clock = new Clock();
        var s = new EventSnoozes(clock.Read);
        s.Snooze(Alpha, "attack", TimeSpan.FromMinutes(15));
        s.Snooze(Alpha, "decloak", null);                                // until restart: no clock in it
        s.Snooze(Bravo, "attack", TimeSpan.FromHours(1));

        clock.Now = Noon.AddHours(-3);                                   // the PC's clock went back three hours
        Assert.False(s.IsSnoozed(Alpha, "attack"));                      // not 3 hours 15 minutes of silence
        Assert.True(s.IsSnoozed(Alpha, "decloak"));
        Assert.Equal(new[] { $"{Alpha} decloak" }, s.Active().Select(x => $"{x.Character} {x.EventKey}"));   // Bravo's is gone from the list too
        clock.Now = Noon;                                                // the clock put right brings neither back
        Assert.False(s.IsSnoozed(Alpha, "attack"));
        Assert.False(s.IsSnoozed(Bravo, "attack"));

        s.Snooze(Bravo, "attack", TimeSpan.FromMinutes(15));
        clock.Now = Noon.AddMinutes(-45);                                // an hour left, to the second: that can be a real snooze
        Assert.True(s.IsSnoozed(Bravo, "attack"));
        clock.Now = Noon.AddMinutes(-46);                                // and the minute of slack for a clock that was corrected
        Assert.True(s.IsSnoozed(Bravo, "attack"));
        clock.Now = Noon.AddMinutes(-46).AddSeconds(-1);                 // a second more: set back, and over
        Assert.False(s.IsSnoozed(Bravo, "attack"));
    }

    /// <summary>A PC's clock is corrected by a moment now and then (the time service does it). A one-hour snooze has
    /// an hour left when it is made, to the tick: asked when the clock reads a moment earlier, it had "more than an
    /// hour left" and was dropped for good. There is a minute of slack for that, in memory as for an entry read back
    /// from the file. A clock set back by more than that still ends the snooze.</summary>
    [Fact]
    public void AClockCorrectedBackByAMoment_DoesNotEndASnoozeJustMade()
    {
        Assert.Equal(TimeSpan.FromMinutes(1), EventSnoozes.ClockSlack);
        var clock = new Clock();
        var s = new EventSnoozes(clock.Read);
        s.Snooze(Alpha, "attack", TimeSpan.FromHours(1));
        clock.Now = Noon.AddSeconds(-1);                                 // asked one second "before" it was made
        Assert.True(s.IsSnoozed(Alpha, "attack"));
        Assert.Equal(Noon.AddHours(1), s.Active().Single().UntilUtc);    // still listed, and it ends when it was to end
        clock.Now = Noon.AddMinutes(-2);                                 // two minutes "before": that is a clock set back
        Assert.False(s.IsSnoozed(Alpha, "attack"));
        Assert.False(s.Any);
    }

    /// <summary>What follows a change (App keeps the snooze file) can fail. The snooze is made all the same, the one
    /// who asked for it sees nothing of the failure, the other followers are still told, and the error log has it.</summary>
    [Fact]
    public void AFollowerThatThrows_StopsNeitherTheOthersNorTheCaller()
    {
        var s = new EventSnoozes(() => Noon);
        var told = new List<string>();
        s.Changed += () => told.Add("first");
        s.Changed += () => throw new InvalidOperationException("follower-failed-7c1e Fixture Alpha");
        s.Changed += () => told.Add("third");
        int counted = ErrorLog.Shared.Count;

        s.Snooze(Alpha, "attack", TimeSpan.FromMinutes(15));
        Assert.True(s.IsSnoozed(Alpha, "attack"));
        Assert.True(s.End(Alpha, "attack"));
        s.Snooze(Alpha, "attack", null);
        Assert.Equal(1, s.EndAll());
        Assert.Equal(new[] { "first", "third", "first", "third", "first", "third", "first", "third" }, told);
        Assert.Equal(counted + 4, ErrorLog.Shared.Count);
        if (File.Exists(ErrorLog.Shared.FilePath))                       // the exception's type, never its message
            Assert.DoesNotContain("follower-failed-7c1e", File.ReadAllText(ErrorLog.Shared.FilePath));
    }

    // ── the file ─────────────────────────────────────────────────────────────

    [Fact]
    public void TheFile_HoldsTheTimedSnoozes_AndGivesThemBack()
    {
        using var dir = new TempDir();
        var clock = new Clock();
        var s = new EventSnoozes(clock.Read);
        s.Snooze(Alpha, "mine_asteroid_depleted", TimeSpan.FromHours(1));
        s.Snooze(Bravo, "custom:ab12cd34", TimeSpan.FromMinutes(15));
        s.Snooze(Alpha, "attack", null);                                 // until restart: by its meaning, never kept
        var file = new EventSnoozeFile(dir.Path, new ErrorLog(() => dir.File("error_log.txt")));
        Assert.Equal(Path.Combine(dir.Path, "alert_snoozes.json"), file.FilePath);
        Assert.True(file.Save(s));
        var text = File.ReadAllText(file.FilePath);
        Assert.DoesNotContain("\"attack\"", text);

        clock.Now = Noon.AddMinutes(20);                                 // MultiPreview restarts 20 minutes later
        var after = new EventSnoozes(clock.Read);
        Assert.Equal(1, file.Load(after));                               // Bravo's 15 minutes are over
        Assert.True(after.IsSnoozed(Alpha, "mine_asteroid_depleted"));
        Assert.Equal(Noon.AddHours(1), after.Active().Single().UntilUtc);
        Assert.False(after.IsSnoozed(Bravo, "custom:ab12cd34"));
        Assert.False(after.IsSnoozed(Alpha, "attack"));
    }

    [Fact]
    public void WithNoTimedSnooze_TheFileIsDeleted_AndDeleteRemovesIt()
    {
        using var dir = new TempDir();
        var s = new EventSnoozes(() => Noon);
        var file = new EventSnoozeFile(dir.Path, new ErrorLog(() => dir.File("error_log.txt")));
        Assert.True(file.Save(s));
        Assert.False(File.Exists(file.FilePath));                        // nothing to keep: no file is made
        s.Snooze(Alpha, "attack", TimeSpan.FromHours(1));
        Assert.True(file.Save(s));
        Assert.True(File.Exists(file.FilePath));
        s.EndAll();
        Assert.True(file.Save(s));
        Assert.False(File.Exists(file.FilePath));
        s.Snooze(Alpha, "attack", TimeSpan.FromHours(1));
        file.Save(s);
        Assert.True(File.Exists(file.FilePath));                         // the same snooze as before the file went: written again
        file.Delete();
        Assert.False(File.Exists(file.FilePath));
        file.Delete();                                                   // nothing there: harmless
        Assert.True(file.Save(s));
        Assert.True(File.Exists(file.FilePath));                         // and again after Delete
        Assert.Empty(Directory.GetFiles(dir.Path, "*.tmp"));
    }

    /// <summary>Review Focus 3: a file from somewhere else. A snooze silences an alert, so what a file holds is held to
    /// what MultiPreview itself can make: a real character and event, nothing already over. (An entry that ends more
    /// than an hour from now is not cut to an hour, and not just left out either: its file is not taken at all.
    /// AFileThatHoldsAnyEntryEndingMoreThanAnHourAhead_IsNotTakenAtAll.)</summary>
    [Fact]
    public void WhatAFileHolds_IsHeldToItsLimits()
    {
        var s = new EventSnoozes(() => Noon);
        var json = "{\"snoozes\":["
            + "{\"c\":\"Fixture Alpha\",\"e\":\"decloak\",\"u\":\"2026-10-11T11:59:59Z\"},"         // already over
            + "{\"c\":\"\",\"e\":\"attack\",\"u\":\"2026-10-11T12:30:00Z\"},"                       // no character
            + "{\"c\":\"Fixture Alpha\",\"e\":\"\",\"u\":\"2026-10-11T12:30:00Z\"},"                // no event
            + "{\"c\":\"" + new string('x', EventSnoozes.MaxName + 1) + "\",\"e\":\"attack\",\"u\":\"2026-10-11T12:30:00Z\"},"
            + "{\"c\":\"Fixture Alpha\",\"e\":\"" + new string('y', EventSnoozes.MaxKey + 1) + "\",\"u\":\"2026-10-11T12:30:00Z\"},"
            + "null,"
            + "{\"c\":\"Fixture Bravo Two\",\"e\":\"attack\"},"                                      // no time
            + "{\"c\":\"Fixture Bravo Two\",\"e\":\"system_change\",\"u\":\"2026-10-11T12:30:00Z\"}"
            + "]}";
        Assert.Equal(1, s.Restore(json));
        Assert.Equal(new[] { $"{Bravo} system_change" }, s.Active().Select(x => $"{x.Character} {x.EventKey}"));
        Assert.False(s.IsSnoozed(Alpha, "attack"));
        Assert.Equal(TimeSpan.FromHours(1), EventSnoozes.LongestKept);
        Assert.Equal(Noon.AddMinutes(30), s.Active()[0].UntilUtc);
    }

    /// <summary>Review Focus 3, across restarts. A file MultiPreview did not write (a hand edit, a settings folder from
    /// somewhere else, a read-only file) is read again at every start. Cut to an hour, its entry would silence the
    /// alert for the first hour of every session, for ever; left out, it silences nothing.</summary>
    [Fact]
    public void AnEntryThatEndsMoreThanAnHourAhead_IsLeftOut_AtEveryStart()
    {
        const string file = "{\"snoozes\":[{\"c\":\"Fixture Alpha\",\"e\":\"attack\",\"u\":\"9999-12-31T23:59:59Z\"}]}";
        var clock = new Clock();
        for (int day = 0; day < 5; day++)
        {
            clock.Now = Noon.AddDays(day);
            var s = new EventSnoozes(clock.Read);                        // a new start: nothing in memory
            Assert.Equal(0, s.Restore(file));
            Assert.False(s.IsSnoozed(Alpha, "attack"));
            Assert.False(s.Any);
        }
    }

    /// <summary>Review Focus 3: a ladder. An entry that ends too far ahead used to be left out by itself; but a file
    /// can hold a hundred entries for one alert, an hour apart, and then one of them ended within the hour at every
    /// start: the alert was silent at every start, for days. A file MultiPreview wrote never holds an entry that
    /// ends more than an hour ahead. So a file that holds ANY such entry is not MultiPreview's, and nothing of it is
    /// taken: what a file from somewhere else can silence is one hour in all.</summary>
    [Fact]
    public void AFileThatHoldsAnyEntryEndingMoreThanAnHourAhead_IsNotTakenAtAll()
    {
        static string Stamp(DateTime utc) => utc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        var ladder = "{\"snoozes\":[" + string.Join(",", Enumerable.Range(1, 100)
            .Select(hour => "{\"c\":\"Fixture Alpha\",\"e\":\"attack\",\"u\":\"" + Stamp(Noon.AddHours(hour)) + "\"}")) + "]}";
        var clock = new Clock();
        for (int day = 0; day < 10; day++)
        {
            clock.Now = Noon.AddDays(day);
            var s = new EventSnoozes(clock.Read);                        // a new start: nothing in memory
            Assert.Equal(0, s.Restore(ladder));
            Assert.False(s.IsSnoozed(Alpha, "attack"));
            Assert.False(s.Any);
        }

        // Read every ten minutes from the first rung to past the last: only in the last hour before the last entry
        // ends (and the minute of slack) is anything taken. One hour in all, not one hour at every start.
        var end = Noon.AddHours(100);
        int silent = 0;
        for (var at = Noon; at <= end.AddHours(1); at = at.AddMinutes(10))
        {
            clock.Now = at;
            var s = new EventSnoozes(clock.Read);
            s.Restore(ladder);
            bool inTheLastHour = at < end && end - at <= EventSnoozes.LongestKept + EventSnoozes.ClockSlack;
            Assert.Equal(inTheLastHour, s.IsSnoozed(Alpha, "attack"));
            if (inTheLastHour) silent++;
        }
        Assert.Equal(6, silent);                                         // the reads 60, 50, … 10 minutes before the end

        // One entry that ends 73 years from now among entries a real file could hold: none of them is taken. And it
        // is the time that says so, whatever else is wrong with that entry.
        foreach (var far in new[]
                 {
                     "{\"c\":\"Fixture Alpha\",\"e\":\"attack\",\"u\":\"2099-01-01T00:00:00Z\"}",
                     "{\"c\":\"\",\"e\":\"attack\",\"u\":\"2099-01-01T00:00:00Z\"}",
                     "{\"c\":\"Fixture Alpha\",\"e\":\"attack\",\"u\":\"2026-10-11T15:01:01+02:00\"}",     // 13:01:01 UTC: a second past the slack
                 })
        {
            const string real = "{\"c\":\"Fixture Bravo Two\",\"e\":\"system_change\",\"u\":\"2026-10-11T12:30:00Z\"}";
            foreach (var json in new[] { "{\"snoozes\":[" + real + "," + far + "]}", "{\"snoozes\":[" + far + "," + real + "]}" })
            {
                var s = new EventSnoozes(() => Noon);
                Assert.Equal(0, s.Restore(json));
                Assert.False(s.Any);
            }
        }

        // What was snoozed before the file was read is as it was.
        var kept = new EventSnoozes(() => Noon);
        kept.Snooze(Bravo, "decloak", TimeSpan.FromMinutes(15));
        Assert.Equal(0, kept.Restore(ladder));
        Assert.True(kept.IsSnoozed(Bravo, "decloak"));
    }

    /// <summary>A file whose entries all end within the hour is taken as it always was: entry by entry, an entry that
    /// is over or has no name left out, and that entry refuses nothing.</summary>
    [Fact]
    public void AFileWhoseEntriesAllEndWithinTheHour_IsTakenEntryByEntry()
    {
        var json = "{\"snoozes\":["
            + "{\"c\":\"Fixture Alpha\",\"e\":\"attack\",\"u\":\"2026-10-11T12:05:00Z\"},"
            + "{\"c\":\"Fixture Alpha\",\"e\":\"decloak\",\"u\":\"2026-10-11T13:00:00Z\"},"         // an hour ahead, to the second
            + "{\"c\":\"Fixture Bravo Two\",\"e\":\"attack\",\"u\":\"2026-10-11T11:00:00Z\"},"     // over an hour ago
            + "{\"c\":\"Fixture Bravo Two\",\"e\":\"attack\",\"u\":\"1999-01-01T00:00:00Z\"},"     // long over
            + "{\"c\":\"\",\"e\":\"attack\",\"u\":\"2026-10-11T12:30:00Z\"},"                       // no character
            + "{\"c\":\"Fixture Bravo Two\",\"e\":\"system_change\",\"u\":\"2026-10-11T12:59:59Z\"}"
            + "]}";
        var s = new EventSnoozes(() => Noon);
        Assert.Equal(3, s.Restore(json));
        Assert.Equal(new[] { $"{Alpha} attack", $"{Alpha} decloak", $"{Bravo} system_change" }, s.Active().Select(x => $"{x.Character} {x.EventKey}"));
        Assert.Equal(new[] { Noon.AddMinutes(5), Noon.AddHours(1), Noon.AddMinutes(59).AddSeconds(59) }, s.Active().Select(x => x.UntilUtc));
    }

    /// <summary>An entry is taken up to an hour ahead, the longest MultiPreview itself makes, and a minute more: the
    /// clock may have been corrected by a moment between the write and the read. It ends when the file says.</summary>
    [Theory]
    [InlineData(59 * 60, true)]                                          // 59 minutes ahead
    [InlineData(60 * 60, true)]                                          // the longest MultiPreview itself makes
    [InlineData((60 * 60) + 1, true)]                                    // read back with the clock a second behind
    [InlineData(61 * 60, true)]                                          // the slack, to the second
    [InlineData((61 * 60) + 1, false)]                                   // a second more than that
    [InlineData(2 * 60 * 60, false)]
    public void AnEntryOfAFile_IsTakenOnlyUpToAnHourAhead_AndAMinuteOfSlack(int secondsAhead, bool taken)
    {
        var s = new EventSnoozes(() => Noon);
        var until = Noon.AddSeconds(secondsAhead);
        var json = "{\"snoozes\":[{\"c\":\"Fixture Alpha\",\"e\":\"attack\",\"u\":\""
            + until.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture) + "\"}]}";
        Assert.Equal(taken ? 1 : 0, s.Restore(json));
        Assert.Equal(taken, s.IsSnoozed(Alpha, "attack"));
        if (taken) Assert.Equal(until, s.Active().Single().UntilUtc);    // as the file says: never moved
    }

    /// <summary>A time in a file may carry a zone. It is the same moment whatever zone it is written in, and a time
    /// with no zone is UTC, as MultiPreview writes it.</summary>
    [Fact]
    public void ATimeWithAZone_IsTheSameMoment()
    {
        var s = new EventSnoozes(() => Noon);
        var json = "{\"snoozes\":["
            + "{\"c\":\"Fixture Alpha\",\"e\":\"attack\",\"u\":\"2026-10-11T14:30:00+02:00\"},"     // 12:30 UTC
            + "{\"c\":\"Fixture Alpha\",\"e\":\"decloak\",\"u\":\"2026-10-11T03:40:00-09:00\"},"    // 12:40 UTC
            + "{\"c\":\"Fixture Alpha\",\"e\":\"system_change\",\"u\":\"2026-10-11T12:50:00\"}"     // no zone: UTC
            + "]}";
        Assert.Equal(3, s.Restore(json));
        Assert.Equal(new[] { Noon.AddMinutes(30), Noon.AddMinutes(40), Noon.AddMinutes(50) }, s.Active().Select(x => x.UntilUtc));
    }

    /// <summary>These names are listed in the settings window and in a thumbnail's menu. One that holds a character
    /// nobody can see (a line break, a NUL, a mark that turns the text around) is no character's name and no event's
    /// key: MultiPreview never wrote it, and its entry is left out.</summary>
    [Theory]
    [InlineData(0x0A, false)]                                            // a line break
    [InlineData(0x00, false)]                                            // NUL
    [InlineData(0x1B, false)]                                            // escape
    [InlineData(0x7F, false)]                                            // delete
    [InlineData(0x85, false)]                                            // a control character of the upper range
    [InlineData(0x202E, false)]                                          // right-to-left override
    [InlineData(0x200B, false)]                                          // a space of no width
    [InlineData(0x2028, false)]                                          // line separator
    [InlineData(0x27, true)]                                             // an apostrophe: a name has those
    [InlineData(0x2D, true)]                                             // and hyphens
    [InlineData(0xE9, true)]                                             // a letter with an accent
    public void ANameFromAFile_ThatHoldsACharacterNobodyCanSee_IsLeftOut(int code, bool taken)
    {
        var odd = "Fixture" + char.ConvertFromUtf32(code) + "Alpha";
        foreach (var (character, eventKey) in new[] { (odd, "attack"), (Alpha, "custom:" + odd) })
        {
            var s = new EventSnoozes(() => Noon);
            var json = JsonSerializer.Serialize(new { snoozes = new[] { new { c = character, e = eventKey, u = "2026-10-11T12:30:00Z" } } });
            Assert.Equal(taken ? 1 : 0, s.Restore(json));
            Assert.Equal(taken, s.Any);
        }
    }

    [Theory]
    [InlineData(" Fixture Alpha", "attack")]
    [InlineData("Fixture Alpha ", "attack")]
    [InlineData("Fixture Alpha", " attack")]
    [InlineData("Fixture Alpha", "attack ")]
    [InlineData("   ", "attack")]
    public void ANameFromAFile_WithSpacesAroundIt_IsLeftOut(string character, string eventKey)
    {
        var s = new EventSnoozes(() => Noon);
        var json = JsonSerializer.Serialize(new { snoozes = new[] { new { c = character, e = eventKey, u = "2026-10-11T12:30:00Z" } } });
        Assert.Equal(0, s.Restore(json));
        Assert.False(s.Any);
    }

    /// <summary>What Load reports is what is snoozed: an entry that is in the file twice is one snooze, and the last
    /// one says until when.</summary>
    [Fact]
    public void AnEntryThatIsThereTwice_IsCountedOnce()
    {
        var s = new EventSnoozes(() => Noon);
        var json = "{\"snoozes\":["
            + "{\"c\":\"Fixture Alpha\",\"e\":\"attack\",\"u\":\"2026-10-11T12:30:00Z\"},"
            + "{\"c\":\"FIXTURE ALPHA\",\"e\":\"attack\",\"u\":\"2026-10-11T12:40:00Z\"},"          // the same character, the same event
            + "{\"c\":\"Fixture Alpha\",\"e\":\"attack\",\"u\":\"2026-10-11T12:20:00Z\"},"
            + "{\"c\":\"Fixture Alpha\",\"e\":\"decloak\",\"u\":\"2026-10-11T12:30:00Z\"}"
            + "]}";
        Assert.Equal(2, s.Restore(json));
        Assert.Equal(new[] { "attack", "decloak" }, s.Active().Select(x => x.EventKey));
        Assert.Equal(Noon.AddMinutes(20), s.Active()[0].UntilUtc);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("not json at all")]
    [InlineData("{\"snoozes\":7}")]
    [InlineData("{\"snoozes\":[{\"c\":7}]}")]
    [InlineData("[1,2,3]")]
    [InlineData("{\"snoozes\":null}")]
    public void AFileThatIsNoSnoozeFile_SnoozesNothing_AndNeverThrows(string? json)
    {
        var s = new EventSnoozes(() => Noon);
        Assert.Equal(0, s.Restore(json));
        Assert.False(s.Any);
    }

    [Fact]
    public void AFileHoldsNoMoreSnoozesThanTheList()
    {
        var items = Enumerable.Range(0, EventSnoozes.Max + 50)
            .Select(i => "{\"c\":\"Pilot " + i + "\",\"e\":\"attack\",\"u\":\"2026-10-11T12:30:00Z\"}");
        var s = new EventSnoozes(() => Noon);
        Assert.Equal(EventSnoozes.Max, s.Restore("{\"snoozes\":[" + string.Join(",", items) + "]}"));
        Assert.Equal(EventSnoozes.Max, s.Active().Count);
    }

    [Fact]
    public void AFileThatIsTooLarge_OrALink_IsNotRead_AndALinkIsNotWrittenThrough()
    {
        using var dir = new TempDir();
        var errors = new ErrorLog(() => dir.File("error_log.txt"));
        var good = "{\"snoozes\":[{\"c\":\"Fixture Alpha\",\"e\":\"attack\",\"u\":\"2026-10-11T12:30:00Z\"}]}";
        var path = Path.Combine(dir.Path, EventSnoozeFile.FileName);

        File.WriteAllText(path, good + new string(' ', EventSnoozeFile.MaxFileBytes));
        var s = new EventSnoozes(() => Noon);
        Assert.Equal(0, new EventSnoozeFile(dir.Path, errors).Load(s));
        Assert.False(s.Any);

        File.WriteAllText(path, good);
        Assert.Equal(1, new EventSnoozeFile(dir.Path, errors).Load(new EventSnoozes(() => Noon)));      // the same file, a real one
        var linked = new EventSnoozeFile(dir.Path, errors, isLink: p => p == path);
        Assert.Equal(0, linked.Load(s));
        Assert.False(s.Any);
        s.Snooze(Bravo, "attack", TimeSpan.FromHours(1));
        Assert.False(linked.Save(s));
        Assert.Equal(good, File.ReadAllText(path));                      // what the link points at is untouched
        Assert.True(errors.Count > 0);                                   // and each refusal is in the error log
        linked.Delete();
        linked.Follow(keep: false, s);
        Assert.Equal(good, File.ReadAllText(path));                      // and a link is not deleted either

        var log = File.ReadAllText(dir.File("error_log.txt"));
        Assert.DoesNotContain("Fixture", log);                           // never a character's name
    }

    /// <summary>The settings folder itself can be the link (a junction to somewhere else). Nothing is read, written or
    /// deleted through it, whatever the file in it is.</summary>
    [Fact]
    public void ThroughALinkedSettingsFolder_NothingIsRead_Written_OrDeleted()
    {
        using var dir = new TempDir();
        using var logs = new TempDir();
        var errors = new ErrorLog(() => logs.File("error_log.txt"));
        var path = Path.Combine(dir.Path, EventSnoozeFile.FileName);
        const string good = "{\"snoozes\":[{\"c\":\"Fixture Alpha\",\"e\":\"attack\",\"u\":\"2026-10-11T12:30:00Z\"}]}";
        File.WriteAllText(path, good);
        var linked = new EventSnoozeFile(dir.Path, errors, isLink: p => p == dir.Path);     // the folder is the link, the file an ordinary one

        var s = new EventSnoozes(() => Noon);
        Assert.Equal(0, linked.Load(s));
        Assert.False(s.Any);
        Assert.Equal(1, errors.Count);

        s.Snooze(Bravo, "attack", TimeSpan.FromHours(1));
        Assert.False(linked.Save(s));
        Assert.Equal(2, errors.Count);
        linked.Delete();
        linked.Follow(keep: false, s);
        Assert.Equal(new[] { path }, Directory.GetFiles(dir.Path));       // nothing new in the folder, nothing gone
        Assert.Equal(good, File.ReadAllText(path));

        Assert.Equal(0, new EventSnoozeFile(Path.Combine(dir.Path, "none"), errors, isLink: _ => true).Load(s));   // no file to read: nothing to say
        Assert.Equal(2, errors.Count);
    }

    /// <summary>IDEAS P80 (3): a file refused because an entry of it ends more than an hour and a minute ahead (after the
    /// clock was set back it can be the player's own) is said in the error log: once, with a fixed sentence and no name.
    /// A file that is taken, or whose entries are only left out one by one, says nothing. Mutants "Load does not hand the
    /// callback", "told for every far entry", "told for a file that is taken".</summary>
    [Fact]
    public void AFileRefusedForAnEntryTooFarAhead_IsSaidInTheErrorLog_OnceAndWithNoName()
    {
        using var dir = new TempDir();
        using var logs = new TempDir();
        var errors = new ErrorLog(() => logs.File("error_log.txt"));
        var path = Path.Combine(dir.Path, EventSnoozeFile.FileName);
        string Entry(string who, string when) => "{\"c\":\"" + who + "\",\"e\":\"attack\",\"u\":\"" + when + "\"}";

        // Two far entries and a good one: refused as one file, said once.
        File.WriteAllText(path, "{\"snoozes\":[" + Entry("Fixture Alpha", "2026-10-11T12:30:00Z") + "," + Entry("Fixture Bravo Two", "2099-01-01T00:00:00Z") + "," + Entry("Fixture Charlie", "2099-01-02T00:00:00Z") + "]}");
        var s = new EventSnoozes(() => Noon);
        Assert.Equal(0, new EventSnoozeFile(dir.Path, errors).Load(s));
        Assert.False(s.Any);
        Assert.Equal(1, errors.Count);
        var log = File.ReadAllText(logs.File("error_log.txt"));
        Assert.DoesNotContain("Fixture", log);                           // never a name
        Assert.DoesNotContain(dir.Path, log);                            // never a path

        // A file that is taken says nothing; neither does one whose entries are only left out one by one (over, unnamed).
        File.WriteAllText(path, "{\"snoozes\":[" + Entry("Fixture Alpha", "2026-10-11T12:30:00Z") + "," + Entry("Fixture Bravo Two", "2026-10-11T11:00:00Z") + "," + Entry("", "2026-10-11T12:30:00Z") + "]}");
        Assert.Equal(1, new EventSnoozeFile(dir.Path, errors).Load(new EventSnoozes(() => Noon)));
        Assert.Equal(1, errors.Count);

        // The exact edge: a minute of slack is taken, a second more is refused and said.
        File.WriteAllText(path, "{\"snoozes\":[" + Entry("Fixture Alpha", "2026-10-11T13:01:00Z") + "]}");
        Assert.Equal(1, new EventSnoozeFile(dir.Path, errors).Load(new EventSnoozes(() => Noon)));
        Assert.Equal(1, errors.Count);
        File.WriteAllText(path, "{\"snoozes\":[" + Entry("Fixture Alpha", "2026-10-11T13:01:01Z") + "]}");
        Assert.Equal(0, new EventSnoozeFile(dir.Path, errors).Load(new EventSnoozes(() => Noon)));
        Assert.Equal(2, errors.Count);

        // Restore on its own asks nothing of anybody; it tells the callback it is handed, and only on a refusal.
        int told = 0;
        Assert.Equal(0, new EventSnoozes(() => Noon).Restore("{\"snoozes\":[" + Entry("Fixture Alpha", "2099-01-01T00:00:00Z") + "," + Entry("Fixture Bravo Two", "2099-01-01T00:00:00Z") + "]}", () => told++));
        Assert.Equal(1, told);
        Assert.Equal(1, new EventSnoozes(() => Noon).Restore("{\"snoozes\":[" + Entry("Fixture Alpha", "2026-10-11T12:30:00Z") + "]}", () => told++));
        Assert.Equal(1, told);
    }

    /// <summary>An empty file, or one without an entry, is no refusal: the callback is not called, and nothing is said in
    /// the error log. A callback that throws costs the start nothing (Restore never throws). The sentence the error log
    /// carries says "an hour and a minute", which is LongestKept and ClockSlack: both are pinned here with it.</summary>
    [Fact]
    public void AnEmptyFile_IsNoRefusal_AndACallbackThatThrows_CostsNothing()
    {
        int told = 0;
        var s = new EventSnoozes(() => Noon);
        Assert.Equal(0, s.Restore("", () => told++));
        Assert.Equal(0, s.Restore("   ", () => told++));
        Assert.Equal(0, s.Restore(null, () => told++));
        Assert.Equal(0, s.Restore("{\"snoozes\":[]}", () => told++));
        Assert.Equal(0, s.Restore("{\"snoozes\":[null,{\"c\":\"Fixture Alpha\"}]}", () => told++));    // entries with no time are left out, not refused
        Assert.Equal(0, told);

        const string far = "{\"snoozes\":[{\"c\":\"Fixture Alpha\",\"e\":\"attack\",\"u\":\"2099-01-01T00:00:00Z\"}]}";
        Assert.Equal(0, s.Restore(far, () => throw new InvalidOperationException("fixture")));    // does not throw
        Assert.False(s.Any);

        using var dir = new TempDir();
        using var logs = new TempDir();
        var errors = new ErrorLog(() => logs.File("error_log.txt"));
        File.WriteAllText(Path.Combine(dir.Path, EventSnoozeFile.FileName), "");
        Assert.Equal(0, new EventSnoozeFile(dir.Path, errors).Load(s));
        Assert.Equal(0, errors.Count);                                           // an empty file says nothing

        File.WriteAllText(Path.Combine(dir.Path, EventSnoozeFile.FileName), far);
        Assert.Equal(0, new EventSnoozeFile(dir.Path, errors).Load(s));
        Assert.Equal(1, errors.Count);
        Assert.Equal(TimeSpan.FromMinutes(61), EventSnoozes.LongestKept + EventSnoozes.ClockSlack);
        Assert.Contains("an hour and a minute", File.ReadAllText(logs.File("error_log.txt")));
    }

    /// <summary>What was told once is told again after a save went through: a save of the file, the removal of the file,
    /// and the save of an empty list (which removes it, or finds it gone). Mutants "Delete does not re-arm", "an empty
    /// list does not re-arm".</summary>
    [Fact]
    public void AFailureIsTold_AgainAfterAFileWasRemoved_OrAnEmptyListWasSaved()
    {
        using var dir = new TempDir();
        using var logs = new TempDir();
        var errors = new ErrorLog(() => logs.File("error_log.txt"));
        bool linked = false;
        var file = new EventSnoozeFile(dir.Path, errors, isLink: p => linked && p == dir.Path);
        var s = new EventSnoozes(() => Noon);
        s.Snooze(Alpha, "attack", TimeSpan.FromHours(1));
        Assert.True(file.Save(s));                                       // the file is there

        linked = true;
        Assert.False(file.Save(s));
        Assert.False(file.Save(s));
        Assert.Equal(1, errors.Count);                                   // told once
        linked = false;
        file.Delete();                                                   // the file goes: that went through
        Assert.False(File.Exists(file.FilePath));
        linked = true;
        Assert.False(file.Save(s));
        Assert.Equal(2, errors.Count);                                   // told again

        linked = false;
        s.EndAll();
        Assert.True(file.Save(s));                                       // an empty list, and no file: that went through too
        linked = true;
        s.Snooze(Alpha, "attack", TimeSpan.FromHours(1));
        Assert.False(file.Save(s));
        Assert.Equal(3, errors.Count);
        Assert.DoesNotContain("Fixture", File.ReadAllText(logs.File("error_log.txt")));
    }

    /// <summary>IDEAS P80 (4): a settings folder that is a link makes every save fail. Each kind of failure is one entry in
    /// the error log until a save succeeds, not one at every change; after a save that went through, the same failure is
    /// told again. A failure of another kind is told on its own. Mutants "told at every change", "never told again",
    /// "one entry for all kinds".</summary>
    [Fact]
    public void ALinkedSettingsFolder_IsOneEntryPerKind_UntilASaveSucceeds()
    {
        using var dir = new TempDir();
        using var logs = new TempDir();
        var errors = new ErrorLog(() => logs.File("error_log.txt"));
        bool linked = true;
        var file = new EventSnoozeFile(dir.Path, errors, isLink: p => linked && p == dir.Path);
        var s = new EventSnoozes(() => Noon);
        s.Snooze(Alpha, "attack", TimeSpan.FromHours(1));

        Assert.False(file.Save(s));                                      // the first change
        Assert.Equal(1, errors.Count);
        for (int change = 0; change < 5; change++)
        {
            s.Snooze(Bravo, "attack" + change, TimeSpan.FromHours(1));
            Assert.False(file.Save(s));
            file.Follow(keep: true, s);
        }
        Assert.Equal(1, errors.Count);                                   // six changes, one entry

        // Another kind is told on its own: the file cannot be read through the link either.
        File.WriteAllText(Path.Combine(dir.Path, EventSnoozeFile.FileName), "{}");
        Assert.Equal(0, file.Load(new EventSnoozes(() => Noon)));
        Assert.Equal(2, errors.Count);
        Assert.Equal(0, file.Load(new EventSnoozes(() => Noon)));
        Assert.Equal(2, errors.Count);

        linked = false;
        Assert.True(file.Save(s));                                       // the link is gone: a save goes through
        Assert.Equal(2, errors.Count);
        linked = true;
        Assert.False(file.Save(s));                                      // and the same failure again is told again
        Assert.Equal(3, errors.Count);
        Assert.False(file.Save(s));
        Assert.Equal(3, errors.Count);
        Assert.DoesNotContain("Fixture", File.ReadAllText(logs.File("error_log.txt")));
    }

    /// <summary>A write that fails (another program holds the file) leaves the old file as it was and no temp file
    /// beside it.</summary>
    [Fact]
    public void AWriteThatFails_LeavesTheOldFile_AndNoTempFile()
    {
        using var dir = new TempDir();
        using var logs = new TempDir();
        var errors = new ErrorLog(() => logs.File("error_log.txt"));
        var file = new EventSnoozeFile(dir.Path, errors);
        var s = new EventSnoozes(() => Noon);
        s.Snooze(Alpha, "attack", TimeSpan.FromHours(1));
        Assert.True(file.Save(s));
        var first = File.ReadAllText(file.FilePath);

        s.Snooze(Bravo, "decloak", TimeSpan.FromHours(1));
        using (new FileStream(file.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read))     // held open: it can't be replaced
            Assert.False(file.Save(s));
        Assert.Equal(first, File.ReadAllText(file.FilePath));
        Assert.Equal(new[] { file.FilePath }, Directory.GetFiles(dir.Path));
        Assert.Equal(1, errors.Count);

        Assert.True(file.Save(s));                                       // let go: the same snoozes are written now
        Assert.Contains("decloak", File.ReadAllText(file.FilePath));
    }

    /// <summary>App asks the file to follow after every settings change. With the same snoozes as last time nothing is
    /// written again: the file is not replaced and nothing is flushed to the disk.</summary>
    [Fact]
    public void TheSameSnoozes_AreNotWrittenTwice()
    {
        using var dir = new TempDir();
        using var logs = new TempDir();
        var errors = new ErrorLog(() => logs.File("error_log.txt"));
        var file = new EventSnoozeFile(dir.Path, errors);
        var s = new EventSnoozes(() => Noon);
        s.Snooze(Alpha, "attack", TimeSpan.FromHours(1));
        s.Snooze(Bravo, "attack", null);
        Assert.True(file.Save(s));

        // Held open, the file can't be replaced: a second write of the same snoozes would fail here.
        using (new FileStream(file.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.True(file.Save(s));
            file.Follow(keep: true, s);
            s.Snooze(Bravo, "decloak", null);                            // until restart: never in the file, so the file's text is the same
            Assert.True(file.Save(s));
        }
        Assert.Equal(0, errors.Count);
        Assert.Equal(new[] { file.FilePath }, Directory.GetFiles(dir.Path));

        s.Snooze(Bravo, "system_change", TimeSpan.FromMinutes(15));      // something the file holds changed: written
        Assert.True(file.Save(s));
        Assert.Contains("system_change", File.ReadAllText(file.FilePath));

        File.Delete(file.FilePath);                                      // removed by someone else: written again
        Assert.True(file.Save(s));
        Assert.Contains("system_change", File.ReadAllText(file.FilePath));
    }

    /// <summary>After a write that failed, what the file holds is not known any more: the next save writes, also when
    /// it is the text that was written last.</summary>
    [Fact]
    public void AfterAWriteThatFailed_TheNextSaveWrites()
    {
        using var dir = new TempDir();
        using var logs = new TempDir();
        var file = new EventSnoozeFile(dir.Path, new ErrorLog(() => logs.File("error_log.txt")));
        var s = new EventSnoozes(() => Noon);
        s.Snooze(Alpha, "attack", TimeSpan.FromHours(1));
        Assert.True(file.Save(s));
        var first = File.ReadAllText(file.FilePath);

        s.Snooze(Bravo, "decloak", TimeSpan.FromHours(1));
        using (new FileStream(file.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.False(file.Save(s));
        Assert.True(s.End(Bravo, "decloak"));                            // the snoozes are what was written last again

        File.WriteAllText(file.FilePath, "{}");                          // stands for: nobody knows what the file holds
        Assert.True(file.Save(s));
        Assert.Equal(first, File.ReadAllText(file.FilePath));
    }

    [Fact]
    public void TheFile_FollowsTheSwitch()
    {
        using var dir = new TempDir();
        var s = new EventSnoozes(() => Noon);
        s.Snooze(Alpha, "attack", TimeSpan.FromHours(1));
        var file = new EventSnoozeFile(dir.Path, new ErrorLog(() => dir.File("error_log.txt")));
        file.Follow(keep: true, s);
        Assert.True(File.Exists(file.FilePath));
        file.Follow(keep: false, s);
        Assert.False(File.Exists(file.FilePath));
        Assert.True(s.IsSnoozed(Alpha, "attack"));                       // the snooze itself goes on until MultiPreview closes
    }

    [Fact]
    public void ToJson_WritesTheTimedSnoozesThatAreStillOn()
    {
        var json = EventSnoozes.ToJson(new[]
        {
            new EventSnooze(Alpha, "attack", Noon.AddMinutes(10)),
            new EventSnooze(Alpha, "decloak", DateTime.MaxValue),        // until restart
            new EventSnooze(Bravo, "attack", Noon.AddMinutes(-1)),       // over
        }, Noon);
        Assert.Contains("\"c\":\"Fixture Alpha\"", json);
        Assert.Contains("\"e\":\"attack\"", json);
        Assert.DoesNotContain("decloak", json);
        Assert.DoesNotContain("Bravo", json);
    }

    // ── the gate ─────────────────────────────────────────────────────────────

    private sealed class Recorder
    {
        public readonly List<string> Calls = new();
        public bool Muted;
        public Func<string, string, bool> Snoozed = (_, _) => false;

        public AlertTargets Targets() => new()
        {
            ActiveCharacters = () => new[] { Alpha, Bravo },
            IsMuted = who => { Calls.Add($"muted? {who}"); return Muted; },
            IsSnoozed = (who, type) => { Calls.Add($"snoozed? {who} {type}"); return Snoozed(who, type); },
            Flash = (who, severity, type) => Calls.Add("flash"),
            Badge = (who, severity, type) => Calls.Add("badge"),
            Unseen = (who, type, severity) => Calls.Add("unseen"),
            Toast = (who, type, severity, _) => Calls.Add("toast"),
            Sound = (who, type, severity) => Calls.Add("sound"),
        };
    }

    private static AppSettings HubOn() => new() { AlertHubEnabled = true };

    [Fact]
    public void ASnoozedAlert_GetsNoFlashBadgeToastOrSound_AndIsNotCountedAsUnseen()
    {
        var r = new Recorder { Snoozed = (who, type) => who == Alpha && type == "mine_asteroid_depleted" };
        Assert.Equal(AlertOutcome.Snoozed, AlertDispatcher.Dispatch(HubOn(), r.Targets(), Alpha, "mine_asteroid_depleted", "info"));
        Assert.Equal(new[] { $"muted? {Alpha}", $"snoozed? {Alpha} mine_asteroid_depleted" }, r.Calls);
    }

    /// <summary>Review Focus 3, at the gate: with that snooze on, the same character's critical alert goes through
    /// whole, and so does the same event for another character.</summary>
    [Fact]
    public void TheSnooze_SilencesNothingElse()
    {
        var snoozes = new EventSnoozes(() => Noon);
        snoozes.Snooze(Alpha, "mine_asteroid_depleted", TimeSpan.FromHours(1));
        var r = new Recorder { Snoozed = snoozes.IsSnoozed };

        Assert.Equal(AlertOutcome.Shown, AlertDispatcher.Dispatch(HubOn(), r.Targets(), Alpha, "warp_scramble", "critical"));
        Assert.Equal(new[] { $"muted? {Alpha}", $"snoozed? {Alpha} warp_scramble", "flash", "unseen", "badge", "toast", "sound" }, r.Calls);

        r.Calls.Clear();
        Assert.Equal(AlertOutcome.NoToast, AlertDispatcher.Dispatch(HubOn(), r.Targets(), Bravo, "mine_asteroid_depleted", "info"));
        Assert.Contains("flash", r.Calls);
        Assert.Contains("sound", r.Calls);
    }

    /// <summary>The whole-character mute is asked first and answers first: its alerts are "Muted", as they were.</summary>
    [Fact]
    public void AMutedCharacter_IsStillMuted_AndTheSnoozeIsNotAsked()
    {
        var r = new Recorder { Muted = true, Snoozed = (_, _) => true };
        Assert.Equal(AlertOutcome.Muted, AlertDispatcher.Dispatch(HubOn(), r.Targets(), Alpha, "attack", "critical"));
        Assert.Equal(new[] { $"muted? {Alpha}" }, r.Calls);
    }

    /// <summary>A character without a client window is answered first, as it always was: "no window", and neither the
    /// mute nor the snooze is asked.</summary>
    [Fact]
    public void ASnoozedAlert_ForACharacterWithNoWindow_IsStillNoWindow()
    {
        var r = new Recorder { Muted = true, Snoozed = (_, _) => true };
        Assert.Equal(AlertOutcome.NoWindow, AlertDispatcher.Dispatch(HubOn(), r.Targets(), "Fixture Delta", "attack", "critical"));
        Assert.Empty(r.Calls);
    }

    /// <summary>This plan's code writes no character's name to a log. The debug line of a snoozed alert names the event
    /// and nobody. (The older lines of the same opt-in log are as they were.)</summary>
    [Fact]
    public void TheDebugLineOfASnoozedAlert_NamesNoCharacter()
    {
        using var dir = new TempDir();
        var folder = AppPaths.ConfigDir;
        var settings = DiagnosticsService.GlobalSettings;
        try
        {
            AppPaths.Use(dir.Path);
            DiagnosticsService.Initialize();
            DiagnosticsService.GlobalSettings = new AppSettings { EnableDebugLogging_Alerts = true };
            var r = new Recorder { Snoozed = (_, _) => true };
            Assert.Equal(AlertOutcome.Snoozed, AlertDispatcher.Dispatch(HubOn(), r.Targets(), Alpha, "mine_asteroid_depleted", "info"));

            var line = File.ReadAllLines(Path.Combine(AppPaths.LogsDir, "debug_alerts.log")).Single(l => l.Contains("SNOOZED"));
            Assert.Contains("mine_asteroid_depleted", line);
            Assert.DoesNotContain("Fixture", line);
        }
        finally
        {
            DiagnosticsService.GlobalSettings = settings;
            AppPaths.Use(folder);
        }
    }

    [Fact]
    public void WithNoSnoozeTarget_NothingIsSnoozed()
    {
        var calls = new List<string>();
        var targets = new AlertTargets { ActiveCharacters = () => new[] { Alpha }, Sound = (_, _, _) => calls.Add("sound") };
        Assert.Equal(AlertOutcome.NoToast, AlertDispatcher.Dispatch(new AppSettings(), targets, Alpha, "attack", "critical"));
        Assert.Equal(new[] { "sound" }, calls);
    }

    // ── the history, and the walk ────────────────────────────────────────────

    [Fact]
    public void TheHistory_KeepsASnoozedAlert_AndSaysSo()
    {
        Assert.Equal("snoozed", AlertHistory.OutcomeText(AlertOutcome.Snoozed));
        var entry = AlertHistory.Entry(Noon, Alpha, "mine_asteroid_depleted", "info", "Jita", AlertOutcome.Snoozed);
        var line = AlertHistory.Line(entry);
        Assert.Contains("\"o\":\"snoozed\"", line);
        Assert.Equal(AlertOutcome.Snoozed, AlertHistory.Parse(line)!.Outcome);
        Assert.Equal("Snoozed", TestStrings.English()["L.Hist.Outcome.Snoozed"]);
        // The four older words still read as they did.
        foreach (var outcome in new[] { AlertOutcome.Shown, AlertOutcome.NoToast, AlertOutcome.Muted, AlertOutcome.NoWindow })
            Assert.Equal(outcome, AlertHistory.Parse(AlertHistory.Line(entry with { Outcome = outcome }))!.Outcome);
    }

    /// <summary>"Go to the last alert" passes over an alert the player had snoozed, as it passes over a muted one.</summary>
    [Fact]
    public void TheWalkBackThroughEarlierAlerts_PassesOverASnoozedOne()
    {
        var history = new[]
        {
            AlertHistory.Entry(Noon.AddMinutes(-1), Alpha, "mine_asteroid_depleted", "info", "Jita", AlertOutcome.Snoozed),
            AlertHistory.Entry(Noon.AddMinutes(-2), Bravo, "attack", "critical", "Jita", AlertOutcome.Shown),
        };
        var step = new AlertWalk().Next(new UnseenAlert[0], () => history, _ => true, null, Noon);
        Assert.Equal(Bravo, step.Character);
    }

    [Fact]
    public void App_AsksTheSnoozesAtTheGate()
    {
        var app = File.ReadAllText(RepoPaths.File("App.xaml.cs"));
        Assert.Contains("private readonly EventSnoozes _snoozes = new();", app);
        Assert.Equal(1, app.Split("IsSnoozed = (charName, alertType) => _snoozes.IsSnoozed(charName, alertType),").Length - 1);
    }
}
