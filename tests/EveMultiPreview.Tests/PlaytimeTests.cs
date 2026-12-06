using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows.Controls;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P11 (Plan 23, Task 4): weekly playtime per character, on the thumbnail text as {week}. The pure ledger with
/// an injected clock, the file store (atomic write, limits, a file it cannot use set aside, never through a link), the manager's
/// tick (only with the switch on, only for characters with a thumbnail), the forget and clear paths, the card, and the pins that
/// keep the file out of bug reports and share codes. Every file here is in a temp folder; every character is "Fixture ...".</summary>
public class PlaytimeTests : IDisposable
{
    private const string A = "Fixture Alpha", B = "Fixture Bravo";
    private static readonly DateTime Today = new(2026, 10, 20);

    private readonly TempDir _t = new();
    public void Dispose() => _t.Dispose();

    private sealed class Clock
    {
        public DateTime Now = Today.AddHours(12);
        public Func<DateTime> Fn => () => Now;
    }

    // ── The ledger ──────────────────────────────────────────────

    /// <summary>Moves the clock to <paramref name="to"/> as the app's clock moves: the tick runs every second, so the ledger sees every
    /// day and never a jump of days (a jump of more than two days is a clock step, and is not believed: see the tests below). A
    /// stand-in character takes the ticks of the days between and is forgotten at the end.</summary>
    private static void Walk(PlaytimeLedger ledger, Clock c, DateTime to)
    {
        while (c.Now.Date < to.Date)
        {
            c.Now = c.Now.Date.AddDays(1).AddHours(9);
            Assert.True(ledger.Add("Fixture Clock", 1));
        }
        c.Now = to;
        ledger.Forget("Fixture Clock");
    }

    [Fact]
    public void TheWeek_IsTheLastSevenLocalDays_IncludingToday()
    {
        var c = new Clock();
        var ledger = new PlaytimeLedger(c.Fn);
        // Added in time order, as the tick would: 8, 7, 6, 3 and 0 days ago.
        foreach (var (back, seconds) in new[] { (8, 5), (7, 10), (6, 20), (3, 30), (0, 40) })
        {
            Walk(ledger, c, Today.AddDays(-back).AddHours(9));
            Assert.True(ledger.Add(A, seconds));
        }
        c.Now = Today.AddHours(23).AddMinutes(59);
        Assert.Equal(20 + 30 + 40, ledger.WeekSeconds(A));           // today and the six days before it; not the seventh back
        c.Now = Today.AddDays(1).AddMinutes(1);
        Assert.Equal(30 + 40, ledger.WeekSeconds(A));                 // the next local day, and the oldest day has left the week
        Assert.Equal(0, ledger.WeekSeconds(B));                         // never seen: nothing, not an error
        Assert.Equal(0, ledger.WeekSeconds(null));
    }

    [Fact]
    public void AnAdd_OfNothingOrNegativeOrMoreThanOneTick_IsIgnored()
    {
        var ledger = new PlaytimeLedger(new Clock().Fn);
        foreach (var bad in new[] { 0, -1, -60, int.MinValue, 61, 3600, int.MaxValue })
            Assert.False(ledger.Add(A, bad));                           // 61 s and up is a clock step or a sleep, not time played
        Assert.Equal(0, ledger.WeekSeconds(A));
        Assert.Equal(0, ledger.CharacterCount);                         // and an ignored add does not even make the character
        Assert.True(ledger.Add(A, 1));
        Assert.True(ledger.Add(A, 60));                                 // a whole tick is the most
        Assert.Equal(61, ledger.WeekSeconds(A));
    }

    [Fact]
    public void Names_AreMatchedIgnoringCase_AndAnEmptyNameIsNobody()
    {
        var ledger = new PlaytimeLedger(new Clock().Fn);
        Assert.True(ledger.Add(A, 10));
        Assert.True(ledger.Add(A.ToUpperInvariant(), 5));
        Assert.True(ledger.Add("  " + A.ToLowerInvariant() + " ", 1));
        Assert.Equal(16, ledger.WeekSeconds(A));
        Assert.Equal(16, ledger.WeekSeconds(A.ToUpperInvariant()));
        Assert.Equal(1, ledger.CharacterCount);
        Assert.Equal(new[] { A }, ledger.Export().Keys);                // the first spelling is kept
        foreach (var nobody in new string?[] { null, "", "   " })
        {
            Assert.False(ledger.Add(nobody, 10));
            Assert.Equal(0, ledger.WeekSeconds(nobody));
            Assert.False(ledger.Forget(nobody));
        }
        Assert.Equal(1, ledger.CharacterCount);
    }

    [Fact]
    public void FourteenDaysAreKept_OlderOnesArePruned_AndACharacterWithNoDaysLeftIsGone()
    {
        var c = new Clock();
        var ledger = new PlaytimeLedger(c.Fn);
        c.Now = Today.AddDays(-14); Assert.True(ledger.Add(A, 10));
        c.Now = Today.AddDays(-13); Assert.True(ledger.Add(A, 20));
        c.Now = Today.AddDays(-14); Assert.True(ledger.Add(B, 5));      // a different character, only on the old day
        Walk(ledger, c, Today);     Assert.True(ledger.Add(A, 30));
        var days = ledger.Export();
        Assert.Equal(new[] { Today.AddDays(-13), Today }, days[A].Keys.OrderBy(d => d));   // the 15th day back is gone, the 14th stays
        Assert.False(days.ContainsKey(B));
        Assert.Equal(1, ledger.CharacterCount);
    }

    [Fact]
    public void ALocalDay_IsACalendarDate_NotTwentyFourHours_AcrossDaylightSavingChanges()
    {
        var c = new Clock();
        var ledger = new PlaytimeLedger(c.Fn);
        // The clocks go back (25 hours that day): 01:30 twice. The wall clock reads earlier the second time; same local date.
        c.Now = new DateTime(2026, 11, 1, 1, 30, 0); Assert.True(ledger.Add(A, 1));
        c.Now = new DateTime(2026, 11, 1, 1, 10, 0); Assert.True(ledger.Add(A, 1));
        c.Now = new DateTime(2026, 11, 1, 23, 59, 59); Assert.True(ledger.Add(A, 1));
        c.Now = new DateTime(2026, 11, 2, 0, 0, 1); Assert.True(ledger.Add(A, 1));
        var fall = ledger.Export()[A];
        Assert.Equal((3, 1), (fall[new DateTime(2026, 11, 1)], fall[new DateTime(2026, 11, 2)]));

        // The clocks go forward (23 hours): 02:00 to 03:00 is skipped; one date.
        var spring = new PlaytimeLedger(c.Fn);
        c.Now = new DateTime(2026, 3, 8, 1, 59, 59); Assert.True(spring.Add(B, 1));
        c.Now = new DateTime(2026, 3, 8, 3, 0, 0); Assert.True(spring.Add(B, 1));
        c.Now = new DateTime(2026, 3, 9, 0, 0, 0); Assert.True(spring.Add(B, 1));
        var day = spring.Export()[B];
        Assert.Equal((2, 1), (day[new DateTime(2026, 3, 8)], day[new DateTime(2026, 3, 9)]));
        Assert.Equal(3, spring.WeekSeconds(B));
    }

    [Fact]
    public void AClockStep_IsCoveredByTheIgnoredTick_AndABackwardStepLosesNothing()
    {
        var c = new Clock();
        var ledger = new PlaytimeLedger(c.Fn);
        Assert.True(ledger.Add(A, 30));
        c.Now = c.Now.AddHours(2);                                       // the PC's clock jumps two hours ahead
        Assert.False(ledger.Add(A, 7200));                               // the manager's elapsed time would be about 1 s, but a sleep or a step is never played time
        Assert.True(ledger.Add(A, 1));                                   // and the next real tick goes on
        Assert.Equal(31, ledger.WeekSeconds(A));

        c.Now = Today.AddDays(-2).AddHours(10);                          // the clock is set back two days
        Assert.True(ledger.Add(A, 5));                                   // it is counted on the day the clock says
        Assert.Equal(5, ledger.WeekSeconds(A));                          // and a day that has not come yet is not in this week
        c.Now = Today.AddHours(13);                                      // the clock is right again
        Assert.Equal(31 + 5, ledger.WeekSeconds(A));                     // nothing was lost
    }

    [Fact]
    public void ADayIsNeverMoreThanTwentyFourHours_AndThereAreAtMostFiveHundredCharacters()
    {
        var ledger = new PlaytimeLedger(new Clock().Fn);
        for (int i = 0; i < 1500; i++) ledger.Add(A, 60);                // 25 hours of ticks
        Assert.Equal(PlaytimeLedger.MaxDaySeconds, ledger.WeekSeconds(A));

        var many = new PlaytimeLedger(new Clock().Fn);
        for (int i = 0; i < PlaytimeLedger.MaxCharacters; i++) Assert.True(many.Add("Fixture " + i, 1));
        Assert.False(many.Add("Fixture one too many", 1));               // the 501st is not kept
        Assert.True(many.Add("fixture 7", 1));                           // one it has is still counted
        Assert.Equal(PlaytimeLedger.MaxCharacters, many.CharacterCount);
        Assert.True(many.Forget("Fixture 3"));
        Assert.True(many.Add("Fixture one too many", 1));                // a forgotten one frees its place
    }

    // ── A clock that jumps ahead (plan 23 fix wave A, T4-5) ──────

    /// <summary>A tick at a wild date must not drop the real week for good: nothing is counted or pruned on it, and the ledger
    /// is as it was when the clock is right again.</summary>
    [Fact]
    public void AClockThatJumpsFarAhead_IsNotBelieved_AndTheRealWeekIsKept()
    {
        var c = new Clock();
        var ledger = new PlaytimeLedger(c.Fn);
        Assert.True(ledger.Add(A, 30));
        c.Now = Today.AddDays(1).AddHours(12); Assert.True(ledger.Add(A, 20));           // an ordinary next day
        var before = ledger.Export();

        c.Now = Today.AddDays(41).AddHours(12);                                           // a tick at +40 days
        Assert.False(ledger.Add(A, 1));
        Assert.False(ledger.Add(B, 1));                                                   // no new character on it, either
        Assert.Equal(1, ledger.CharacterCount);
        Assert.Equal(before[A], ledger.Export()[A]);                                      // Export prunes nothing on it
        ledger.Import(new() { [B] = new() { [Today.AddDays(1)] = 7 } });
        Assert.Equal(before[A], ledger.Export()[A]);                                      // nor does an Import
        Assert.Equal(0, ledger.WeekSeconds(A));                                           // the display follows the clock (the week is empty there) ...

        c.Now = Today.AddDays(1).AddHours(13);                                            // ... and the clock is right again
        Assert.Equal(50, ledger.WeekSeconds(A));
        Assert.True(ledger.Add(A, 5));
        Assert.Equal(55, ledger.WeekSeconds(A));
        Assert.Equal(2, ledger.Export()[A].Count);                                        // both real days, still
    }

    [Fact]
    public void AJumpOfTwoDays_IsAnOrdinaryGap_AndOneOfThree_IsNotBelievedAtOnce()
    {
        var c = new Clock();
        var ledger = new PlaytimeLedger(c.Fn);
        Assert.True(ledger.Add(A, 1));
        c.Now = Today.AddDays(2).AddHours(12); Assert.True(ledger.Add(A, 1));            // two days on: believed
        c.Now = Today.AddDays(5).AddHours(12); Assert.False(ledger.Add(A, 1));           // three days on: not yet
        Assert.Equal(2, ledger.Export()[A].Count);
        c.Now = Today.AddDays(1).AddHours(12); Assert.True(ledger.Add(A, 1));            // a clock set back is counted on its day, and the ledger goes on
        Assert.Equal(2 + 1, ledger.Export()[A].Count);
    }

    /// <summary>A PC that slept for days, or a date changed on purpose and left: the far date is believed after five minutes of
    /// Adds in a row on it, and from then on the old days are pruned by it as they always were.</summary>
    [Fact]
    public void AFarDate_ThatStays_IsBelievedAfterFiveMinutesOfAdds()
    {
        var c = new Clock();
        var ledger = new PlaytimeLedger(c.Fn);
        Assert.True(ledger.Add(A, 30));
        c.Now = Today.AddDays(40).AddHours(12);
        for (int i = 1; i < PlaytimeLedger.BelieveAfterRounds; i++) { ledger.BeginRound(); Assert.False(ledger.Add(A, 1)); }
        ledger.BeginRound();
        Assert.True(ledger.Add(A, 1));                                                    // the 300th round in a row
        Assert.Equal(1, ledger.WeekSeconds(A));
        Assert.Equal(new[] { Today, Today.AddDays(40) }, ledger.Export()[A].Keys.OrderBy(d => d));   // D-1: a believed date prunes nothing; the real day stays beside it
        Assert.True(ledger.Add(A, 1));
        Assert.Equal(2, ledger.WeekSeconds(A));
    }

    [Fact]
    public void AFarDate_ThatComesAndGoes_NeverAddsUpToBeBelieved()
    {
        var c = new Clock();
        var ledger = new PlaytimeLedger(c.Fn);
        Assert.True(ledger.Add(A, 30));
        for (int round = 0; round < 5; round++)
        {
            c.Now = Today.AddDays(40).AddHours(12);
            for (int i = 0; i < PlaytimeLedger.BelieveAfterRounds - 1; i++) { ledger.BeginRound(); Assert.False(ledger.Add(A, 1)); }
            c.Now = Today.AddHours(13);
            Assert.True(ledger.Add(A, 1));                                                // a right reading starts the count again
        }
        Assert.Equal(30 + 5, ledger.WeekSeconds(A));
    }

    /// <summary>C-3: the five minutes are rounds (ticks of a second), not Adds: with ten characters counted in every tick the far date
    /// must still wait for the 300th tick, not the 30th.</summary>
    [Fact]
    public void AFarDate_IsBelievedAfterRounds_NotAfterAdds_WhateverTheNumberOfCharacters()
    {
        var c = new Clock();
        var ledger = new PlaytimeLedger(c.Fn);
        var names = Enumerable.Range(0, 10).Select(i => "Fixture " + i).ToList();
        foreach (var name in names) Assert.True(ledger.Add(name, 1));
        c.Now = Today.AddDays(40).AddHours(12);
        for (int round = 1; round < PlaytimeLedger.BelieveAfterRounds; round++)
        {
            ledger.BeginRound();
            foreach (var name in names) Assert.False(ledger.Add(name, 1));                // ten Adds a round: 2990 of them, none believed
        }
        ledger.BeginRound();
        Assert.True(ledger.Add(names[0], 1));                                              // the 300th round
        Assert.True(ledger.Add(names[1], 1));                                              // and the others of that round are on the new date too
        Assert.Equal(new[] { Today, Today.AddDays(40) }, ledger.Export()[names[0]].Keys.OrderBy(d => d));   // D-1: nothing pruned by the believed date
    }

    /// <summary>C-2: the first reading of a run is judged against the newest day the file holds, so a start-up with the clock far
    /// ahead neither prunes the stored days nor counts on the far date.</summary>
    [Fact]
    public void AStartUp_WithTheClockFarAhead_KeepsTheStoredDays_AndCountsOnTheRealDateOnceItReturns()
    {
        var c = new Clock { Now = Today.AddDays(40).AddHours(12) };
        var ledger = new PlaytimeLedger(c.Fn);
        ledger.Import(new Dictionary<string, Dictionary<DateTime, int>>
        {
            [A] = new() { [Today.AddDays(-3)] = 100, [Today] = 50 },
            [B] = new() { [Today.AddDays(-12)] = 9 },
        });
        var kept = ledger.Export();
        Assert.Equal(new[] { Today.AddDays(-3), Today }, kept[A].Keys.OrderBy(d => d));   // nothing was pruned against the far date
        Assert.Equal(new[] { Today.AddDays(-12) }, kept[B].Keys);
        ledger.BeginRound();
        Assert.False(ledger.Add(A, 1));                                                      // and nothing is counted on it
        Assert.Equal(2, ledger.Export()[A].Count);

        c.Now = Today.AddHours(15);                                                          // the clock is right again
        ledger.BeginRound();
        Assert.True(ledger.Add(A, 1));
        Assert.Equal(100 + 50 + 1, ledger.WeekSeconds(A));
        Assert.Equal(2, ledger.Export().Count);
    }

    [Fact]
    public void AStartUp_AFewDaysAfterTheLastDay_IsBelievedAtOnce_AndNoRealDayIsLost()
    {
        var c = new Clock { Now = Today.AddDays(2).AddHours(12) };                           // MaxDayJump days on: an ordinary break
        var ledger = new PlaytimeLedger(c.Fn);
        ledger.Import(new() { [A] = new() { [Today] = 50, [Today.AddDays(-11)] = 5 } });
        Assert.True(ledger.Add(A, 1));
        Assert.Equal(3, ledger.Export()[A].Count);                                            // -11 is 13 days back from the 2nd: kept
    }

    // ── A believed jump loses nothing (plan 23 fix wave D, D-1) ──────

    /// <summary>A start-up clock wrong for five minutes (a PC off the domain, the weekly resync) is believed after 300 rounds, and
    /// then corrected, believed again after 300 rounds. Nothing is pruned by either date, on either side: the real history of
    /// the character that was counted and of the one that was not stays. 6 and 299 rounds never get believed and leave no trace.</summary>
    [Theory]
    [InlineData(360, 360, true)]
    [InlineData(299, 299, false)]
    [InlineData(6, 6, false)]
    public void AClockThatJumpsAheadAndIsCorrected_LosesNoDayOnEitherSide(int ahead, int corrected, bool believed)
    {
        var c = new Clock();
        var ledger = new PlaytimeLedger(c.Fn);
        ledger.Import(new()
        {
            [A] = new() { [Today.AddDays(-3)] = 100, [Today] = 50 },
            [B] = new() { [Today.AddDays(-12)] = 9 },
        });
        var far = Today.AddDays(40);

        c.Now = far.AddHours(12);                                                         // the clock is 40 days ahead; only A is counted
        for (int i = 0; i < ahead; i++) { ledger.BeginRound(); ledger.Add(A, 1); }
        var mid = ledger.Export();                                                        // an Export on the believed date prunes nothing
        Assert.Equal((100, 50), (mid[A][Today.AddDays(-3)], mid[A][Today]));
        Assert.Equal(9, mid[B][Today.AddDays(-12)]);
        Assert.Equal(believed, mid[A].ContainsKey(far));

        c.Now = Today.AddHours(13);                                                       // the clock is right again; A is counted
        for (int i = 0; i < corrected; i++) { ledger.BeginRound(); ledger.Add(A, 1); }
        var end = ledger.Export();
        Assert.Equal(100, end[A][Today.AddDays(-3)]);
        Assert.Equal(9, end[B][Today.AddDays(-12)]);                                      // nothing lost on either side
        int countedAhead = believed ? ahead - (PlaytimeLedger.BelieveAfterRounds - 1) : 0;
        int countedBack = believed ? corrected - (PlaytimeLedger.BelieveAfterRounds - 1) : corrected;   // a corrected clock is believed after the same wait
        Assert.Equal(50 + countedBack, end[A][Today]);
        Assert.Equal(believed, end[A].ContainsKey(far));
        if (believed) Assert.Equal(countedAhead, end[A][far]);
        Assert.Equal(2 + (believed ? 1 : 0), end[A].Count);
    }

    /// <summary>The store keeps a garbage day, so the next start-up is seeded from it: the real date is then the far one. It is
    /// believed after the same 300 rounds, the stored days all stay, and counting goes on from the real date.</summary>
    [Fact]
    public void AStartUp_SeededFromAFutureDay_RecoversOnTheRealDateAfterThreeHundredRounds()
    {
        var c = new Clock();
        var ledger = new PlaytimeLedger(c.Fn);
        ledger.Import(new()
        {
            [A] = new() { [Today.AddDays(40)] = 5, [Today.AddDays(-3)] = 100, [Today] = 50 },
            [B] = new() { [Today.AddDays(-12)] = 9 },
        });
        for (int i = 1; i < PlaytimeLedger.BelieveAfterRounds; i++) { ledger.BeginRound(); Assert.False(ledger.Add(A, 1)); }
        Assert.Equal(3, ledger.Export()[A].Count);                                        // nothing counted, nothing dropped, while it waits
        ledger.BeginRound();
        Assert.True(ledger.Add(A, 1));                                                    // the 300th round: the real date is believed
        for (int i = 0; i < 4; i++) { ledger.BeginRound(); Assert.True(ledger.Add(A, 1)); }
        var days = ledger.Export();
        Assert.Equal(50 + 5, days[A][Today]);
        Assert.Equal((100, 5), (days[A][Today.AddDays(-3)], days[A][Today.AddDays(40)]));
        Assert.Equal(9, days[B][Today.AddDays(-12)]);
    }

    /// <summary>An Import after a believed far date drops nothing either (the date it is judged by is not one the history belongs to).</summary>
    [Fact]
    public void AnImport_OnABelievedFarDate_DropsNoDay()
    {
        var c = new Clock();
        var ledger = new PlaytimeLedger(c.Fn);
        Assert.True(ledger.Add(A, 1));
        c.Now = Today.AddDays(40).AddHours(12);
        for (int i = 0; i < PlaytimeLedger.BelieveAfterRounds; i++) { ledger.BeginRound(); ledger.Add(A, 1); }
        Assert.Contains(Today.AddDays(40), ledger.Export()[A].Keys);                      // believed
        ledger.Import(new() { [B] = new() { [Today.AddDays(-5)] = 7 } });
        Assert.Equal(7, ledger.Export()[B][Today.AddDays(-5)]);                           // 45 days back from the far date, and kept
        Assert.Equal(Today, ledger.Export()[A].Keys.Min());
    }

    // ── A name the store would drop (T4-11) ──────────────────────

    [Theory]
    [InlineData(65)]
    [InlineData(500)]
    public void ANameOverSixtyFourCharacters_IsNotCounted_ButSixtyFourIs(int length)
    {
        var ledger = new PlaytimeLedger(new Clock().Fn);
        Assert.False(ledger.Add(new string('x', length), 5));
        Assert.True(ledger.Add(new string('x', PlaytimeLedger.MaxNameLength), 5));
        Assert.Equal(1, ledger.CharacterCount);
    }

    [Theory]
    [InlineData("Fixture\tAlpha")]
    [InlineData("Fixture\nAlpha")]
    [InlineData("Fixture\u0000Alpha")]
    [InlineData("Fixture\u007fAlpha")]
    public void ANameWithAControlCharacter_IsNotCounted_ByAddOrImport(string name)
    {
        var ledger = new PlaytimeLedger(new Clock().Fn);
        Assert.False(ledger.Add(name, 5));
        ledger.Import(new() { [name] = new() { [Today] = 5 } });
        Assert.Equal(0, ledger.CharacterCount);
        // what Add takes is what the store keeps: nothing is counted that a restart would lose
        Assert.True(ledger.Add(new string('y', PlaytimeLedger.MaxNameLength), 5));
        Assert.True(ledger.Add(A, 5));
        Assert.True(Store().Save(ledger.Export()));
        Assert.Equal(ledger.Export().Keys.OrderBy(k => k, StringComparer.Ordinal), Store().Load().Keys.OrderBy(k => k, StringComparer.Ordinal));
    }

    [Fact]
    public void ForgetAndClear_DropWhatTheyName()
    {
        var ledger = new PlaytimeLedger(new Clock().Fn);
        ledger.Add(A, 10); ledger.Add(B, 20);
        Assert.False(ledger.Forget("Fixture Nobody"));
        Assert.True(ledger.Forget(A.ToUpperInvariant()));                // ignoring case
        Assert.False(ledger.Forget(A));
        Assert.Equal((0, 20), (ledger.WeekSeconds(A), ledger.WeekSeconds(B)));
        ledger.Clear();
        Assert.Equal((0, 0, 0), (ledger.WeekSeconds(B), ledger.CharacterCount, ledger.Export().Count));
    }

    [Fact]
    public void Import_AddsWhatTheFileHeld_HeldToTheWindow_AndExportIsACopy()
    {
        var c = new Clock();
        var ledger = new PlaytimeLedger(c.Fn);
        ledger.Add(A, 10);
        ledger.Import(new Dictionary<string, Dictionary<DateTime, int>>
        {
            [A.ToUpperInvariant()] = new() { [Today] = 100, [Today.AddDays(-2)] = 200, [Today.AddDays(-20)] = 999, [Today.AddDays(-1)] = 0, [Today.AddDays(-3)] = -5 },
            [B] = new() { [Today.AddDays(-30)] = 500 },                  // nothing in the window: not a character
            ["   "] = new() { [Today] = 100 },
            ["Fixture Huge"] = new() { [Today] = int.MaxValue },
        });
        Assert.Equal(10 + 100 + 200, ledger.WeekSeconds(A));
        Assert.Equal(PlaytimeLedger.MaxDaySeconds, ledger.WeekSeconds("Fixture Huge"));
        Assert.Equal(0, ledger.WeekSeconds(B));
        Assert.Equal(2, ledger.CharacterCount);

        var copy = ledger.Export();
        copy[A][Today] = 1; copy.Remove("Fixture Huge");
        Assert.Equal(310, ledger.WeekSeconds(A));                        // changing the export changes nothing
        Assert.Equal(2, ledger.CharacterCount);
    }

    [Theory]
    [InlineData(0, "0 m")]
    [InlineData(59, "0 m")]
    [InlineData(60, "1 m")]
    [InlineData(5 * 60, "5 m")]
    [InlineData(3600, "1 h")]
    [InlineData(3600 + 59, "1 h")]
    [InlineData(3600 + 60, "1 h 1 m")]
    [InlineData(2 * 3600 + 5 * 60, "2 h 5 m")]
    [InlineData(14 * 3600, "14 h")]
    [InlineData(14 * 3600 + 20 * 60, "14 h 20 m")]
    [InlineData(168 * 3600, "168 h")]
    [InlineData(-30, "0 m")]
    public void TheWeek_IsWrittenAsHoursAndMinutes(int seconds, string expected) => Assert.Equal(expected, PlaytimeLedger.Format(seconds));

    [Fact]
    public void TheLedger_IsPure_NoFileNoLogNoSettings()
    {
        var code = SourceText.Code("Services", "PlaytimeLedger.cs");
        foreach (var banned in new[] { "File.", "Directory.", "ErrorLog", "Debug.", "Console.", "Settings", "DateTime.Now", "DateTime.UtcNow", "Stopwatch", "json" })
            Assert.DoesNotContain(banned, code);                         // the clock is handed in; the file is the store's
    }

    // ── The store ───────────────────────────────────────────────

    private string Folder => _t.File("settings");
    private string ErrorFile => _t.File("error_log.txt");
    private ErrorLog? _errors;
    private ErrorLog Errors => _errors ??= new ErrorLog(() => ErrorFile);
    private static readonly DateTime StoreNow = new(2026, 10, 20, 14, 2, 0);

    private PlaytimeStore Store(Func<string, bool>? isLink = null) => new(Folder, Errors, () => StoreNow, isLink);

    private string[] SetAside() => Directory.Exists(Folder)
        ? Directory.GetFiles(Folder, "playtime_unreadable_*.json").Select(f => Path.GetFileName(f)!).OrderBy(n => n, StringComparer.Ordinal).ToArray()
        : Array.Empty<string>();

    private void Write(string text, string? name = null)
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(name ?? Store().FilePath, text, new UTF8Encoding(false));
    }

    private static string Day(int back) => Today.AddDays(-back).ToString("yyyy-MM-dd");

    [Fact]
    public void WithNoFile_TheStoreIsEmpty_AndNothingIsMade()
    {
        var store = Store();
        Assert.Empty(store.Load());
        Assert.Equal(0, Errors.Count);
        Assert.False(Directory.Exists(Folder));                          // reading makes no folder and no file
    }

    [Fact]
    public void ASaveAndALoad_RoundTrip_AtomicallyAndWithoutAByteOrderMark()
    {
        var store = Store();
        var data = new Dictionary<string, Dictionary<DateTime, int>>(StringComparer.OrdinalIgnoreCase)
        {
            [A] = new() { [Today] = 3600, [Today.AddDays(-1)] = 120 },
            [B] = new() { [Today.AddDays(-5)] = 7 },
        };
        Assert.True(store.Save(data));
        var again = Store().Load();
        Assert.Equal(new[] { A, B }, again.Keys.OrderBy(k => k, StringComparer.Ordinal));
        Assert.Equal((3600, 120), (again[A][Today], again[A][Today.AddDays(-1)]));
        Assert.Equal(7, again[B][Today.AddDays(-5)]);
        Assert.Equal(new[] { PlaytimeStore.FileName }, Directory.GetFiles(Folder).Select(Path.GetFileName));   // no temporary file left
        Assert.NotEqual(0xEF, File.ReadAllBytes(store.FilePath)[0]);
        Assert.Contains("\"version\": 1", File.ReadAllText(store.FilePath));

        data[A][Today] = 9;                                              // a second save replaces the first
        Assert.True(store.Save(data));
        Assert.Equal(9, Store().Load()[A][Today]);

        var code = SourceText.Code("Services", "PlaytimeStore.cs");     // a crash in the middle leaves the old file: a new file, then a move over it
        Assert.Contains("FileMode.CreateNew", code);
        Assert.Contains("File.Move(tmp, path, overwrite: true)", code);
        Assert.Contains("MaxFileBytes = 1024 * 1024", code);
    }

    [Fact]
    public void AFileThatIsNotJson_IsSetAside_Reported_AndNoNameReachesTheErrorLog()
    {
        Write("{ \"version\": 1, \"characters\": { \"" + A + "\": { \"2026-10-20\": 12");   // cut off in the middle
        var store = Store();
        Assert.Empty(store.Load());
        Assert.False(File.Exists(store.FilePath));
        Assert.Equal(new[] { "playtime_unreadable_2026-10-20_14-02-00.json" }, SetAside());   // kept, never deleted
        Assert.Equal(1, Errors.Count);
        Assert.DoesNotContain("Fixture", File.ReadAllText(ErrorFile));   // the log says what happened, not who
        Assert.Empty(Store().Load());                                    // and the next start finds no file at all
        Assert.Equal(1, Errors.Count);
    }

    [Theory]
    [InlineData("[1, 2]")]
    [InlineData("\"text\"")]
    [InlineData("{ \"version\": 1 }")]
    [InlineData("{ \"characters\": [] }")]
    [InlineData("{ \"characters\": { \"Fixture Alpha\": 5 } }")]
    [InlineData("")]
    public void AFileThatIsNotAPlaytimeFile_IsSetAside(string text)
    {
        Write(text);
        Assert.Empty(Store().Load());
        Assert.Single(SetAside());
        Assert.False(File.Exists(Store().FilePath));
    }

    [Fact]
    public void AFileOverOneMebibyte_IsNeverRead_ButSetAside()
    {
        const string empty = "{ \"characters\": { } }";
        Write(new string(' ', PlaytimeStore.MaxFileBytes) + empty);
        Assert.Empty(Store().Load());
        Assert.Single(SetAside());

        Write(empty + new string(' ', PlaytimeStore.MaxFileBytes - empty.Length));                  // exactly at the limit: read
        Assert.Equal(PlaytimeStore.MaxFileBytes, new FileInfo(Store().FilePath).Length);
        Assert.Empty(Store().Load());
        Assert.True(File.Exists(Store().FilePath));
        Assert.Single(SetAside());                                       // still the one from before
    }

    [Fact]
    public void WhatIsRead_IsHeldToFiveHundredCharacters()
    {
        var sb = new StringBuilder("{ \"version\": 1, \"characters\": {\n");
        for (int i = 0; i < 600; i++)
            sb.Append($"  \"Fixture {i:000}\": {{ \"{Day(0)}\": 10 }}" + (i < 599 ? ",\n" : "\n"));
        sb.Append("}}");
        Write(sb.ToString());

        var loaded = Store().Load();
        Assert.Equal(PlaytimeLedger.MaxCharacters, loaded.Count);        // the first 500 in file order
        Assert.Contains("Fixture 000", loaded.Keys);
        Assert.Contains("Fixture 499", loaded.Keys);
        Assert.DoesNotContain("Fixture 500", loaded.Keys);
        Assert.Empty(SetAside());                                        // too much is cut, not set aside
        Assert.Equal(0, Errors.Count);
    }

    [Fact]
    public void ACharacterKeepsItsFourteenNewestDays_AndAWrongValueIsDroppedNotTheFile()
    {
        var sb = new StringBuilder("{ \"version\": 1, \"characters\": {\n");
        sb.Append("  \"Fixture Long\": { " + string.Join(", ", Enumerable.Range(0, 20).Select(b => $"\"{Day(b)}\": {b + 1}")) + " },\n");
        sb.Append("  \"Fixture Case\": { \"" + Day(0) + "\": 100 },\n  \"FIXTURE CASE\": { \"" + Day(0) + "\": 50, \"" + Day(1) + "\": 25 },\n");
        sb.Append("  \"Fixture Bad\": { \"yesterday\": 5, \"" + Day(0) + "\": -5, \"" + Day(1) + "\": 0, \"" + Day(2) + "\": 99999999, \"2026-13-45\": 5 },\n");
        sb.Append("  \"\": { \"" + Day(0) + "\": 5 }, \"  \": { \"" + Day(0) + "\": 5 }, \"" + new string('x', 200) + "\": { \"" + Day(0) + "\": 5 },\n");
        sb.Append("  \"Fixture Null\": null\n}}");
        Write(sb.ToString());

        var loaded = Store().Load();
        Assert.Equal(PlaytimeLedger.KeepDays, loaded["Fixture Long"].Count);
        Assert.Equal(Today.AddDays(-(PlaytimeLedger.KeepDays - 1)), loaded["Fixture Long"].Keys.Min());   // the newest fourteen
        Assert.Equal(100 + 50 + 25, loaded["fixture case"].Values.Sum());                                  // two spellings are one character
        Assert.Equal(PlaytimeLedger.MaxDaySeconds, loaded["Fixture Bad"].Single().Value);                  // only the large one survives, capped
        Assert.DoesNotContain(loaded.Keys, k => string.IsNullOrWhiteSpace(k) || k.Length > 64);            // no empty and no absurd name
        Assert.DoesNotContain("Fixture Null", loaded.Keys);
        Assert.Empty(SetAside());
    }

    [Fact]
    public void AFileThatIsALink_IsNeverReadWrittenOrMoved()
    {
        Write("{ \"characters\": { \"" + A + "\": { \"" + Day(0) + "\": 5 } } }");
        var path = Store().FilePath;
        var before = File.ReadAllBytes(path);
        var link = Store(isLink: p => p == path);
        Assert.Empty(link.Load());                                       // not read
        Assert.False(link.Save(new() { [B] = new() { [Today] = 1 } }));   // not written through
        link.Delete();                                                   // and a link is not deleted by a Clear
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Empty(SetAside());
        Assert.Equal(new[] { PlaytimeStore.FileName }, Directory.GetFiles(Folder).Select(Path.GetFileName));

        var folderLink = Store(isLink: p => p == Folder);                // the settings folder itself is a link
        Assert.False(folderLink.Save(new() { [B] = new() { [Today] = 1 } }));
        Assert.Equal(before, File.ReadAllBytes(path));
    }

    /// <summary>C-1: a file another program holds open can't be read. "Could not read" is not "empty": the store says so, leaves the
    /// file alone (not set aside, not touched), and reads it normally once it is free.</summary>
    [Fact]
    public void AFileHeldOpen_CannotBeRead_AndTheStoreSaysSo_UntilItIsFree()
    {
        Write("{ \"version\": 1, \"characters\": { \"" + A + "\": { \"" + Day(0) + "\": 3600 } } }");
        var store = Store();
        var before = File.ReadAllBytes(store.FilePath);
        using (new FileStream(store.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.False(store.TryLoad(out var held));
            Assert.Empty(held);
            Assert.Empty(store.Load());                                                       // Load never throws: it is empty
        }
        Assert.Empty(SetAside());                                                             // a file that is merely busy is not set aside
        Assert.True(Errors.Count >= 1);
        Assert.DoesNotContain("Fixture", File.ReadAllText(ErrorFile));
        Assert.Equal(before, File.ReadAllBytes(store.FilePath));
        Assert.True(store.TryLoad(out var free));
        Assert.Equal(3600, free[A][Today]);
    }

    [Fact]
    public void NoFile_OrAFileSetAside_IsReadAsEmpty_NotAsUnreadable()
    {
        var store = Store();
        Assert.True(store.TryLoad(out var none));
        Assert.Empty(none);
        Write("this is not JSON");
        Assert.True(store.TryLoad(out var garbage));                                          // it was dealt with: set aside, and the way is free
        Assert.Empty(garbage);
        Assert.Single(SetAside());
    }

    /// <summary>Plan 23 fix wave D (D-2): a file the store can't use AND can't move aside (another program holds it open, so it
    /// can't be renamed) is not "dealt with": TryLoad says failure, the file stays where it is, and nothing is set aside. Saying
    /// success here would hand the caller an empty table to save over a file it never read.</summary>
    [Theory]
    [InlineData(false)]    // not JSON
    [InlineData(true)]     // over the size limit
    public void AnUnusableFileThatCannotBeSetAside_MakesTryLoadFail_NotSucceedWithNothing(bool oversized)
    {
        Write(oversized ? new string(' ', PlaytimeStore.MaxFileBytes) + "{ \"characters\": { } }" : "this is not JSON");
        var store = Store();
        var before = File.ReadAllBytes(store.FilePath);
        using (new FileStream(store.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read))   // readable by others, but it cannot be renamed
        {
            Assert.False(store.TryLoad(out var held));
            Assert.Empty(held);
        }
        Assert.Empty(SetAside());
        Assert.Equal(before, File.ReadAllBytes(store.FilePath));                           // still in place, untouched
        Assert.True(Errors.Count >= 1);
        Assert.DoesNotContain("Fixture", File.ReadAllText(ErrorFile));

        Assert.True(store.TryLoad(out var free));                                          // free again: it is set aside, and the way is clear
        Assert.Empty(free);
        Assert.Single(SetAside());
        Assert.False(File.Exists(store.FilePath));
    }

    /// <summary>C-1: Forget says whether the name is gone. A file it can't read or can't write still holds the name.</summary>
    [Fact]
    public void Forget_ReportsAFileItCouldNotReadOrWrite_AndTouchesNoOneElsesDays()
    {
        Write("{ \"version\": 1, \"characters\": { \"" + A + "\": { \"" + Day(0) + "\": 3600 }, \"" + B + "\": { \"" + Day(0) + "\": 100, \"" + Day(5) + "\": 50, \"" + Day(40) + "\": 7 } } }");
        var store = Store();
        var path = store.FilePath;
        var before = File.ReadAllBytes(path);
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.False(store.Forget(A));                                                    // can't read: the name may still be there
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.False(store.Forget(A));                                                    // can't replace: the name is still there
        Assert.Equal(before, File.ReadAllBytes(path));

        Assert.True(store.Forget("Fixture Nobody"));                                          // not in it: nothing to do, and nothing written
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.True(store.Forget(A.ToUpperInvariant()));                                      // ignoring case
        var after = store.Load();
        Assert.Equal(new[] { B }, after.Keys);
        Assert.Equal(3, after[B].Count);                                                      // a day older than the kept window is not pruned by a Forget
        Assert.Equal(7, after[B][Today.AddDays(-40)]);
    }

    [Fact]
    public void ASaveThatFails_LeavesTheOldFileAndNoTemporaryOne()
    {
        var store = Store();
        Assert.True(store.Save(new() { [A] = new() { [Today] = 5 } }));
        var before = File.ReadAllBytes(store.FilePath);
        using (new FileStream(store.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read))   // held open, so the move cannot replace it
            Assert.False(store.Save(new() { [A] = new() { [Today] = 6 } }));
        Assert.Equal(before, File.ReadAllBytes(store.FilePath));
        Assert.Equal(new[] { PlaytimeStore.FileName }, Directory.GetFiles(Folder).Select(Path.GetFileName));
        Assert.Equal(1, Errors.Count);
        Assert.DoesNotContain("Fixture", File.ReadAllText(ErrorFile));
    }

    [Fact]
    public void Delete_RemovesTheFileAndTheOnesSetAside_AndNothingElse()
    {
        Write("{ \"characters\": { \"" + A + "\": { \"" + Day(0) + "\": 5 } } }");
        Write("garbage", Path.Combine(Folder, "playtime_unreadable_2026-10-01_10-00-00.json"));
        Write("keep me", Path.Combine(Folder, "notes.txt"));
        Write("{}", Path.Combine(Folder, "custom_alerts.json"));
        Store().Delete();
        Assert.Equal(new[] { "custom_alerts.json", "notes.txt" }, Directory.GetFiles(Folder).Select(f => Path.GetFileName(f)!).OrderBy(n => n, StringComparer.Ordinal));
        Store().Delete();                                                // nothing left: nothing happens
        Assert.Equal(0, Errors.Count);
    }

    [Fact]
    public void Delete_AlsoRemovesTheHalfWrittenFilesACrashLeft()
    {
        Write("{}");
        Write("half", Path.Combine(Folder, "playtime.json." + Guid.NewGuid().ToString("N") + ".tmp"));
        Write("half", Path.Combine(Folder, "playtime.json.0123abcd.tmp"));
        Write("keep me", Path.Combine(Folder, "other.json.0123abcd.tmp"));
        Store().Delete();
        Assert.Equal(new[] { "other.json.0123abcd.tmp" }, Directory.GetFiles(Folder).Select(f => Path.GetFileName(f)!));
        Assert.Equal(0, Errors.Count);
    }

    /// <summary>Two files in one second must both survive: the second takes the next free name.</summary>
    [Fact]
    public void TwoUnreadableFiles_InTheSameSecond_AreBothKept()
    {
        var store = Store();                                                              // its clock stands still: one stamp
        Write("first garbage");
        Assert.Empty(store.Load());
        Write("second garbage");
        Assert.Empty(store.Load());
        Write("third garbage");
        Assert.Empty(store.Load());
        Assert.Equal(new[]
        {
            "playtime_unreadable_2026-10-20_14-02-00.json", "playtime_unreadable_2026-10-20_14-02-00_2.json", "playtime_unreadable_2026-10-20_14-02-00_3.json",
        }, SetAside());
        Assert.Equal("first garbage", File.ReadAllText(Path.Combine(Folder, "playtime_unreadable_2026-10-20_14-02-00.json")));
        Assert.Equal("second garbage", File.ReadAllText(Path.Combine(Folder, "playtime_unreadable_2026-10-20_14-02-00_2.json")));
        Assert.Equal("third garbage", File.ReadAllText(Path.Combine(Folder, "playtime_unreadable_2026-10-20_14-02-00_3.json")));
        Assert.False(File.Exists(store.FilePath));
    }

    [Fact]
    public void TheStore_NeverWritesANameToTheDebugOrErrorLog()
    {
        var code = SourceText.Code("Services", "PlaytimeStore.cs");
        foreach (var banned in new[] { "Debug.", "Console.", "Trace.", "DiagnosticsService", "PerfLog", "ex.Message" })
            Assert.DoesNotContain(banned, code);
    }

    // ── The manager ─────────────────────────────────────────────

    private static T Field<T>(object owner, string name) =>
        (T)owner.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(owner)!;

    private static ThumbnailWindow Thumb(IntPtr hwnd, string who)
    {
        var thumb = new ThumbnailWindow();
        thumb.Initialize(hwnd, who, 200, 120, -20000, -20000);
        thumb.SetTextTemplate("{name} · {week}");
        return thumb;
    }

    private static string Text(ThumbnailWindow thumb) =>
        ((TextBlock)Field<TextOverlayWindow>(thumb, "_textOverlay").FindName("NameOverlay")).Text;

    private ThumbnailManager Manager(TestSettings t, bool on, out ThumbnailWindow a, out ThumbnailWindow b, out ThumbnailWindow login)
    {
        t.Service.Settings.TrackPlaytime = on;
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service)
        {
            PlaytimeFiles = new PlaytimeStore(t.Dir.Path, Errors),
            PlaytimeClock = () => Today.AddHours(12),
        };
        a = Thumb((IntPtr)1001, A);
        b = Thumb((IntPtr)1002, B);
        login = Thumb((IntPtr)1003, "EVE");
        var mains = Field<ConcurrentDictionary<IntPtr, ThumbnailWindow>>(manager, "_thumbnails");
        mains[(IntPtr)1001] = a; mains[(IntPtr)1002] = b; mains[(IntPtr)1003] = login;
        return manager;
    }

    private string SeedFile(TestSettings t)
    {
        var path = Path.Combine(t.Dir.Path, PlaytimeStore.FileName);
        File.WriteAllText(path, "{\"version\":1,\"characters\":{\"" + A + "\":{\"" + Day(0) + "\":3600},\"" + B + "\":{\"" + Day(1) + "\":600}}}", new UTF8Encoding(false));
        return path;
    }

    [Fact]
    public void WithTheSwitchOff_NothingIsReadOrWritten_AndTheTokenShowsNothing() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = Manager(t, on: false, out var a, out var b, out var login);
        using var _a = a; using var _b = b; using var _l = login;
        try
        {
            var path = Path.Combine(t.Dir.Path, PlaytimeStore.FileName);
            File.WriteAllText(path, "this file is not JSON, and reading it would set it aside");
            var stamp = File.GetLastWriteTimeUtc(path);
            for (int i = 0; i < 400; i++) manager.TickPlaytime(1);       // more than the five minutes of a save
            manager.FlushPlaytime();
            Assert.Equal("this file is not JSON, and reading it would set it aside", File.ReadAllText(path));
            Assert.Equal(stamp, File.GetLastWriteTimeUtc(path));
            Assert.Empty(Directory.GetFiles(t.Dir.Path, "playtime_unreadable_*"));   // reading it would have set it aside
            Assert.Equal(0, manager.Playtime.CharacterCount);
            Assert.Equal((A, B, "EVE"), (Text(a), Text(b), Text(login)));   // {week} shows nothing: no dangling separator either
        }
        finally { t.Service.Dispose(); }
    });

    [Fact]
    public void WithTheSwitchOn_EachTickCountsTheCharactersThatHaveAThumbnail_AndTheTextFollows() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = Manager(t, on: true, out var a, out var b, out var login);
        using var _a = a; using var _b = b; using var _l = login;
        try
        {
            for (int i = 0; i < 90; i++) manager.TickPlaytime(60);         // 90 minutes
            Assert.Equal((5400, 5400), (manager.Playtime.WeekSeconds(A), manager.Playtime.WeekSeconds(B)));
            Assert.Equal(2, manager.Playtime.CharacterCount);               // the login screen is nobody; a name without a thumbnail is not counted
            Assert.Equal(0, manager.Playtime.WeekSeconds("EVE"));
            Assert.Equal((A + " · 1 h 30 m", B + " · 1 h 30 m", "EVE"), (Text(a), Text(b), Text(login)));

            manager.Playtime.Add("Fixture Gone", 10);                       // a character whose client has closed is not counted again
            manager.TickPlaytime(60);
            Assert.Equal(10, manager.Playtime.WeekSeconds("Fixture Gone"));
        }
        finally { t.Service.Dispose(); }
    });

    [Fact]
    public void ATick_CarriesAFraction_AndIgnoresAGapLongerThanOneTick() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = Manager(t, on: true, out var a, out var b, out var login);
        using var _a = a; using var _b = b; using var _l = login;
        try
        {
            for (int i = 0; i < 4; i++) manager.TickPlaytime(0.5);          // four half seconds are two seconds, not none
            Assert.Equal(2, manager.Playtime.WeekSeconds(A));
            manager.TickPlaytime(0);
            manager.TickPlaytime(-5);
            manager.TickPlaytime(double.NaN);
            manager.TickPlaytime(double.PositiveInfinity);
            Assert.Equal(2, manager.Playtime.WeekSeconds(A));               // no elapsed time, or an impossible one: nothing
            manager.TickPlaytime(3600);                                     // the PC slept, or the clock was stepped
            Assert.Equal(2, manager.Playtime.WeekSeconds(A));
            manager.TickPlaytime(1);                                        // and the count goes on from the next tick, without a leftover
            Assert.Equal(3, manager.Playtime.WeekSeconds(A));
        }
        finally { t.Service.Dispose(); }
    });

    [Fact]
    public void ThePlaytime_IsLoadedOnTheFirstTick_AndSavedEveryFiveMinutesAndOnFlush() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = Manager(t, on: true, out var a, out var b, out var login);
        using var _a = a; using var _b = b; using var _l = login;
        try
        {
            var path = SeedFile(t);
            Assert.Equal(0, manager.Playtime.CharacterCount);               // nothing is read before the first tick
            manager.TickPlaytime(1);
            Assert.Equal(3600 + 1, manager.Playtime.WeekSeconds(A));        // what was saved is in the week again
            Assert.Equal(600 + 1, manager.Playtime.WeekSeconds(B));
            var seeded = File.ReadAllText(path);

            for (int i = 0; i < 298; i++) manager.TickPlaytime(1);          // 299 s since the load
            Assert.Equal(seeded, File.ReadAllText(path));                   // not yet
            manager.TickPlaytime(1);                                        // 300 s
            var saved = new PlaytimeStore(t.Dir.Path, Errors).Load();
            Assert.Equal(3600 + 300, saved[A][Today]);
            Assert.Equal(300, saved[B][Today]);

            manager.TickPlaytime(1); manager.TickPlaytime(1);
            Assert.Equal(3600 + 300, new PlaytimeStore(t.Dir.Path, Errors).Load()[A][Today]);   // the next save is five minutes later
            manager.FlushPlaytime();                                        // exit
            Assert.Equal(3600 + 302, new PlaytimeStore(t.Dir.Path, Errors).Load()[A][Today]);
            var flushed = File.ReadAllText(path);
            manager.FlushPlaytime();                                        // nothing new: no write
            Assert.Equal(flushed, File.ReadAllText(path));
            Assert.Empty(SetAside());
        }
        finally { t.Service.Dispose(); }
    });

    [Fact]
    public void TurningTheSwitchOff_DropsWhatIsHeld_ClearsTheText_AndWritesNothing() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = Manager(t, on: true, out var a, out var b, out var login);
        using var _a = a; using var _b = b; using var _l = login;
        try
        {
            var path = SeedFile(t);
            manager.TickPlaytime(60);
            Assert.Equal(A + " · 1 h 1 m", Text(a));
            var before = File.ReadAllBytes(path);

            t.Service.Settings.TrackPlaytime = false;
            manager.TickPlaytime(60);
            Assert.Equal((A, B), (Text(a), Text(b)));                       // the token shows nothing at once
            Assert.Equal(0, manager.Playtime.CharacterCount);
            manager.FlushPlaytime();
            Assert.Equal(before, File.ReadAllBytes(path));                  // what was unsaved is not written once the owner turned it off

            t.Service.Settings.TrackPlaytime = true;                        // and on again reads the file afresh
            manager.TickPlaytime(1);
            Assert.Equal(3600 + 1, manager.Playtime.WeekSeconds(A));
        }
        finally { t.Service.Dispose(); }
    });

    [Fact]
    public void ForgetPlaytime_DropsTheCharacterAtOnce_FromTheLedgerTheFileAndTheText() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = Manager(t, on: true, out var a, out var b, out var login);
        using var _a = a; using var _b = b; using var _l = login;
        try
        {
            var path = SeedFile(t);
            manager.TickPlaytime(60);
            Assert.True(manager.ForgetPlaytime(A.ToUpperInvariant()));      // ignoring case
            Assert.Equal(0, manager.Playtime.WeekSeconds(A));
            var file = new PlaytimeStore(t.Dir.Path, Errors).Load();
            Assert.Equal(new[] { B }, file.Keys);                           // not waiting for the next save: the name is off the disk now
            Assert.Equal(B + " · 11 m", Text(b));
            Assert.Equal(A + " · 0 m", Text(a));
        }
        finally { t.Service.Dispose(); }
    });

    [Fact]
    public void ForgetPlaytime_WithTheSwitchOff_StillTakesTheNameOutOfTheFile_AndWritesNothingIfItIsNotThere() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = Manager(t, on: false, out var a, out var b, out var login);
        using var _a = a; using var _b = b; using var _l = login;
        try
        {
            var path = Path.Combine(t.Dir.Path, PlaytimeStore.FileName);
            manager.ForgetPlaytime(A);                                      // no file: none is made
            Assert.False(File.Exists(path));

            SeedFile(t);
            var seeded = File.ReadAllBytes(path);
            manager.ForgetPlaytime("Fixture Nobody");
            Assert.Equal(seeded, File.ReadAllBytes(path));                  // a name that is not in it: the file is not even rewritten

            manager.ForgetPlaytime(A);
            Assert.Equal(new[] { B }, new PlaytimeStore(t.Dir.Path, Errors).Load().Keys);
            Assert.Equal(0, manager.Playtime.CharacterCount);               // and still nothing is held in memory
        }
        finally { t.Service.Dispose(); }
    });

    [Fact]
    public void ClearPlaytime_DeletesTheFile_AndTheLedger_WhateverTheSwitchSays() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = Manager(t, on: true, out var a, out var b, out var login);
        using var _a = a; using var _b = b; using var _l = login;
        try
        {
            var path = SeedFile(t);
            var aside = Path.Combine(t.Dir.Path, "playtime_unreadable_2026-10-01_10-00-00.json");
            File.WriteAllText(aside, "x");
            manager.TickPlaytime(60);
            manager.ClearPlaytime();
            Assert.False(File.Exists(path));
            Assert.False(File.Exists(aside));
            Assert.Equal(0, manager.Playtime.CharacterCount);
            Assert.Equal(A + " · 0 m", Text(a));
            manager.FlushPlaytime();                                        // nothing is left to write
            Assert.False(File.Exists(path));

            t.Service.Settings.TrackPlaytime = false;                       // off: the file of an earlier time is cleared too
            manager.TickPlaytime(1);
            SeedFile(t);
            manager.ClearPlaytime();
            Assert.False(File.Exists(path));
        }
        finally { t.Service.Dispose(); }
    });

    // ── The forget path and the card ────────────────────────────

    [Fact]
    public void ForgetThisCharacter_ForgetsThePlaytime_OnlyWhenTheOwnerSaidYes() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        t.Service.Settings.TrackPlaytime = true;
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service)
        {
            PlaytimeFiles = new PlaytimeStore(t.Dir.Path, Errors),
            PlaytimeClock = () => Today.AddHours(12),
        };
        try
        {
            SeedFile(t);
            manager.TickPlaytime(1);                                        // no thumbnails: the file is loaded, nobody is counted
            var ctx = new SettingsContext(t.Service, t.Applier, new AppServices { Thumbnails = manager }, t.Host);

            t.Host.ConfirmAnswer = false;
            CharacterForget.ForgetInteractive(ctx, A);
            Assert.Equal(3600, manager.Playtime.WeekSeconds(A));            // asked first: a "no" forgets nothing

            t.Host.ConfirmAnswer = true;
            CharacterForget.ForgetInteractive(ctx, A);
            Assert.Equal(0, manager.Playtime.WeekSeconds(A));
            Assert.Equal(600, manager.Playtime.WeekSeconds(B));
            Assert.DoesNotContain(A, File.ReadAllText(Path.Combine(t.Dir.Path, PlaytimeStore.FileName)));
            Assert.Equal(new[] { string.Format(SettingsContext.Str("L.S.Character.Forgotten"), A) }, t.Host.Toasts);   // done: the plain line
        }
        finally { t.Service.Dispose(); }
    });

    private static ActionRow ClearRow() =>
        SettingsRegistry.Items.OfType<ActionRow>().Single(r => r.Id == "app.diagnostics.playtimeHistory");

    [Fact]
    public void TheCard_HasTheSwitch_AndAClearButtonThatAsksFirst_DefaultCancel() => Sta.Run(() =>
    {
        Assert.Equal("app.diagnostics", SettingsRegistry.PageOf("app.diagnostics.trackPlaytime")!.Id);
        Assert.Equal("app.diagnostics", SettingsRegistry.PageOf("app.diagnostics.playtimeHistory")!.Id);
        var toggle = SettingsRegistry.Settings.Single(s => s.Id == "app.diagnostics.trackPlaytime");
        Assert.Equal(SettingKind.Toggle, toggle.Kind);
        var clear = ClearRow().Actions.Single();
        Assert.True(clear.Confirm && clear.Destructive);                    // the button asks, and is marked as the one that deletes
        foreach (var id in new[] { "app.diagnostics.trackPlaytime", "app.diagnostics.playtimeHistory" })
            Assert.Equal(("app.diagnostics", "playtime"), (HelpTopics.ForSetting(id)!.PageId, HelpTopics.ForSetting(id)!.Id));

        using var t = new TestSettings();
        var manager = Manager(t, on: true, out var a, out var b, out var login);
        using var _a = a; using var _b = b; using var _l = login;
        try
        {
            var path = SeedFile(t);
            var ctx = new SettingsContext(t.Service, t.Applier, new AppServices { Thumbnails = manager }, t.Host);
            var vm = new ActionRowVM(ClearRow(), ctx);
            t.Host.ConfirmAnswer = false;
            vm.Buttons[0].Run();
            Assert.True(File.Exists(path));                                 // Cancel keeps the history
            Assert.Equal(new[] { SafeAnswer.Cancel }, t.Host.ConfirmSafe);   // and Enter on a fresh question is Cancel too
            Assert.DoesNotContain(A, t.Host.ConfirmBodies[0]);
            t.Host.ConfirmAnswer = true;
            vm.Buttons[0].Run();
            Assert.False(File.Exists(path));
            Assert.Equal(new[] { SettingsContext.Str("L.S.Playtime.Cleared") }, t.Host.Toasts);
        }
        finally { t.Service.Dispose(); }
    });

    [Fact]
    public void TheClearButton_WorksWithoutARunningManager_OnTheSettingsFolder()
    {
        using var t = new TestSettings();
        var path = Path.Combine(t.Service.ConfigDirectory, PlaytimeStore.FileName);
        File.WriteAllText(path, "{}");
        new ActionRowVM(ClearRow(), t.Ctx).Buttons[0].Run();
        Assert.False(File.Exists(path));
    }

    /// <summary>The exit's flush honours the switch even when no tick has seen it go off since: the guard is in FlushPlaytime itself.</summary>
    [Fact]
    public void FlushPlaytime_WithTheSwitchTurnedOffAndNoTickSince_WritesNothing() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = Manager(t, on: true, out var a, out var b, out var login);
        using var _a = a; using var _b = b; using var _l = login;
        try
        {
            var path = SeedFile(t);
            manager.TickPlaytime(1);                                        // loaded, one second counted, not saved yet
            var before = File.ReadAllBytes(path);
            t.Service.Settings.TrackPlaytime = false;                       // and no tick runs before the exit
            manager.FlushPlaytime();
            Assert.Equal(before, File.ReadAllBytes(path));
            t.Service.Settings.TrackPlaytime = true;
            manager.FlushPlaytime();                                        // the same call with the switch on does write
            Assert.NotEqual(before, File.ReadAllBytes(path));
        }
        finally { t.Service.Dispose(); }
    });

    private static readonly MethodInfo SaveNow = typeof(ThumbnailManager).GetMethod("SavePlaytime", BindingFlags.NonPublic | BindingFlags.Instance)!;

    /// <summary>C-1: a playtime.json another program holds open at the start is NOT an empty one. Nothing is counted and nothing is
    /// written over it (the stored week would be replaced by this session alone), the read is tried again a bounded number of times
    /// with one log line each, and the stored week is back as soon as the file is free.</summary>
    [Fact]
    public void AFileHeldOpenAtTheStart_IsNeverWrittenOver_IsRetriedABoundedNumberOfTimes_AndLoadsOnceFree() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = Manager(t, on: true, out var a, out var b, out var login);
        using var _a = a; using var _b = b; using var _l = login;
        try
        {
            var path = SeedFile(t);
            var seeded = File.ReadAllBytes(path);
            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                for (int i = 0; i < 400; i++) manager.TickPlaytime(1);          // far more than the five minutes of a save
                Assert.Equal(0, manager.Playtime.CharacterCount);               // nothing counted without the file
                Assert.Equal(ThumbnailManager.PlaytimeLoadAttempts, Errors.Count);   // each try is one log line, and there are only so many
                Assert.False((bool)SaveNow.Invoke(manager, null)!);             // a save refuses until a load has succeeded
                manager.FlushPlaytime();
                Assert.Equal((A, B), (Text(a), Text(b)));                       // and the text shows nothing for it
            }
            Assert.Equal(seeded, File.ReadAllBytes(path));                      // the stored week is as it was
            Assert.False((bool)SaveNow.Invoke(manager, null)!);
            Assert.Equal(seeded, File.ReadAllBytes(path));
            Assert.Empty(SetAside());

            for (int i = 0; i < 100; i++) manager.TickPlaytime(1);              // the file is free, but the tries are used up
            Assert.Equal(0, manager.Playtime.CharacterCount);
            Assert.Equal(ThumbnailManager.PlaytimeLoadAttempts, Errors.Count);  // and no more log lines

            t.Service.Settings.TrackPlaytime = false;                           // off and on again starts afresh
            manager.TickPlaytime(1);
            t.Service.Settings.TrackPlaytime = true;
            manager.TickPlaytime(1);
            Assert.Equal(3600 + 1, manager.Playtime.WeekSeconds(A));
        }
        finally { t.Service.Dispose(); }
    });

    [Fact]
    public void AFileThatIsFreeAgainWithinTheTries_IsLoaded_AndTheStoredWeekSurvivesTheNextSave() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = Manager(t, on: true, out var a, out var b, out var login);
        using var _a = a; using var _b = b; using var _l = login;
        try
        {
            var path = SeedFile(t);
            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
                for (int i = 0; i < 10; i++) manager.TickPlaytime(1);           // the first try fails, the next is not due yet
            Assert.Equal(1, Errors.Count);
            manager.TickPlaytime(ThumbnailManager.PlaytimeRetrySeconds);        // the retry is due, and the file is free
            Assert.Equal(3600 + 30, manager.Playtime.WeekSeconds(A));           // the stored week, and the time since
            manager.FlushPlaytime();
            var saved = new PlaytimeStore(t.Dir.Path, Errors).Load();
            Assert.Equal(3600 + 30, saved[A][Today]);                           // the stored hour is still in the file
            Assert.Equal(1, Errors.Count);
        }
        finally { t.Service.Dispose(); }
    });

    /// <summary>C-1: Forget says so when the name may still be in the file, with the playtime loaded or not.</summary>
    [Fact]
    public void ForgetPlaytime_SaysSoWhenTheFileCouldNotBeReadOrWritten() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = Manager(t, on: true, out var a, out var b, out var login);
        using var _a = a; using var _b = b; using var _l = login;
        try
        {
            var path = SeedFile(t);
            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
                Assert.False(manager.ForgetPlaytime(A));                        // nothing loaded yet and the file can't be read
            Assert.Contains(A, File.ReadAllText(path));
            Assert.True(manager.ForgetPlaytime(A));                             // free: gone
            Assert.DoesNotContain(A, File.ReadAllText(path));
        }
        finally { t.Service.Dispose(); }
    });

    /// <summary>C-1: the confirmation toast must not claim the playtime is gone when the file still holds it (a running app and not).</summary>
    [Fact]
    public void ForgetThisCharacter_DoesNotClaimSuccess_WhenThePlaytimeFileStillHoldsTheName() => Sta.Run(() =>
    {
        var kept = string.Format(SettingsContext.Str("L.S.Character.ForgottenPlaytimeKept"), A);
        var plain = string.Format(SettingsContext.Str("L.S.Character.Forgotten"), A);
        Assert.NotEqual(plain, kept);

        using (var t = new TestSettings())                                      // no running manager: the file in the settings folder
        {
            var path = Path.Combine(t.Service.ConfigDirectory, PlaytimeStore.FileName);
            var yesterday = DateTime.Now.AddDays(-1).ToString("yyyy-MM-dd");
            File.WriteAllText(path, "{\"version\":1,\"characters\":{\"" + A + "\":{\"" + yesterday + "\":3600}}}", new UTF8Encoding(false));
            t.Host.ConfirmAnswer = true;
            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
                CharacterForget.ForgetInteractive(t.Ctx, A);
            Assert.Equal(new[] { kept }, t.Host.Toasts);
            Assert.Contains(A, File.ReadAllText(path));                         // and the toast told the truth
        }

        using (var t = new TestSettings())                                      // a running manager
        {
            t.Service.Settings.TrackPlaytime = true;
            var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service)
            {
                PlaytimeFiles = new PlaytimeStore(t.Dir.Path, Errors),
                PlaytimeClock = () => Today.AddHours(12),
            };
            try
            {
                var path = SeedFile(t);
                var ctx = new SettingsContext(t.Service, t.Applier, new AppServices { Thumbnails = manager }, t.Host);
                t.Host.ConfirmAnswer = true;
                using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
                    CharacterForget.ForgetInteractive(ctx, A);
                Assert.Equal(new[] { kept }, t.Host.Toasts);
                Assert.Contains(A, File.ReadAllText(path));
            }
            finally { t.Service.Dispose(); }
        }
    });

    /// <summary>C-2 and C-3 through the manager: the clock far ahead at the first tick leaves the stored week alone; the far date is
    /// believed after 300 TICKS (two characters are counted in each), and not a tick sooner.</summary>
    [Fact]
    public void AClockFarAheadAtTheStart_KeepsTheStoredWeek_AndIsBelievedAfterThreeHundredTicks() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = Manager(t, on: true, out var a, out var b, out var login);
        using var _a = a; using var _b = b; using var _l = login;
        try
        {
            SeedFile(t);
            var far = Today.AddDays(40).AddHours(12);
            manager.PlaytimeClock = () => far;
            for (int i = 0; i < PlaytimeLedger.BelieveAfterRounds - 1; i++) manager.TickPlaytime(1);
            var held = manager.Playtime.Export();
            Assert.Equal(new[] { Today }, held[A].Keys);                        // the stored day is kept, nothing is counted on the far one
            Assert.Equal(3600, held[A][Today]);
            Assert.Equal(new[] { Today.AddDays(-1) }, held[B].Keys);

            manager.TickPlaytime(1);                                            // the 300th tick
            Assert.Equal(new[] { Today, far.Date }, manager.Playtime.Export()[A].Keys.OrderBy(d => d));   // D-1: the stored day is not pruned by the believed one
        }
        finally { t.Service.Dispose(); }
    });

    /// <summary>The tick's elapsed time is the scripted timestamps' difference in seconds, later minus earlier.</summary>
    [Fact]
    public void TheTick_MeasuresElapsedTimeFromTheTimestamps_LaterMinusEarlier() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = Manager(t, on: true, out var a, out var b, out var login);
        using var _a = a; using var _b = b; using var _l = login;
        try
        {
            long now = 5000;
            manager.PlaytimeTimestamp = () => now;
            var update = typeof(ThumbnailManager).GetMethod("UpdatePlaytime", BindingFlags.NonPublic | BindingFlags.Instance)!;
            update.Invoke(manager, null);                                   // the first call has nothing before it
            Assert.Equal(0, manager.Playtime.WeekSeconds(A));
            now += 3 * System.Diagnostics.Stopwatch.Frequency;                                 // three seconds later
            update.Invoke(manager, null);
            Assert.Equal((3, 3), (manager.Playtime.WeekSeconds(A), manager.Playtime.WeekSeconds(B)));
            now += System.Diagnostics.Stopwatch.Frequency / 2;              // half a second: a fraction is carried
            update.Invoke(manager, null);
            Assert.Equal(3, manager.Playtime.WeekSeconds(A));
            now += System.Diagnostics.Stopwatch.Frequency / 2;
            update.Invoke(manager, null);
            Assert.Equal(4, manager.Playtime.WeekSeconds(A));
            now += 2 * 3600L * System.Diagnostics.Stopwatch.Frequency;                         // a sleep: nothing played
            update.Invoke(manager, null);
            Assert.Equal(4, manager.Playtime.WeekSeconds(A));
        }
        finally { t.Service.Dispose(); }
    });

    /// <summary>A forget whose save failed is not lost: the name is still in the file, so the exit (or the next save) tries again.</summary>
    [Fact]
    public void ForgetPlaytime_WhoseSaveFails_IsTriedAgainAtTheNextFlush() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = Manager(t, on: true, out var a, out var b, out var login);
        using var _a = a; using var _b = b; using var _l = login;
        try
        {
            var path = SeedFile(t);
            manager.TickPlaytime(1);
            manager.FlushPlaytime();                                        // saved: nothing waits to be written
            Assert.Contains(A, File.ReadAllText(path));
            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))   // held open, so the move cannot replace it
                Assert.False(manager.ForgetPlaytime(A));                    // and it says so: the name is not gone
            Assert.Contains(A, File.ReadAllText(path));                     // the save failed: the name is still on disk
            Assert.Equal(0, manager.Playtime.WeekSeconds(A));
            manager.FlushPlaytime();                                        // the exit
            Assert.DoesNotContain(A, File.ReadAllText(path));
            Assert.Contains(B, File.ReadAllText(path));
        }
        finally { t.Service.Dispose(); }
    });

    /// <summary>Forget this character with no running app (the settings opened alone) takes the name out of the file too.</summary>
    [Fact]
    public void ForgetThisCharacter_WithoutARunningManager_TakesTheNameOutOfTheFile()
    {
        using var t = new TestSettings();
        var path = Path.Combine(t.Service.ConfigDirectory, PlaytimeStore.FileName);
        var yesterday = DateTime.Now.AddDays(-1).ToString("yyyy-MM-dd");   // inside the kept days at any hour
        File.WriteAllText(path, "{\"version\":1,\"characters\":{\"" + A + "\":{\"" + yesterday + "\":3600},\"" + B + "\":{\"" + yesterday + "\":600}}}", new UTF8Encoding(false));
        t.Host.ConfirmAnswer = true;
        CharacterForget.ForgetInteractive(t.Ctx, A);
        var after = File.ReadAllText(path);
        Assert.DoesNotContain(A, after);
        Assert.Contains(B, after);
        Assert.Null(t.Ctx.Services.Thumbnails);                              // and it really was the no-manager path
    }

    /// <summary>App.xaml.cs can't run in a test. The player's data is flushed beside the alert history's, before the disposals.</summary>
    [Fact]
    public void TheExit_FlushesThePlaytime_BesideTheAlertHistory_BeforeAnyDisposal()
    {
        var app = File.ReadAllText(RepoPaths.File("App.xaml.cs")).Replace("\r\n", "\n");
        int exit = app.IndexOf("protected override void OnExit(", StringComparison.Ordinal);
        var body = app[exit..];
        int history = body.IndexOf("_alertHistory?.Flush(", StringComparison.Ordinal);
        int playtime = body.IndexOf("_thumbnailManager?.FlushPlaytime();", StringComparison.Ordinal);
        int firstDisposal = body.IndexOf("_commandServer?.Dispose();", StringComparison.Ordinal);
        Assert.True(history > 0 && history < playtime && playtime < firstDisposal, "the history's flush, then the playtime's, then the disposals");
    }

    // ── The key, the strings, the wiring ────────────────────────

    [Fact]
    public void TrackPlaytime_IsOffInAnOlderFile_AndSurvivesASave() =>
        NewKeys.OlderFileLoads("TrackPlaytime", s => s.TrackPlaytime, false, s => s.TrackPlaytime = true, true);

    [Fact]
    public void TheWordsAndTheHelp_AreInNineLanguages()
    {
        var keys = new[]
        {
            "L.S.Sec.app.diagnostics.playtime", "L.S.app.diagnostics.trackPlaytime", "L.S.app.diagnostics.trackPlaytime.Desc",
            "L.S.app.diagnostics.playtimeHistory", "L.S.app.diagnostics.playtimeHistory.Desc", "L.S.Act.app.diagnostics.clearPlaytime",
            "L.S.Act.app.diagnostics.clearPlaytime.Confirm", "L.S.Playtime.Cleared", "L.S.Character.ForgottenPlaytimeKept",
            "L.Help.app.diagnostics.playtime.Title", "L.Help.app.diagnostics.playtime.Body",
        };
        NewKeys.InNineLanguages(keys);
        foreach (var language in new[] { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" })
        {
            var strings = TestStrings.LoadLabels(language);
            // The word is code, not language: a translation that changed it would build a template nothing reads.
            foreach (var key in new[] { "L.S.thumbs.text.template.Desc", "L.Help.thumbs.text.template.Body", "L.S.app.diagnostics.trackPlaytime.Desc" })
                Assert.Contains("{week}", strings[key]);
            Assert.Contains("playtime.json", strings["L.S.app.diagnostics.trackPlaytime.Desc"]);   // the file is named where the owner decides
            Assert.Contains("**" + strings["L.S.app.diagnostics.trackPlaytime"] + "**", strings["L.Help.app.diagnostics.playtime.Body"]);
            Assert.Contains("**" + strings["L.S.Act.app.diagnostics.clearPlaytime"] + "**", strings["L.Help.app.diagnostics.playtime.Body"]);
            // The last paragraph (plan 23 fix wave A): Clear and Forget touch the file with the switch off, and a move between the
            // portable folder and AppData leaves the old copy. The button is named by its own title, and AppData is code.
            var body = strings["L.Help.app.diagnostics.playtime.Body"];
            Assert.Equal(2, body.Split("**" + strings["L.S.Act.app.diagnostics.clearPlaytime"] + "**").Length - 1);
            Assert.Contains("AppData", body);
            Assert.True(body.Split("playtime.json").Length - 1 >= 2, language);        // named at the file's first mention and again in the new paragraph
        }
    }

    [Fact]
    public void TheSessionTimerTick_FeedsThePlaytime_TheExitFlushesIt_AndTheForgetPathForgetsIt()
    {
        var manager = SourceText.Code("Services", "ThumbnailManager.cs");
        int at = manager.IndexOf("private void UpdateSessionTimers()", StringComparison.Ordinal);
        var tick = manager[at..manager.IndexOf("\n    }", at, StringComparison.Ordinal)];
        Assert.Contains("UpdatePlaytime();", tick);                          // the existing one-second tick, no new timer
        int first = manager.IndexOf("public PlaytimeLedger Playtime", StringComparison.Ordinal);
        var block = manager[first..at];                                      // the playtime members, just above the session timer
        Assert.DoesNotContain("DispatcherTimer", block);
        Assert.Contains("ThumbnailMenu.HasCharacter(", block);               // a login screen is nobody
        Assert.Contains("_settings.Settings.TrackPlaytime", block);          // the live reader of the key
        at = manager.IndexOf("public void Dispose()", StringComparison.Ordinal);
        var dispose = manager[at..manager.IndexOf("_focusTimer?.Stop();", at, StringComparison.Ordinal)];
        Assert.Contains("FlushPlaytime();", dispose);
        Assert.Contains("tm.ForgetPlaytime(name);", SourceText.Code("SettingsUi", "Pages", "Clients", "CharacterForget.cs"));
        Assert.Contains("public void SetWeek(string? text) => _textOverlay?.SetWeek(text);", SourceText.Code("Views", "ThumbnailWindow.cs"));
        Assert.DoesNotContain("SetWeek", SourceText.Code("Views", "CropWindow.xaml.cs"));
        Assert.Contains("[TextTemplate.WeekToken] = _week,", SourceText.Code("Views", "TextOverlayWindow.xaml.cs"));
    }

    [Fact]
    public void ThePlaytimeFile_IsNotInABugReport_OrAShareCode_OrABackup()
    {
        Assert.Empty(BugReportSources.LogFileNames(new[] { PlaytimeStore.FileName, "playtime_unreadable_2026-10-01_10-00-00.json", "playtime.json.tmp" }));
        foreach (var path in new[]
        {
            new[] { "SettingsUi", "Pages", "BugReportSources.cs" }, new[] { "Services", "BugReport.cs" }, new[] { "Services", "ShareCode.cs" },
            new[] { "Services", "ProfileCode.cs" }, new[] { "SettingsUi", "SettingsBackup.cs" }, new[] { "Services", "SettingsRestore.cs" },
        })
            Assert.DoesNotContain("playtime", SourceText.Code(path), StringComparison.OrdinalIgnoreCase);

        // The words the file holds are names; a settings export holds the switch, never the file.
        var s = new AppSettings { TrackPlaytime = true };
        var json = SettingsService.Canonical(s);
        Assert.Contains("\"TrackPlaytime\": 1", json);
        Assert.DoesNotContain(PlaytimeStore.FileName, json);
    }
}
