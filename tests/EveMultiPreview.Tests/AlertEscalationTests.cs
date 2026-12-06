using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #29: a critical alert nobody looked at has its sound repeated, louder, a set number of times, and
/// not once more after the alert was seen or its client closed.</summary>
public class AlertEscalationTests
{
    private const string Alpha = "Fixture Alpha", Bravo = "Fixture Bravo Two";
    private static readonly DateTime T0 = new(2026, 10, 11, 12, 0, 0, DateTimeKind.Utc);
    private static DateTime At(double seconds) => T0.AddSeconds(seconds);
    private static bool Never(string who, string type) => false;

    private static AppSettings On(int after = 20, int repeats = 3) =>
        new() { EscalationEnabled = true, EscalationAfterSeconds = after, EscalationRepeats = repeats };

    private static UnseenAlert Critical(string who, double atSeconds = 0, string type = "attack") => new(At(atSeconds), who, type, "critical");

    /// <summary>Escalation on, and "Play a sound" on as well: a sound that is asked for can be played.</summary>
    private static AppSettings Sounding(int after = 20, int repeats = 3)
    {
        var s = On(after, repeats);
        s.EnableAlertSounds = true;
        return s;
    }

    [Fact]
    public void SwitchedOff_NothingIsEverDue()
    {
        var e = new AlertEscalation();
        Assert.False(AlertEscalation.Needed(new AppSettings()));
        Assert.Null(e.Due(new[] { Critical(Alpha) }, new AppSettings(), At(3600), Never, soundsHeld: false));
        Assert.Equal(0, e.Chains);
    }

    [Fact]
    public void ACriticalAlertNobodyLookedAt_IsRepeatedAfterEachWait_UpToTheNumber_ThenHandedOffOnce()
    {
        var e = new AlertEscalation();
        var handedOff = new List<UnseenAlert>();
        e.HandOff = handedOff.Add;
        var unseen = new[] { Critical(Alpha) };
        var s = On(after: 20, repeats: 3);
        Assert.True(AlertEscalation.Needed(s));

        Assert.Null(e.Due(unseen, s, At(19), Never, false));
        for (int number = 1; number <= 3; number++)
        {
            var due = e.Due(unseen, s, At(20 * number), Never, false);
            Assert.Equal((Alpha, "attack", number), (due!.Alert.Character, due.Alert.EventKey, due.Number));
            e.Played(due, At(20 * number));
            Assert.Null(e.Due(unseen, s, At((20 * number) + 19), Never, false));
        }
        Assert.Empty(handedOff);
        Assert.Null(e.Due(unseen, s, At(80), Never, false));           // no fourth repeat …
        Assert.Equal(unseen[0], handedOff.Single());                   // … the hand-off, once
        Assert.Null(e.Due(unseen, s, At(500), Never, false));
        Assert.Single(handedOff);
    }

    /// <summary>Review Focus 4: the moment the alert is seen, or its client is gone, nothing more is due. The list of
    /// unseen alerts is asked afresh at every look, as App's tick asks it.</summary>
    [Theory]
    [InlineData(true)]       // the client came to the front
    [InlineData(false)]      // the client closed
    public void OnceTheAlertIsSeen_OrItsClientIsGone_NothingMoreIsDue(bool seen)
    {
        var now = T0;
        var attention = new AlertAttention(() => now);
        attention.Raised(Alpha, "attack", "critical", clientInFront: false);
        var e = new AlertEscalation();
        var s = On();

        var first = e.Due(attention.Unseen(), s, At(20), Never, false);
        Assert.NotNull(first);
        e.Played(first!, At(20));
        Assert.Equal(1, e.Chains);

        if (seen) attention.Seen(Alpha); else attention.Gone(Alpha);
        Assert.Null(e.Due(attention.Unseen(), s, At(40), Never, false));
        Assert.Null(e.Due(attention.Unseen(), s, At(4000), Never, false));
        Assert.Equal(0, e.Chains);                                     // and nothing of it is kept

        // A new alert on that client is a new chain, timed from the new alert.
        now = At(5000);
        attention.Raised(Alpha, "attack", "critical", clientInFront: false);
        Assert.Null(e.Due(attention.Unseen(), s, At(5019), Never, false));
        Assert.Equal(1, e.Due(attention.Unseen(), s, At(5020), Never, false)!.Number);
    }

    /// <summary>Plan 38: --mark-alerts-seen takes every alert off at once; a chain that was running stops there, with no more
    /// repeats and no hand-off for an alert the player has dealt with.</summary>
    [Fact]
    public void AfterSeeAll_TheChainEnds_NoMoreRepeats_AndNoHandOff()
    {
        var now = T0;
        var attention = new AlertAttention(() => now);
        attention.Raised(Alpha, "attack", "critical", clientInFront: false);
        attention.Raised(Bravo, "attack", "critical", clientInFront: false);
        var e = new AlertEscalation();
        var handedOff = new List<UnseenAlert>();
        e.HandOff = handedOff.Add;
        var s = On(after: 20, repeats: 1);

        var first = e.Due(attention.Unseen(), s, At(20), Never, false);
        Assert.NotNull(first);
        e.Played(first!, At(20));
        Assert.Equal(2, e.Chains);

        Assert.Equal(2, attention.SeeAll());
        Assert.Null(e.Due(attention.Unseen(), s, At(40), Never, false));
        Assert.Null(e.Due(attention.Unseen(), s, At(4000), Never, false));      // well past the hand-off time too
        Assert.Empty(handedOff);
        Assert.Equal(0, e.Chains);
    }

    [Fact]
    public void OnlyCriticalAlerts_AreRepeated()
    {
        var e = new AlertEscalation();
        var unseen = new[]
        {
            new UnseenAlert(T0, Alpha, "mine_cargo_full", "warning"),
            new UnseenAlert(T0, Alpha, "system_change", "info"),
            new UnseenAlert(T0, Bravo, "custom:ab12cd34", "CRITICAL"),      // a rule of the player's own, set to critical
        };
        var due = e.Due(unseen, On(), At(20), Never, false);
        Assert.Equal((Bravo, "custom:ab12cd34"), (due!.Alert.Character, due.Alert.EventKey));
        Assert.Equal(1, e.Chains);
    }

    /// <summary>Under fire, the same alert comes again every few seconds. That is one chain, from the oldest.</summary>
    [Fact]
    public void SeveralAlertsOfOneEventOnOneClient_AreRepeatedAsOne()
    {
        var e = new AlertEscalation();
        var unseen = new[] { Critical(Alpha, 12), Critical(Alpha, 6), Critical(Alpha, 0), Critical("FIXTURE alpha", 18) };
        var s = On();
        Assert.Null(e.Due(unseen, s, At(19), Never, false));
        var due = e.Due(unseen, s, At(20), Never, false);
        Assert.Equal(At(0), due!.Alert.TimeUtc);
        e.Played(due, At(20));
        Assert.Null(e.Due(unseen, s, At(30), Never, false));          // not one repeat per alert
        Assert.Equal(1, e.Chains);
    }

    [Fact]
    public void WhenSeveralClientsAreDue_OneIsPlayedALook()
    {
        var e = new AlertEscalation();
        var unseen = new[] { Critical(Alpha), Critical(Bravo, 1) };
        var s = On();
        Assert.Null(e.Due(unseen, s, At(2), Never, false));           // both are followed from their alerts
        var first = e.Due(unseen, s, At(30), Never, false);
        Assert.Equal(Alpha, first!.Alert.Character);                  // the one that has waited longest
        e.Played(first, At(30));
        var second = e.Due(unseen, s, At(31), Never, false);
        Assert.Equal(Bravo, second!.Alert.Character);
        e.Played(second, At(31));
        Assert.Null(e.Due(unseen, s, At(32), Never, false));
    }

    /// <summary>A repeat that was due but not played (an event's sound quiet time, a sound that could not start yet)
    /// is not counted: it is due again at the next look.</summary>
    [Fact]
    public void ARepeatThatWasNotPlayed_IsDueAgain()
    {
        var e = new AlertEscalation();
        var unseen = new[] { Critical(Alpha) };
        var s = On();
        Assert.Equal(1, e.Due(unseen, s, At(20), Never, false)!.Number);
        Assert.Equal(1, e.Due(unseen, s, At(21), Never, false)!.Number);
        e.Played(e.Due(unseen, s, At(22), Never, false)!, At(22));
        Assert.Null(e.Due(unseen, s, At(41), Never, false));
        Assert.Equal(2, e.Due(unseen, s, At(42), Never, false)!.Number);     // 20 s after the repeat that did play
    }

    [Fact]
    public void MutingTheCharacter_OrSnoozingTheEvent_EndsTheChainForGood()
    {
        var e = new AlertEscalation();
        var unseen = new[] { Critical(Alpha), Critical(Bravo) };
        var s = On();
        bool quiet = true;
        Func<string, string, bool> alphaQuieted = (who, type) => quiet && who == Alpha && type == "attack";
        Assert.Equal(Bravo, e.Due(unseen, s, At(20), alphaQuieted, false)!.Alert.Character);
        quiet = false;                                                // unmuted again: the old alert is not taken up again
        e.Played(e.Due(unseen, s, At(21), alphaQuieted, false)!, At(21));
        Assert.Null(e.Due(unseen, s, At(30), alphaQuieted, false));
    }

    [Fact]
    public void WhileSoundsAreHeld_NothingIsDue_AndTheChainWaits()
    {
        var e = new AlertEscalation();
        var handedOff = 0;
        e.HandOff = _ => handedOff++;
        var unseen = new[] { Critical(Alpha) };
        var s = On();
        Assert.Null(e.Due(unseen, s, At(20), Never, soundsHeld: true));
        Assert.Null(e.Due(unseen, s, At(900), Never, soundsHeld: true));
        Assert.Equal(0, handedOff);
        Assert.Equal(1, e.Due(unseen, s, At(901), Never, soundsHeld: false)!.Number);    // do-not-disturb ended
    }

    /// <summary>A repeat that was asked for and put off (its event's sound quiet time) goes behind the others that are
    /// due: one chain that has to wait does not keep a younger one waiting with it.</summary>
    [Fact]
    public void ARepeatThatWasPutOff_GoesBehindTheOthersThatAreDue()
    {
        var e = new AlertEscalation();
        var unseen = new[] { Critical(Alpha), Critical(Bravo, 5) };
        var s = On();
        Assert.Null(e.Due(unseen, s, At(6), Never, false));
        var alpha = e.Due(unseen, s, At(24), Never, false);
        Assert.Equal(Alpha, alpha!.Alert.Character);
        e.PutOff(alpha, At(24));                                      // not now
        var bravo = e.Due(unseen, s, At(25), Never, false);
        Assert.Equal((Bravo, 1), (bravo!.Alert.Character, bravo.Number));    // the younger one, the second it is due
        e.Played(bravo, At(25));
        var again = e.Due(unseen, s, At(26), Never, false);
        Assert.Equal((Alpha, 1), (again!.Alert.Character, again.Number));    // put off is not counted: still its first repeat
        e.PutOff(again, At(26));
        Assert.Equal(Alpha, e.Due(unseen, s, At(44), Never, false)!.Alert.Character);
        // Both due at 45: Bravo was asked at 25, Alpha at 26. The one asked longest ago comes first.
        Assert.Equal((Bravo, 2), (e.Due(unseen, s, At(45), Never, false)!.Alert.Character, e.Due(unseen, s, At(45), Never, false)!.Number));
        e.PutOff(new AlertEscalation.Repeat(Critical("Fixture Delta"), 1), At(45));     // a chain that is not followed: nothing happens
        Assert.Equal(2, e.Chains);
    }

    /// <summary>The ruling on old alerts: a feature the player just switched on does not shout about the past in the
    /// same second. A chain first found later than one repeat time after its alert is timed from that look.</summary>
    [Fact]
    public void AnAlertFirstFoundLongAfterItWasRaised_IsTimedFromThatLook()
    {
        var e = new AlertEscalation();
        var unseen = new[] { Critical(Alpha, -7200) };                // two hours old when escalation is switched on
        var s = On();
        Assert.Null(e.Due(unseen, s, At(0), Never, false));           // nothing at that look
        Assert.Null(e.Due(unseen, s, At(19), Never, false));
        Assert.Equal(1, e.Due(unseen, s, At(20), Never, false)!.Number);     // its first repeat one repeat time later

        // Found within one repeat time of its alert, a chain is timed from the alert, as ever.
        var prompt = new AlertEscalation();
        Assert.Equal(1, prompt.Due(new[] { Critical(Bravo) }, s, At(20), Never, false)!.Number);
        var late = new AlertEscalation();
        Assert.Null(late.Due(new[] { Critical(Bravo) }, s, At(20.5), Never, false));
        Assert.Null(late.Due(new[] { Critical(Bravo) }, s, At(40), Never, false));
        Assert.Equal(1, late.Due(new[] { Critical(Bravo) }, s, At(40.5), Never, false)!.Number);
    }

    /// <summary>A chain belongs to the alerts it was started for. When the player looked and the client is attacked
    /// again, all between two looks of the timer, the alert that is unseen now is newer than every alert the old
    /// chain knew: it is a new alert, and gets every repeat again, counted from one.</summary>
    [Fact]
    public void AnAlertRaisedAfterThePlayerLooked_StartsAFreshChain()
    {
        var now = T0;
        var attention = new AlertAttention(() => now);
        attention.Raised(Alpha, "attack", "critical", clientInFront: false);
        var e = new AlertEscalation();
        int handedOff = 0;
        e.HandOff = _ => handedOff++;
        var s = On(after: 20, repeats: 3);
        Assert.Null(e.Due(attention.Unseen(), s, At(1), Never, false));
        for (int number = 1; number <= 3; number++)
        {
            var due = e.Due(attention.Unseen(), s, At(20 * number), Never, false);
            Assert.Equal(number, due!.Number);
            e.Played(due, At(20 * number));
        }
        Assert.Null(e.Due(attention.Unseen(), s, At(80), Never, false));     // the chain is finished, and handed off
        Assert.Equal(1, handedOff);

        attention.Seen(Alpha);                                               // the player looks …
        now = At(80.5);
        attention.Raised(Alpha, "attack", "critical", clientInFront: false); // … and the client is attacked again
        Assert.Null(e.Due(attention.Unseen(), s, At(81), Never, false));
        Assert.Null(e.Due(attention.Unseen(), s, At(100), Never, false));
        for (int number = 1; number <= 3; number++)
        {
            var due = e.Due(attention.Unseen(), s, At(80.5 + (20 * number)), Never, false);
            Assert.Equal(number, due!.Number);                               // three repeats again
            e.Played(due, At(80.5 + (20 * number)));
        }
        Assert.Null(e.Due(attention.Unseen(), s, At(161), Never, false));
        Assert.Equal(2, handedOff);
        Assert.Equal(1, e.Chains);
    }

    /// <summary>Only an alert that came after the player looked starts afresh. When the alert a chain was started for
    /// is merely let go (a character keeps twenty at most), the oldest unseen alert of that kind is another one the
    /// chain already knew, even one raised after the chain's last sound: the chain goes on where it was.</summary>
    [Fact]
    public void WhenTheOldestAlertOfAChainIsAnotherOneItKnew_TheChainGoesOn()
    {
        var e = new AlertEscalation();
        var s = On();
        var first = new[] { Critical(Alpha, 0) };
        Assert.Null(e.Due(first, s, At(1), Never, false));
        e.Played(e.Due(first, s, At(20), Never, false)!, At(20));
        var both = new[] { Critical(Alpha, 0), Critical(Alpha, 30) }; // attacked again, after the first repeat
        Assert.Null(e.Due(both, s, At(31), Never, false));
        var one = new[] { Critical(Alpha, 30) };                      // the alert of second 0 is let go; that of second 30 is the oldest now
        Assert.Null(e.Due(one, s, At(39), Never, false));
        Assert.Equal(2, e.Due(one, s, At(40), Never, false)!.Number); // still the second repeat, 20 s after the first
        Assert.Equal(1, e.Chains);
    }

    /// <summary>"After the last repeat MultiPreview stays quiet until you have looked." A client under fire for ten
    /// minutes that nobody looks at gets an alert every few seconds, and a character keeps the newest twenty: the
    /// alerts the chain was started for are long let go. That is no look: the repeats do not start again.</summary>
    [Fact]
    public void UnderFireForLongerThanACharactersAlertsAreKept_TheRepeatsDoNotStartAgain()
    {
        var now = T0;
        var attention = new AlertAttention(() => now);
        var t = new Ticker();
        int handedOff = 0;
        t.E.HandOff = _ => handedOff++;
        for (int second = 0; second <= 600; second++)
        {
            now = At(second);
            if (second % 6 == 0) attention.Raised(Alpha, "attack", "critical", clientInFront: false);
            t.Unseen = attention.Unseen();
            t.Tick(second);
        }
        Assert.Equal(AlertAttention.MaxPerCharacter, attention.Unseen().Count);
        Assert.True(attention.Unseen().Min(a => a.TimeUtc) > At(400));           // every alert of the first minutes was let go
        Assert.Equal(new[] { (20.0, 1), (40.0, 2), (60.0, 3) }, t.Of(Alpha));
        Assert.Equal(1, handedOff);

        attention.Seen(Alpha);                                                   // the player looks, and it goes on
        now = At(606);
        attention.Raised(Alpha, "attack", "critical", clientInFront: false);
        for (int second = 607; second <= 650; second++)
        {
            t.Unseen = attention.Unseen();
            t.Tick(second);
        }
        Assert.Equal(new[] { (626.0, 1), (646.0, 2) }, t.Of(Alpha).Skip(3));     // a new alert: repeated again, from one
    }

    // ── one tick of App's timer ───────────────────────────────────────────────

    /// <summary>App's side of a tick, recorded: who was asked what, and every sound that was asked for. No sound is
    /// played, and the clock is the number handed to <see cref="Tick"/>.</summary>
    private sealed class Ticker
    {
        public readonly AlertEscalation E = new();
        public AppSettings S = Sounding();
        public IReadOnlyList<UnseenAlert> Unseen = Array.Empty<UnseenAlert>();
        public Func<string, string, bool> Quieted = Never;
        public bool Held, DoNotDisturb;
        public Func<AlertEscalation.Repeat, double, SoundResult> Answer = (_, _) => SoundResult.Played;
        public readonly List<(double At, string Who, int Number, int Volume)> Asked = new();
        /// <summary>Every repeat the tick told the border flash about (IDEAS P82 (1)), in the order of the calls made, the
        /// sound's ones included: "play" and "flash" read in order.</summary>
        public readonly List<string> Calls = new();
        public readonly List<(double At, string Who, int Number)> Flashed = new();
        public Action<AlertEscalation.Repeat>? FlashThrows;
        public int UnseenAsked, HeldAsked, DoNotDisturbAsked;
        /// <summary>What a tick caught and handed on (App logs it). A test that expects none of it fails at once.</summary>
        public readonly List<Exception> Failed = new();
        public bool ExpectsFailures;

        public void Tick(double seconds)
        {
            int before = Failed.Count;
            E.Tick(S, At(seconds),
                unseen: () => { UnseenAsked++; return Unseen; },
                quieted: (who, type) => Quieted(who, type),
                soundsHeld: () => { HeldAsked++; return Held; },
                doNotDisturb: () => { DoNotDisturbAsked++; return DoNotDisturb; },
                play: (due, volume) =>
                {
                    Asked.Add((seconds, due.Alert.Character, due.Number, volume));
                    Calls.Add("play");
                    return Answer(due, seconds);
                },
                failed: Failed.Add,
                flash: due =>
                {
                    Calls.Add("flash");
                    Flashed.Add((seconds, due.Alert.Character, due.Number));
                    FlashThrows?.Invoke(due);
                });
            if (!ExpectsFailures && Failed.Count > before) throw new InvalidOperationException("a tick failed", Failed[^1]);
        }

        public void Ticks(double from, double to) { for (double t = from; t <= to; t++) Tick(t); }

        /// <summary>When each sound was asked for, and which repeat it was, for one character.</summary>
        public (double At, int Number)[] Of(string who) => Asked.Where(a => a.Who == who).Select(a => (a.At, a.Number)).ToArray();
    }

    /// <summary>Mutant "the hold inverted": while do-not-disturb holds a critical alert's sound, a tick asks for no
    /// sound at all, and the chain waits for it to end.</summary>
    [Fact]
    public void WhileSoundsAreHeld_ATickAsksForNoSound_AndTheChainWaits()
    {
        var t = new Ticker { Unseen = new[] { Critical(Alpha) }, Held = true };
        t.Ticks(1, 300);
        Assert.Empty(t.Asked);
        Assert.Equal(300, t.HeldAsked);                                // asked afresh at every tick
        t.Held = false;
        t.Ticks(301, 302);
        Assert.Equal(new[] { (301.0, 1) }, t.Of(Alpha));
    }

    /// <summary>IDEAS P82 (1): each repeat that is counted tells the border flash, once, after its sound was asked for: the
    /// flash is told which alert (character, event) and which repeat. Mutants "no flash told", "told before the sound",
    /// "told twice".</summary>
    [Fact]
    public void EachCountedRepeat_FlashesTheBorderAgain_OnceAndAfterItsSound()
    {
        var t = new Ticker { Unseen = new[] { Critical(Alpha) } };
        t.Ticks(1, 70);
        Assert.Equal(new[] { (20.0, Alpha, 1), (40.0, Alpha, 2), (60.0, Alpha, 3) }, t.Flashed);
        Assert.Equal(new[] { "play", "flash", "play", "flash", "play", "flash" }, t.Calls);
    }

    /// <summary>A repeat that was put off (its event's sound quiet time) is asked for again every look: it flashes
    /// nothing then, or the border would flash once a second. It flashes when it is counted. Mutant "flash on Later".</summary>
    [Fact]
    public void APutOffRepeat_FlashesNothing_UntilItIsCounted()
    {
        var t = new Ticker { Unseen = new[] { Critical(Alpha) } };
        t.Answer = (_, at) => at < 23 ? SoundResult.Later : SoundResult.Played;
        t.Ticks(1, 25);
        Assert.Equal(new[] { 20.0, 21.0, 22.0, 23.0 }, t.Asked.Select(a => a.At));
        Assert.Equal(new[] { (23.0, Alpha, 1) }, t.Flashed);
    }

    /// <summary>While do-not-disturb holds the sounds no repeat is due, so none flashes the border (and none is waiting
    /// to flash once the hold ends beyond the one that is due then).</summary>
    [Fact]
    public void WhileSoundsAreHeld_NoRepeatFlashesTheBorder()
    {
        var t = new Ticker { Unseen = new[] { Critical(Alpha) }, Held = true };
        t.Ticks(1, 300);
        Assert.Empty(t.Flashed);
        t.Held = false;
        t.Ticks(301, 302);
        Assert.Equal(new[] { (301.0, Alpha, 1) }, t.Flashed);
    }

    /// <summary>A repeat with no sound to play ("Play a sound" off, no file) is counted as done: it is still a repeat, and
    /// the border is the one thing the player has left to see it by.</summary>
    [Fact]
    public void ARepeatWithNoSoundToPlay_StillFlashesTheBorder()
    {
        var t = new Ticker { Unseen = new[] { Critical(Alpha) } };
        t.Answer = (_, _) => SoundResult.Never;
        t.Ticks(1, 70);
        Assert.Equal(3, t.Flashed.Count);
    }

    /// <summary>A flash that throws is caught like any step of the tick and handed to "failed". The repeat was counted
    /// before it, so it is not asked for again, and the next repeat comes in its turn.</summary>
    [Fact]
    public void AFlashThatThrows_IsCaught_AndTheRepeatIsStillCounted()
    {
        var t = new Ticker { Unseen = new[] { Critical(Alpha) }, ExpectsFailures = true };
        t.FlashThrows = _ => throw new InvalidOperationException("fixture");
        t.Ticks(1, 70);
        Assert.Equal(3, t.Failed.Count);
        Assert.Equal(new[] { (20.0, 1), (40.0, 2), (60.0, 3) }, t.Of(Alpha));
    }

    /// <summary>A step that fails at every look is told once (the tray's error count must not rise once a second). The
    /// memory of it ends where the chains are let go: with the repeats switched off, and at Forget. So a failure after
    /// that is a new one and is told. Mutants "Forget keeps it", "the switched-off tick keeps it".</summary>
    [Fact]
    public void AFailureAfterForgetOrAfterTheRepeatsWereSwitchedOff_IsTold_AsANewOne()
    {
        var e = new AlertEscalation();
        var told = new List<Exception>();
        var s = Sounding();
        void Tick(double seconds) => e.Tick(s, At(seconds), () => throw new InvalidOperationException("fixture"), Never,
            () => false, () => false, (_, _) => SoundResult.Played, told.Add);

        Tick(1);
        Tick(2);
        Tick(3);
        Assert.Single(told);                                           // a failure that goes on is told once

        e.Forget();                                                    // App, the moment the repeats are switched off
        Tick(4);
        Assert.Equal(2, told.Count);                                   // the failing step is told again at once

        s.EscalationEnabled = false;                                   // and the tick that finds them off
        Tick(5);
        s.EscalationEnabled = true;
        Tick(6);
        Assert.Equal(3, told.Count);
        Tick(7);
        Assert.Equal(3, told.Count);                                   // and once more it goes on quietly
    }

    /// <summary>No flash handed in (the seam is optional): the tick is what it was.</summary>
    [Fact]
    public void WithoutAFlash_TheTickPlaysAsBefore()
    {
        var e = new AlertEscalation();
        var asked = new List<int>();
        e.Tick(Sounding(), At(20), () => new[] { Critical(Alpha) }, Never, () => false, () => false,
            (due, _) => { asked.Add(due.Number); return SoundResult.Played; }, ex => throw ex);
        Assert.Equal(new[] { 1 }, asked);
    }

    /// <summary>What the sound answers decides what becomes of the repeat. Later (its event's sound quiet time): put
    /// off, asked for again, not counted. Played: counted, and the next one is one wait from then.</summary>
    [Fact]
    public void APutOffRepeat_IsAskedForAgain_AndAPlayedOne_IsCountedFromWhenItPlayed()
    {
        var t = new Ticker { Unseen = new[] { Critical(Alpha) } };
        t.Answer = (_, at) => at < 23 ? SoundResult.Later : SoundResult.Played;
        t.Ticks(1, 70);
        Assert.Equal(new[] { (20.0, 1), (21.0, 1), (22.0, 1), (23.0, 1), (43.0, 2), (63.0, 3) }, t.Of(Alpha));
    }

    /// <summary>The ruling on "Play a sound" off: a repeat counts as done without a sound. The sound path answers
    /// Never then, and the chain runs out in silence; when the sounds come back nothing of it plays.</summary>
    [Fact]
    public void WithNoSoundToPlay_TheChainRunsOutInSilence_AndNothingPlaysWhenSoundsComeBack()
    {
        var t = new Ticker { Unseen = new[] { Critical(Alpha) } };
        int handedOff = 0;
        t.E.HandOff = _ => handedOff++;
        t.S.EnableAlertSounds = false;                                 // App's sound path answers Never for it
        t.Answer = (_, _) => SoundResult.Never;
        t.Ticks(1, 79);
        Assert.Equal(new[] { (20.0, 1), (40.0, 2), (60.0, 3) }, t.Of(Alpha));      // asked for, each in its turn
        Assert.Equal(0, handedOff);
        t.Tick(80);
        Assert.Equal(1, handedOff);

        t.S.EnableAlertSounds = true;                                  // the sounds are back, the alert is still unseen
        t.Answer = (_, _) => SoundResult.Played;
        t.Ticks(81, 400);
        Assert.Equal(3, t.Asked.Count);
        Assert.Equal(1, handedOff);
    }

    /// <summary>Mutant "repeats at volume 0": the tick hands the sound the volume of that repeat, a quarter louder
    /// each time; under do-not-disturb ("Critical alerts still play") no louder than the alert itself.</summary>
    [Fact]
    public void EachRepeat_IsHandedItsVolume()
    {
        var t = new Ticker { Unseen = new[] { Critical(Alpha) } };
        t.S.AlertSoundVolume = 40;
        t.Ticks(1, 70);
        Assert.Equal(new[] { 65, 90, 100 }, t.Asked.Select(a => a.Volume));
        Assert.Equal(3, t.DoNotDisturbAsked);                          // asked when a sound is due, not at every tick

        var quiet = new Ticker { Unseen = new[] { Critical(Alpha) }, DoNotDisturb = true };
        quiet.S.AlertSoundVolume = 40;
        quiet.Ticks(1, 70);
        Assert.Equal(new[] { 40, 40, 40 }, quiet.Asked.Select(a => a.Volume));
    }

    /// <summary>The reviewer's probe: Alpha's event has a sound quiet time of ten minutes, so its repeat is put off at
    /// every look. Bravo's alert is five seconds younger: its repeats come when they are due, not ten minutes late.</summary>
    [Fact]
    public void AChainHeldByItsEventsQuietTime_DoesNotDelayAYoungerOne()
    {
        var t = new Ticker { Unseen = new[] { Critical(Alpha), Critical(Bravo, 5) } };
        t.Answer = (due, at) => due.Alert.Character == Alpha && at < 600 ? SoundResult.Later : SoundResult.Played;
        t.Ticks(1, 90);
        Assert.Equal(new[] { (25.0, 1), (45.0, 2), (65.0, 3) }, t.Of(Bravo));
        Assert.All(t.Of(Alpha), a => Assert.Equal(1, a.Number));       // asked for all the while, never counted
        t.Ticks(91, 700);
        Assert.Equal((600.0, 1), t.Of(Alpha).First(a => a.At >= 600));
        Assert.Equal(new[] { (600.0, 1), (620.0, 2), (640.0, 3) }, t.Of(Alpha).Where(a => a.At >= 600));
    }

    /// <summary>The reviewer's probe under load: twenty clients attacked together, with the shortest repeat time. One
    /// sound a look, and every client has had its first repeat before any gets its second.</summary>
    [Fact]
    public void TwentyChainsDueTogether_EachGetTheirFirstRepeat_WithinTwentyLooks()
    {
        var pilots = Enumerable.Range(1, 20).Select(i => $"Fixture Pilot {i:00}").ToArray();
        var t = new Ticker { S = Sounding(after: AlertEscalation.MinAfterSeconds), Unseen = pilots.Select((who, i) => Critical(who, i * 0.01)).ToArray() };
        t.Ticks(1, 24);
        Assert.Equal(20, t.Asked.Count);                               // looks 5 to 24: one sound each
        Assert.Equal(pilots, t.Asked.Select(a => a.Who));              // the oldest alert first, and nobody twice
        Assert.All(t.Asked, a => Assert.Equal(1, a.Number));
        t.Ticks(25, 44);
        Assert.Equal(pilots, t.Asked.Skip(20).Select(a => a.Who));     // then the second repeats, in the same order
        Assert.All(t.Asked.Skip(20), a => Assert.Equal(2, a.Number));
    }

    /// <summary>With escalation switched off the tick asks nothing of anybody: not do-not-disturb, not the list of
    /// unseen alerts (the timer may still run, for "Left behind"). And it keeps nothing: switched on again, an alert
    /// that is still unseen is followed anew, timed from that look, and its first repeat is the first.</summary>
    [Fact]
    public void SwitchedOff_ATickAsksNothingOfAnybody_AndKeepsNothing()
    {
        var t = new Ticker { Unseen = new[] { Critical(Alpha) } };
        t.Ticks(1, 45);
        Assert.Equal(new[] { (20.0, 1), (40.0, 2) }, t.Of(Alpha));
        Assert.Equal(1, t.E.Chains);
        var (unseenAsked, heldAsked, dndAsked) = (t.UnseenAsked, t.HeldAsked, t.DoNotDisturbAsked);

        t.S.EscalationEnabled = false;
        t.Ticks(46, 200);
        Assert.Equal((unseenAsked, heldAsked, dndAsked), (t.UnseenAsked, t.HeldAsked, t.DoNotDisturbAsked));
        Assert.Equal(2, t.Asked.Count);
        Assert.Equal(0, t.E.Chains);

        t.S.EscalationEnabled = true;
        t.Ticks(201, 245);
        Assert.Equal(new[] { (221.0, 1), (241.0, 2) }, t.Of(Alpha).Skip(2));
    }

    /// <summary>Switched off in the middle of a chain and on again minutes later, with the same alert still unseen. The
    /// tick keeps nothing while the repeats are off, but the timer may stop with that very change (nothing else needs
    /// it), and then no tick comes: the chain was kept, and the first look after switching on played for the past in
    /// the same second, the third repeat at full volume at once. App forgets the chains where it follows its timer,
    /// the moment the repeats are off. Switched on again, the alert is followed anew: nothing at that look, and its
    /// first repeat one repeat time later.</summary>
    [Theory]
    [InlineData(false)]      // nothing else needs the timer: it stops, and no tick comes while the repeats are off
    [InlineData(true)]       // "Left behind" keeps the timer running: every tick keeps nothing, as before
    public void SwitchedOffInTheMiddleOfAChain_AndOnAgainMinutesLater_NothingPlaysForThePast(bool timerKeptRunning)
    {
        var t = new Ticker { Unseen = new[] { Critical(Alpha) } };
        t.Ticks(1, 45);
        Assert.Equal(new[] { (20.0, 1), (40.0, 2) }, t.Of(Alpha));
        Assert.Equal(1, t.E.Chains);

        t.S.EscalationEnabled = false;
        if (!AlertEscalation.Needed(t.S)) t.E.Forget();                  // App.FollowAlertTimer, after every settings change
        Assert.Equal(0, t.E.Chains);                                     // at once, not at a tick that may never come
        if (timerKeptRunning) t.Ticks(46, 345);
        t.S.EscalationEnabled = true;                                    // five minutes later
        if (!AlertEscalation.Needed(t.S)) t.E.Forget();
        t.Ticks(346, 400);
        Assert.Equal(new[] { (366.0, 1), (386.0, 2) }, t.Of(Alpha).Skip(2));     // nothing at 346; the first repeat again, 20 s later

        // Five chains that nobody touched: not five first repeats in the five seconds after switching on.
        var five = new Ticker { Unseen = Enumerable.Range(1, 5).Select(i => Critical($"Fixture Pilot {i:00}", i * 0.01)).ToArray() };
        five.Ticks(1, 10);
        five.S.EscalationEnabled = false;
        if (!AlertEscalation.Needed(five.S)) five.E.Forget();
        five.S.EscalationEnabled = true;
        five.Ticks(300, 319);
        Assert.Empty(five.Asked);
        five.Ticks(320, 324);
        Assert.Equal(5, five.Asked.Count);                               // one a second, from one repeat time after switching on
    }

    /// <summary>Forgetting is all it does: with the repeats on, App does not ask for it, and a chain that is being
    /// followed goes on. Asked with nothing followed, nothing happens.</summary>
    [Fact]
    public void Forget_DropsEveryChain_AndNothingElse()
    {
        var e = new AlertEscalation();
        e.Forget();
        var unseen = new[] { Critical(Alpha), Critical(Bravo, 1) };
        var s = On();
        Assert.Null(e.Due(unseen, s, At(2), Never, false));
        Assert.Equal(2, e.Chains);
        e.Forget();
        Assert.Equal(0, e.Chains);
        Assert.Null(e.Due(unseen, s, At(3), Never, false));              // followed anew, from their alerts
        Assert.Equal(Alpha, e.Due(unseen, s, At(20), Never, false)!.Alert.Character);
    }

    /// <summary>The ruling: a chain that a mute, a snooze or its event switched off has ended starts afresh for an
    /// alert that is newer than every alert it knew. A snooze that ran out twenty minutes ago must not leave the next
    /// critical alert on that client without its repeats until the player has looked once. The old alert is not taken
    /// up again: with no new alert nothing plays.</summary>
    [Fact]
    public void AChainEndedByAMuteASnoozeOrItsEventOff_StartsAfresh_ForAnAlertNewerThanEveryAlertItKnew()
    {
        double now = 0;
        var t = new Ticker { Unseen = new[] { Critical(Alpha) } };
        t.Quieted = (_, _) => now >= 10 && now <= 15;                    // the event is off from second 10 to 15
        void Run(double from, double to) { for (now = from; now <= to; now++) t.Tick(now); }
        int handedOff = 0;
        t.E.HandOff = _ => handedOff++;

        Run(1, 199);
        Assert.Empty(t.Asked);                                           // ended at second 10: the alert of second 0 gets no repeat
        t.Unseen = new[] { Critical(Alpha, 200), Critical(Alpha) };      // alerted again at 200; nobody has looked
        Run(200, 300);
        Assert.Equal(new[] { (220.0, 1), (240.0, 2), (260.0, 3) }, t.Of(Alpha));
        Assert.Equal(1, handedOff);                                      // at 280, once

        // No new alert: nothing, however long.
        var none = new Ticker { Unseen = new[] { Critical(Alpha) } };
        none.Quieted = (_, _) => now >= 10 && now <= 15;
        for (now = 1; now <= 900; now++) none.Tick(now);
        Assert.Empty(none.Asked);
    }

    /// <summary>The fresh chain is one chain: under fire after the mute has ended, an alert every six seconds that
    /// nobody looks at gets its three repeats once, not three for every new alert. And it is counted from the new
    /// alert, not from the old one the player had dealt with: a repeat does not sound a moment after the unmute.</summary>
    [Fact]
    public void AfterAMuteHasEnded_TheNewAlertsAreOneChain_CountedFromTheFirstOfThem()
    {
        double now = 0;
        var t = new Ticker();
        var raised = new List<UnseenAlert> { Critical(Alpha) };
        t.Quieted = (_, _) => now >= 5 && now <= 8;                      // muted at 5, unmuted after 8
        for (now = 1; now <= 200; now++)
        {
            if (now >= 12 && (now - 12) % 6 == 0) raised.Insert(0, Critical(Alpha, now));     // attacked again from second 12 on
            t.Unseen = raised.ToArray();
            t.Tick(now);
        }
        Assert.Equal(new[] { (32.0, 1), (52.0, 2), (72.0, 3) }, t.Of(Alpha));     // 20 s after the alert of second 12, and no more
    }

    /// <summary>An alert that comes while the character is still muted (or the event still off) starts nothing, and
    /// does not use up the fresh start: the next alert after the mute has ended gets its repeats.</summary>
    [Fact]
    public void WhileItIsStillQuieted_ANewerAlertStartsNothing_AndTheOneAfterItDoes()
    {
        double now = 0;
        var t = new Ticker { Unseen = new[] { Critical(Alpha) } };
        t.Quieted = (_, _) => now >= 10 && now <= 150;
        void Run(double from, double to) { for (now = from; now <= to; now++) t.Tick(now); }
        Run(1, 99);
        t.Unseen = new[] { Critical(Alpha, 100), Critical(Alpha) };
        Run(100, 299);
        Assert.Empty(t.Asked);                                           // still quieted at 100: ended again, for good
        t.Unseen = new[] { Critical(Alpha, 300), Critical(Alpha, 100), Critical(Alpha) };
        Run(300, 345);
        Assert.Equal(new[] { (320.0, 1), (340.0, 2) }, t.Of(Alpha));
    }

    /// <summary>Only a chain that was ended that way starts afresh for a newer alert. One that played all its repeats
    /// and was handed off stays quiet until the player has looked, however many alerts follow
    /// (UnderFireForLongerThanACharactersAlertsAreKept_TheRepeatsDoNotStartAgain), and one that is still running goes on.</summary>
    [Fact]
    public void AChainThatRanOut_OrIsStillRunning_DoesNotStartAfreshForANewerAlert()
    {
        var t = new Ticker { Unseen = new[] { Critical(Alpha) } };
        t.Ticks(1, 30);
        t.Unseen = new[] { Critical(Alpha, 31), Critical(Alpha) };       // in the middle of the chain
        t.Ticks(31, 100);
        Assert.Equal(new[] { (20.0, 1), (40.0, 2), (60.0, 3) }, t.Of(Alpha));
        t.Unseen = new[] { Critical(Alpha, 101), Critical(Alpha, 31), Critical(Alpha) };      // after it ran out
        t.Ticks(101, 400);
        Assert.Equal(3, t.Asked.Count);
    }

    /// <summary>Off and on again while the timer stood still (nothing else needed it), with a look of the player's in
    /// between: the alert that is unseen now is a new one, and its first repeat is the first, one wait after it.</summary>
    [Fact]
    public void AfterOffAndOn_WithALookInBetween_TheFirstRepeatIsNumberOne()
    {
        var t = new Ticker { Unseen = new[] { Critical(Alpha) } };
        t.Ticks(1, 45);
        Assert.Equal(new[] { (20.0, 1), (40.0, 2) }, t.Of(Alpha));
        // Escalation is switched off and the timer stops: no tick. The player goes to the client; it is attacked
        // again at second 100; escalation is switched on again.
        t.Unseen = new[] { Critical(Alpha, 100) };
        t.Ticks(101, 145);
        Assert.Equal(new[] { (120.0, 1), (140.0, 2) }, t.Of(Alpha).Skip(2));
    }

    /// <summary>One bad tick must never stop the timer: a DispatcherTimer whose tick threw ticks no more, and the
    /// repeats (and "Left behind", on the same timer) would be off for the session. Whatever a step of the tick throws
    /// is caught and handed to whoever logs it; the repeat it was about goes behind the others; the next tick runs.</summary>
    [Fact]
    public void ATickWhoseStepThrows_IsCaught_AndTheNextOneRuns()
    {
        var t = new Ticker { Unseen = new[] { Critical(Alpha), Critical(Bravo, 1) }, ExpectsFailures = true };
        t.Answer = (due, at) => due.Alert.Character == Alpha && at < 30 ? throw new InvalidOperationException("the sound") : SoundResult.Played;
        t.Ticks(1, 21);
        Assert.Equal(new[] { (20.0, 1) }, t.Of(Alpha));                // asked for, and the sound threw
        Assert.Equal("the sound", Assert.Single(t.Failed).Message);    // caught, and told
        Assert.Equal(new[] { (21.0, 1) }, t.Of(Bravo));                // the next tick runs: the other client is not kept waiting
        t.Ticks(22, 50);
        Assert.Equal(2, t.Failed.Count);                               // seconds 20 and 22 threw: told; 23 to 29 threw again with no tick between that went through: not told again
        Assert.Equal(new[] { (30.0, 1), (50.0, 2) }, t.Of(Alpha).Where(a => a.At >= 30));     // not counted until it played
        Assert.Equal(new[] { (21.0, 1), (41.0, 2) }, t.Of(Bravo));

        // A step that throws before any repeat is chosen (here the question whether the character is muted).
        var q = new Ticker { Unseen = new[] { Critical(Alpha) }, ExpectsFailures = true };
        bool broken = true;
        q.Quieted = (_, _) => broken ? throw new InvalidOperationException("the mute") : false;
        q.Ticks(1, 25);
        Assert.Equal("the mute", Assert.Single(q.Failed).Message);     // 25 ticks threw, one entry
        Assert.Empty(q.Asked);
        broken = false;
        q.Ticks(26, 27);
        Assert.Equal(new[] { (26.0, 1) }, q.Of(Alpha));                // the chain is as it was: due since second 20
    }

    /// <summary>IDEAS P82 (9a): a step that throws at every look is told once; it is told again only after a tick has gone
    /// through. Mutants "told at every failure" (fail, fail, fail gives three) and "never told again" (fail, succeed,
    /// fail gives one).</summary>
    [Fact]
    public void AStepThatKeepsThrowing_IsToldOnce_AndAgainOnlyAfterATickWentThrough()
    {
        var t = new Ticker { Unseen = new[] { Critical(Alpha) }, ExpectsFailures = true };
        bool broken = true;
        t.Quieted = (_, _) => broken ? throw new InvalidOperationException("the mute") : false;
        t.Ticks(1, 3);                                          // fail, fail, fail
        Assert.Single(t.Failed);

        broken = false;
        t.Tick(4);                                              // a tick that goes through (nothing due yet is enough)
        Assert.Single(t.Failed);
        broken = true;
        t.Tick(5);                                              // fail: told again
        Assert.Equal(2, t.Failed.Count);
        t.Ticks(6, 9);
        Assert.Equal(2, t.Failed.Count);                        // and quiet again while it goes on
    }

    /// <summary>A tick that goes through is any tick that threw nothing: one that found nothing due counts, and so does
    /// one that played a repeat. Mutant "only a tick that played resets it".</summary>
    [Fact]
    public void ATickThatFoundNothingDue_CountsAsOneThatWentThrough()
    {
        var t = new Ticker { Unseen = new[] { Critical(Alpha) }, ExpectsFailures = true };
        t.FlashThrows = _ => throw new InvalidOperationException("the border");
        t.Ticks(1, 70);                                         // repeats at 20, 40, 60 each threw in the flash; the ticks between found nothing due
        Assert.Equal(3, t.Failed.Count);

        // The same step failing in two ticks in a row is one entry: here the sound throws until it is let through.
        var q = new Ticker { Unseen = new[] { Critical(Alpha) }, ExpectsFailures = true };
        q.Answer = (_, at) => at < 24 ? throw new InvalidOperationException("the sound") : SoundResult.Played;
        q.Ticks(1, 30);
        Assert.Single(q.Failed);                                // 20 to 23 threw
        Assert.Equal(new[] { (24.0, 1) }, q.Of(Alpha).Where(a => a.At >= 24));
    }

    /// <summary>A chain also ends when the event behind it was switched off. A built-in event: by the answer the
    /// settings window shows for its switch. A rule of the player's own: while it is still there, and on.</summary>
    [Fact]
    public void WhetherAnEventIsStillOn_IsTheSettingsOwnAnswer_AndARuleThatIsOffOrGoneIsNot()
    {
        var s = new AppSettings();
        foreach (var e in AlertEvents.Listed) Assert.Equal(AlertFields.IsOn(s, e.Key), AlertEscalation.EventOn(s, e.Key));
        Assert.True(AlertEscalation.EventOn(s, "attack"));
        Assert.True(AlertEscalation.EventOn(s, "regroup"));                          // no key in the file means on
        Assert.False(AlertEscalation.EventOn(s, StragglerWatch.EventKey));           // but "Left behind" is off until switched on
        s.EnabledAlertTypes["attack"] = false;
        Assert.False(AlertEscalation.EventOn(s, "attack"));
        Assert.True(AlertEscalation.EventOn(s, "warp_scramble"));

        try
        {
            CustomAlertTypes.Publish(new[]
            {
                new CustomAlertRule { Id = "ab12cd34", Name = "Cyno watch", Enabled = true },
                new CustomAlertRule { Id = "ef56ab78", Name = "Off rule", Enabled = false },
            });
            Assert.True(AlertEscalation.EventOn(s, "custom:ab12cd34"));
            Assert.False(AlertEscalation.EventOn(s, "custom:ef56ab78"));             // switched off
            Assert.False(AlertEscalation.EventOn(s, "custom:00000000"));             // deleted since
            s.EnabledAlertTypes["custom:ab12cd34"] = false;                         // nothing writes a rule's type there, and it is not asked
            Assert.True(AlertEscalation.EventOn(s, "custom:ab12cd34"));
        }
        finally { CustomAlertTypes.Publish(Array.Empty<CustomAlertRule>()); }
    }

    /// <summary>Mutant "the timer started when not needed": the one decision App's FollowAlertTimer makes. The timer
    /// is started when something needs the look and it stands, stopped when nothing does and it runs, else left.</summary>
    [Theory]
    [InlineData(true, false, true)]
    [InlineData(true, true, null)]
    [InlineData(false, true, false)]
    [InlineData(false, false, null)]
    public void TheTimer_RunsOnlyWhileSomethingNeedsIt(bool needed, bool running, bool? change) =>
        Assert.Equal(change, AlertEscalation.TimerChange(needed, running));

    [Fact]
    public void AHandEditedSetting_IsHeldToItsRange()
    {
        var e = new AlertEscalation();
        var unseen = new[] { Critical(Alpha) };
        var s = On(after: 0, repeats: 99);
        Assert.Null(e.Due(unseen, s, At(AlertEscalation.MinAfterSeconds - 1), Never, false));     // never faster than 5 s
        int played = 0;
        for (int t = 5; t < 5000; t += 5)
        {
            var due = e.Due(unseen, s, At(t), Never, false);
            if (due == null) continue;
            e.Played(due, At(t));
            played++;
        }
        Assert.Equal(AlertEscalation.MaxRepeats, played);             // and never more than 10 times
    }

    /// <summary>The two number cards show the number that is used: the stored one held to its range, as above. A
    /// settings file can hold any number (a hand edit, another build), and a card that showed "0 seconds" or "99
    /// times" would tell the player something the repeats do not do. Showing it rewrites nothing, and what the
    /// player types is stored as typed.</summary>
    [Theory]
    [InlineData("alerts.sounds.escalateAfter", 0, 5)]
    [InlineData("alerts.sounds.escalateAfter", -30, 5)]
    [InlineData("alerts.sounds.escalateAfter", 99999, 600)]
    [InlineData("alerts.sounds.escalateAfter", 45, 45)]
    [InlineData("alerts.sounds.escalateRepeats", 0, 1)]
    [InlineData("alerts.sounds.escalateRepeats", 99, 10)]
    [InlineData("alerts.sounds.escalateRepeats", 4, 4)]
    public void TheTwoNumberCards_ShowTheNumberThatIsUsed_AndRewriteNothing(string id, int stored, int shown)
    {
        bool after = id == "alerts.sounds.escalateAfter";
        Assert.Equal(shown, after
            ? Math.Clamp(stored, AlertEscalation.MinAfterSeconds, AlertEscalation.MaxAfterSeconds)
            : Math.Clamp(stored, AlertEscalation.MinRepeats, AlertEscalation.MaxRepeats));
        using var t = new TestSettings();
        try
        {
            var card = SettingsRegistry.Settings.Single(d => d.Id == id);
            var s = t.Service.Settings;
            s.EscalationEnabled = true;
            int Stored() => after ? s.EscalationAfterSeconds : s.EscalationRepeats;
            if (after) s.EscalationAfterSeconds = stored;
            else s.EscalationRepeats = stored;
            Assert.Equal(shown, Convert.ToInt32(card.Get(s), System.Globalization.CultureInfo.InvariantCulture));

            var vm = new SettingVM(card, t.Ctx);
            Assert.Equal((double)shown, vm.Number);
            Assert.Equal(shown.ToString(System.Globalization.CultureInfo.CurrentCulture), vm.Text);
            Assert.Equal(stored, Stored());
            Assert.False(t.Timer.Armed);

            vm.Number = after ? 120 : 7;                        // what the player types is stored as typed
            Assert.Equal(after ? 120 : 7, Stored());
            Assert.True(t.Timer.Armed);
        }
        finally { t.Service.Dispose(); }
    }

    /// <summary>A repeat is the alert's sound played again, so it takes the alert sounds to be switched on, and on
    /// a new install they are off: the player switches the repeats on and hears nothing. The card's text and the
    /// help say so, each naming that switch by the label it has on this very page, in every language.</summary>
    [Fact]
    public void TheCard_AndTheHelp_SayThatRepeatsNeedTheAlertSoundsSwitchedOn()
    {
        Assert.False(new AppSettings().EnableAlertSounds);
        var sounds = SettingsRegistry.Settings.Single(d => d.Id == "alerts.sounds.enabled");
        Assert.Equal("AppSettings.EnableAlertSounds", sounds.Binds.Single());
        var card = SettingsRegistry.Settings.Single(d => d.Id == "alerts.sounds.escalate");
        Assert.Equal(SettingsRegistry.PageOf(card.Id)!.Id, SettingsRegistry.PageOf(sounds.Id)!.Id);     // the switch is on the page the repeats are on
        foreach (var lang in new[] { "en" }.Concat(LocalizationConsistencyTests.Languages))
        {
            var strings = TestStrings.Load(lang);
            var label = strings[sounds.LabelKey];
            Assert.True(strings[card.DescKey].Contains(label, StringComparison.Ordinal), $"{lang}: the card's text does not name the switch \"{label}\"");
            Assert.True(strings["L.Help.alerts.sounds.escalation.Body"].Contains("**" + label + "**", StringComparison.Ordinal),
                $"{lang}: the help does not name the switch \"{label}\"");
        }
    }

    /// <summary>In Korean the two card texts of this batch that name something by its label put it between the same
    /// pair of quote marks: the switch the repeats need, and the event the wait of "Left behind" is used for. The
    /// marks are read from the texts; no sentence is held.</summary>
    [Fact]
    public void InKorean_TheCardThatNamesTheSwitch_QuotesItAsTheWaitCardQuotesItsEvent()
    {
        var ko = TestStrings.Load("ko");
        static string MarksAround(string text, string name)
        {
            int at = text.IndexOf(name, StringComparison.Ordinal);
            Assert.True(at > 0 && at + name.Length < text.Length, $"\"{name}\" is not named inside the text");
            return $"{text[at - 1]}{text[at + name.Length]}";
        }

        var sounds = SettingsRegistry.Settings.Single(d => d.Id == "alerts.sounds.enabled");
        var repeats = SettingsRegistry.Settings.Single(d => d.Id == "alerts.sounds.escalate");
        var wait = SettingsRegistry.Settings.Single(d => d.Id == "alerts.events.stragglerWait");
        var around = MarksAround(ko[wait.DescKey], ko["L.AlertEvt.straggler"]);
        Assert.Equal(2, around.Distinct().Count());                     // an opening mark and a closing one
        Assert.Equal(around, MarksAround(ko[repeats.DescKey], ko[sounds.LabelKey]));
    }

    [Theory]
    [InlineData(60, 0, false, 60)]       // the alert itself
    [InlineData(60, 1, false, 85)]
    [InlineData(60, 2, false, 100)]      // 110 is held to 100
    [InlineData(100, 3, false, 100)]
    [InlineData(0, 3, false, 0)]         // a volume of nothing stays nothing
    [InlineData(60, 2, true, 60)]        // under do-not-disturb a repeat is no louder
    [InlineData(250, 0, false, 100)]
    [InlineData(-5, 1, false, 0)]
    public void EachRepeat_IsAQuarterLouder_UpToFull(int volume, int repeat, bool doNotDisturb, int expected) =>
        Assert.Equal(expected, AlertEscalation.Volume(volume, repeat, doNotDisturb));

    // ── the settings ─────────────────────────────────────────────────────────

    [Fact]
    public void TheThreeSettings_HaveTheirDefaults_TheirCards_AndAnOlderFileLoadsThem()
    {
        var s = new AppSettings();
        Assert.Equal((false, 20, 3), (s.EscalationEnabled, s.EscalationAfterSeconds, s.EscalationRepeats));
        var on = SettingsRegistry.Settings.Single(d => d.Id == "alerts.sounds.escalate");
        Assert.Equal((SettingKind.Toggle, "AppSettings.EscalationEnabled"), (on.Kind, on.Binds.Single()));
        var after = SettingsRegistry.Settings.Single(d => d.Id == "alerts.sounds.escalateAfter");
        Assert.Equal(((double)AlertEscalation.MinAfterSeconds, (double)AlertEscalation.MaxAfterSeconds, "L.S.Unit.Sec"), (after.Min, after.Max, after.UnitKey));
        Assert.False(after.ShowIf!(new AppSettings()));
        Assert.True(after.ShowIf!(On()));
        var repeats = SettingsRegistry.Settings.Single(d => d.Id == "alerts.sounds.escalateRepeats");
        Assert.Equal(((double)AlertEscalation.MinRepeats, (double)AlertEscalation.MaxRepeats), (repeats.Min, repeats.Max));
        Assert.Equal(Setting.ErrRange, repeats.Validate!(11.0));
        foreach (var card in new[] { on, after, repeats })
        {
            Assert.Equal(AlertsPages.SoundsId, SettingsRegistry.PageOf(card.Id)!.Id);
            Assert.Equal("escalation", HelpTopics.ForSetting(card.Id)!.Id);
        }

        LegacyConfigGuard.ThrowIfPresent();
        using var dir = new TempDir();
        var path = dir.File("EVE MultiPreview.json");
        var older = Regex.Replace(SettingsService.Canonical(new AppSettings()), "\\s*\"Escalation(?:Enabled|AfterSeconds|Repeats)\": [^\\r\\n]*,", "");
        Assert.DoesNotContain("Escalation", older);
        File.WriteAllText(path, older);
        var first = new SettingsService(path);
        first.Load();
        Assert.Equal((false, 20, 3), (first.Settings.EscalationEnabled, first.Settings.EscalationAfterSeconds, first.Settings.EscalationRepeats));
        first.Settings.EscalationEnabled = true;
        first.Settings.EscalationAfterSeconds = 45;
        first.Settings.EscalationRepeats = 5;
        first.Save();
        var second = new SettingsService(path);
        second.Load();
        Assert.Equal((true, 45, 5), (second.Settings.EscalationEnabled, second.Settings.EscalationAfterSeconds, second.Settings.EscalationRepeats));
    }

    // ── App ──────────────────────────────────────────────────────────────────

    private static string App() => File.ReadAllText(RepoPaths.File("App.xaml.cs")).Replace("\r\n", "\n");

    private static string Member(string app, string signature)
    {
        int start = app.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start > 0, signature);
        return app[start..app.IndexOf("\n    }", start, StringComparison.Ordinal)];
    }

    /// <summary>What PlayAlertSound answers behind one of its own lines: the first return after it.</summary>
    private static string AnswerBehind(string play, string line)
    {
        int at = play.IndexOf(line, StringComparison.Ordinal);
        Assert.True(at > 0, line);
        return Regex.Match(play[at..], @"return SoundResult\.(\w+);").Groups[1].Value;
    }

    /// <summary>App.xaml.cs can't run in a test, so what it decides is as little as can be: one timer, started and
    /// stopped by <see cref="AlertEscalation.TimerChange"/>; a tick that hands <see cref="AlertEscalation.Tick"/> the
    /// answers it needs and decides nothing itself (the tests above run that member with a recorded sound).</summary>
    [Fact]
    public void App_AsksOnceASecond_OnlyWhileItIsNeeded_AndLeavesTheDecisionToTheTick()
    {
        var app = App();
        // One timer does everything that looks once a second. It is told by what it is, not by how an interval is
        // spelled: its own field, given a timer in one place, with the tick as its one listener; and the tick and
        // the two looks it makes are reached from nowhere else. (Another timer of one second that has nothing to do
        // with alerts, such as the one that tells refused hotkeys once after startup, is none of this test's business.)
        Assert.Contains("\n    private DispatcherTimer? _alertTimer;\n", app);
        Assert.Contains("_alertTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };\n            _alertTimer.Tick += (_, _) => AlertTick();\n", app);
        Assert.Equal(1, app.Split("_alertTimer = ").Length - 1);
        Assert.Equal(1, app.Split("_alertTimer.Tick").Length - 1);
        Assert.Equal(1, app.Split("AlertTick();").Length - 1);                       // nothing else runs the tick: no second timer, no call
        Assert.Equal(1, app.Split("_escalation.Tick(").Length - 1);
        Assert.Equal(1, app.Split("LookForStragglers(now);").Length - 1);
        var follow = Member(app, "private void FollowAlertTimer()");
        // The moment the repeats are switched off the chains are forgotten: the timer may stop with this very change,
        // and then no tick comes to forget them (SwitchedOffInTheMiddleOfAChain_AndOnAgainMinutesLater_NothingPlaysForThePast).
        // Asked before the timer is followed, and whatever else still needs the timer.
        int forgets = follow.IndexOf("if (!AlertEscalation.Needed(_settings.Settings)) _escalation.Forget();", StringComparison.Ordinal);
        Assert.True(forgets > 0 && forgets < follow.IndexOf("bool needed = ", StringComparison.Ordinal), "the chains are forgotten where the timer is followed");
        Assert.Equal(1, app.Split("_escalation.Forget();").Length - 1);
        Assert.Contains("bool needed = !_isShuttingDown && (AlertEscalation.Needed(_settings.Settings) || LeftBehindOn(_settings.Settings));", follow);
        Assert.Contains("switch (AlertEscalation.TimerChange(needed, _alertTimer.IsEnabled))", follow);
        Assert.Contains("case true: _alertTimer.Start(); break;", follow);
        Assert.Contains("case false: _alertTimer.Stop(); break;", follow);
        Assert.Equal(1, follow.Split("_alertTimer.Start();").Length - 1);
        Assert.Equal(1, app.Split("_alertTimer.Start();").Length - 1);              // started nowhere else
        int live = app.IndexOf("Action applyLiveSettings = () =>", StringComparison.Ordinal);
        Assert.Contains("FollowAlertTimer();", app[live..app.IndexOf("\n        };", live, StringComparison.Ordinal)]);
        Assert.Contains("_alertTimer?.Stop();", app[app.IndexOf("protected override void OnExit", StringComparison.Ordinal)..]);

        var tick = Member(app, "private void AlertTick()");
        // The whole body stands in one try: one bad tick is logged and never stops the timer. The tick's own guard
        // (ATickWhoseStepThrows_IsCaught_AndTheNextOneRuns) is handed the same LogError.
        Assert.StartsWith("private void AlertTick()\n    {\n        try\n        {\n", tick);
        Assert.EndsWith("        catch (Exception ex)\n        {\n            LogError(ex);\n        }", tick);
        Assert.Equal(1, tick.Split("try\n").Length - 1);
        Assert.Contains("failed: LogError,\n", tick);                          // still handed LogError (the flash seam follows it)
        Assert.Contains("_escalation.Tick(s, now,", tick);
        Assert.Contains("unseen: () => _thumbnailManager.Attention.Unseen(),", tick);
        // What ends a chain for good: the character is muted, the event snoozed for it, its client is gone, or the
        // event was switched off (WhetherAnEventIsStillOn_IsTheSettingsOwnAnswer_AndARuleThatIsOffOrGoneIsNot).
        Assert.Contains("quieted: (who, type) => _thumbnailManager.IsCharacterAlertMuted(who) || _snoozes.IsSnoozed(who, type)\n", tick);
        Assert.Contains("|| _thumbnailManager.GetHwndForCharacter(who) == IntPtr.Zero || !_alertProfiles.StillOn(s, who, type),", tick);
        Assert.Contains("_thumbnailManager.IsCharacterAlertMuted(who) || _snoozes.IsSnoozed(who, type)", tick);
        // Mutant "the hold inverted": the one thing that holds a repeat back is do-not-disturb without "Critical
        // alerts still play". "Play a sound" off is no hold: the sound path answers Never for it, and the chain runs out.
        Assert.Contains("soundsHeld: () => _doNotDisturb.Silences(s, \"critical\", DateTime.Now),", tick);
        Assert.DoesNotContain("EnableAlertSounds", tick);
        Assert.Contains("doNotDisturb: () => DoNotDisturbOn,", tick);
        // Mutant "repeats at volume 0": the volume the tick worked out is the one the sound is played at.
        Assert.Contains("play: (due, volume) => PlayAlertSound(due.Alert.Character, due.Alert.EventKey, due.Alert.Severity, due.Number, volume)", tick);
        foreach (var decided in new[] { "_escalation.Due(", "_escalation.Played(", "_escalation.PutOff(", "SoundResult." })
            Assert.DoesNotContain(decided, tick);
        // IDEAS P82 (1): the border flash is the tick's own seam, told after the sound; App decides nothing about it
        // (not whether the repeat counted, not whether a client is in front: FlashAgain asks). Mutant "flash not wired".
        Assert.Contains("flash: due => _thumbnailManager.FlashAgain(due.Alert.Character, due.Alert.Severity, due.Alert.EventKey));", tick);
        Assert.Equal(1, app.Split("_thumbnailManager.FlashAgain(").Length - 1);
    }

    /// <summary>IDEAS P82 (9b): the two debug lines of the sound path that named the character for a repeat that plays
    /// ("MediaFailed", "ERROR playing") are asked of one place that names the character for the alert's own sound only.
    /// A repeat's sentence is fixed: the event and which repeat it was.</summary>
    [Fact]
    public void TheMediaFailedAndErrorLines_NameTheCharacterOnlyForTheAlertsOwnSound()
    {
        const string who = "Fixture Alpha Secret";
        var first = AlertSoundLog.MediaFailedLine(0, "attack", who, "a.wav", "boom");
        Assert.Contains(who, first);
        Assert.Contains("attack", first);
        Assert.Contains("boom", first);
        foreach (int repeat in new[] { 1, 2, 10 })
        {
            var line = AlertSoundLog.MediaFailedLine(repeat, "attack", who, "a.wav", "boom");
            Assert.DoesNotContain(who, line);
            Assert.DoesNotContain("Fixture", line);
            Assert.Contains($"repeat {repeat} of attack", line);
            Assert.Contains("boom", line);                                   // what failed is still said
        }

        var oops = new InvalidOperationException("no luck");
        var error = AlertSoundLog.PlayErrorLine(0, "attack", who, oops);
        Assert.Contains(who, error);
        Assert.Contains("no luck", error);
        foreach (int repeat in new[] { 1, 3 })
        {
            var line = AlertSoundLog.PlayErrorLine(repeat, "attack", who, oops);
            Assert.DoesNotContain(who, line);
            Assert.Contains($"repeat {repeat} of attack", line);
            Assert.Contains("InvalidOperationException: no luck", line);
        }

        // App writes those two lines through the helper with the repeat it was handed, and no line of its own that
        // names the character for a failure (mutant "the old interpolated line is back").
        var play = Member(App(), "private SoundResult PlayAlertSound(string character, string alertType, string severity, int repeat, int? volume)");
        Assert.Contains("AlertSoundLog.MediaFailedLine(repeat, alertType, character, soundFile, args.ErrorException?.Message)", play);
        Assert.Contains("AlertSoundLog.PlayErrorLine(repeat, alertType, character, ex)", play);
        Assert.DoesNotContain("MediaFailed for", play);
        Assert.DoesNotContain("ERROR playing", play);
    }

    /// <summary>A repeat is played the way an alert's own sound is, so the master switch, do-not-disturb and the
    /// event's sound quiet time all apply to it. What each of them answers decides what becomes of a repeat (the
    /// tests of the tick): mutants "quiet time answers Never", "do-not-disturb answers Never", "played answers Never".</summary>
    [Fact]
    public void App_PlaysARepeatTheWayAnAlertIsPlayed_AndEachCheckAnswersWhatItMeans()
    {
        var app = App();
        // The alert's own sound still goes the old way, at the set volume, and says nothing back; since P57 (Plan 26) it
        // is posted to the window's thread, where the same member runs unless the exit began (LogReaderDoesNotWaitTests
        // pins the post and the check).
        Assert.Contains("private void PlayAlertSound(string character, string alertType, string severity) =>\n        Dispatcher.BeginInvoke(new Action(() =>\n        {\n            if (_isShuttingDown) return;\n            try { PlayAlertSound(character, alertType, severity, repeat: 0, volume: null); }\n", app);
        Assert.Equal(1, app.Split("Sound = PlayAlertSound,").Length - 1);

        var play = Member(app, "private SoundResult PlayAlertSound(string character, string alertType, string severity, int repeat, int? volume)");
        Assert.Equal("Never", AnswerBehind(play, "if (s == null || !s.EnableAlertSounds)"));                 // nothing to play
        Assert.Equal("Later", AnswerBehind(play, "if (_doNotDisturb.Silences(s, severity, DateTime.Now))")); // not now
        Assert.Equal("Later", AnswerBehind(play, "if (AlertSoundChoice.StillWaits(lastPlay, DateTime.UtcNow, soundCooldown))")); // not now (FY-I1: UTC)
        Assert.Equal("Never", AnswerBehind(play, "if (string.IsNullOrEmpty(soundFile) || !System.IO.File.Exists(soundFile))"));
        Assert.Equal("Played", AnswerBehind(play, "player.Play();"));
        Assert.Equal("Never", AnswerBehind(play, "catch (Exception ex)"));
        Assert.Equal(6, play.Split("return SoundResult.").Length - 1);               // and no other way out

        Assert.Contains("int loud = volume ?? AlertEscalation.Volume(s.AlertSoundVolume, 0, false);", play);
        Assert.Contains("new MediaPlayer { Volume = loud / 100.0 }", play);
        Assert.Equal(1, play.Split("Volume = ").Length - 1);
    }

    /// <summary>The sound's quiet times are read and written by three callers on two threads: the log reader's
    /// alerts, and on the window's thread the repeats and the "Left behind" alert. Every read and write of the table
    /// is under one lock of its own, inside PlayAlertSound, and the lock holds that one statement and nothing else:
    /// no sound is started under it and no other class is called.</summary>
    [Fact]
    public void App_ReadsAndWritesTheSoundQuietTimesUnderOneLock_AndDoesNothingElseUnderIt()
    {
        var app = App();
        Assert.Contains("private readonly object _soundCooldownLock = new();", app);
        var play = Member(app, "private SoundResult PlayAlertSound(string character, string alertType, string severity, int repeat, int? volume)");
        var uses = app.Split('\n').Where(line => line.Contains("_soundCooldowns") && !line.Contains("Dictionary<string, DateTime> _soundCooldowns")).ToList();
        Assert.Equal(new[]
        {
            "lock (_soundCooldownLock) played = _soundCooldowns.TryGetValue(cooldownKey, out lastPlay);",
            "lock (_soundCooldownLock) _soundCooldowns[cooldownKey] = playedAt;",
        }, uses.Select(line => line.Trim()));
        Assert.All(uses, line => Assert.Contains(line, play));                       // both inside PlayAlertSound
        Assert.Equal(2, app.Split("_soundCooldownLock)").Length - 1);                // and the lock is taken nowhere else
        Assert.DoesNotContain("lock (_soundCooldownLock)\n", app);                   // never round a block
    }

    /// <summary>A repeat that has to wait (do-not-disturb, its event's sound quiet time) is asked for again every
    /// second: it writes no debug line, where it wrote two a second. A repeat that has nothing to play ("Play a
    /// sound" off, no sound file) writes none either: those lines name the character. The line of a repeat that
    /// played says which repeat it was and the volume it really had, and names the event and nobody.</summary>
    [Fact]
    public void App_ARepeatThatWaitsWritesNoDebugLine_AndOneThatPlayedSaysWhichItWasAndHowLoud()
    {
        var play = Member(App(), "private SoundResult PlayAlertSound(string character, string alertType, string severity, int repeat, int? volume)");
        string Between(string from, string to)
        {
            int start = play.IndexOf(from, StringComparison.Ordinal);
            Assert.True(start > 0, from);
            return play[start..play.IndexOf(to, start, StringComparison.Ordinal)];
        }
        // The two checks that answer Later: whatever they write, they write for the alert itself only. And so do the
        // two that answer Never before a sound is tried ("Play a sound" off, no sound file): their lines name the
        // character, and since a silent repeat is counted as done, a repeat reaches them like any alert.
        foreach (var quiet in new[]
                 {
                     Between("if (_doNotDisturb.Silences(s, severity, DateTime.Now))", "return SoundResult.Later;"),
                     Between("if (AlertSoundChoice.StillWaits(lastPlay, DateTime.UtcNow, soundCooldown))", "return SoundResult.Later;"),
                     Between("if (s == null || !s.EnableAlertSounds)", "return SoundResult.Never;"),
                     Between("if (string.IsNullOrEmpty(soundFile) || !System.IO.File.Exists(soundFile))", "return SoundResult.Never;"),
                 })
        {
            int guard = quiet.IndexOf("if (repeat == 0)", StringComparison.Ordinal);
            int first = new[] { "LogAlerts(", "Debug.WriteLine(" }.Select(w => quiet.IndexOf(w, StringComparison.Ordinal)).Where(i => i >= 0).Min();
            Assert.True(guard > 0 && guard < first, quiet);
            Assert.Equal(1, quiet.Split("if (repeat == 0)").Length - 1);
        }
        // The line with two writes is one block behind its guard: the second write is not outside it.
        var noFile = Between("if (string.IsNullOrEmpty(soundFile) || !System.IO.File.Exists(soundFile))", "return SoundResult.Never;");
        Assert.Contains("if (repeat == 0)\n            {\n", noFile);
        Assert.True(noFile.IndexOf("LogAlerts(", StringComparison.Ordinal) < noFile.LastIndexOf("            }\n", StringComparison.Ordinal));
        // So is the line written before the quiet time is asked: a waiting repeat would write it every second.
        Assert.Contains("if (repeat == 0) EveMultiPreview.Services.DiagnosticsService.LogAlerts(\n            $\"[Sound] enter: ", play);

        var played = Between("player.Play();", "return SoundResult.Played;");
        Assert.Contains("if (repeat == 0)", played);
        var line = played.Split('\n').Single(l => l.Contains("PLAYING repeat"));
        Assert.Contains("{repeat}", line);
        Assert.Contains("{alertType}", line);
        Assert.Contains("vol={loud}%", line);                                        // the volume it was played at, not the set one
        Assert.DoesNotContain("character", line);
        Assert.True(played.IndexOf("else", StringComparison.Ordinal) < played.IndexOf("PLAYING repeat", StringComparison.Ordinal));
    }

    /// <summary>The card says what the English says: the sound is repeated for an alert not looked at, a set number
    /// of times. In three languages it read "until you look".</summary>
    [Fact]
    public void TheCardsText_DoesNotSayItRepeatsUntilYouLook()
    {
        Assert.DoesNotContain("bis du", TestStrings.Load("de")["L.S.alerts.sounds.escalate"]);
        Assert.DoesNotContain("まで", TestStrings.Load("ja")["L.S.alerts.sounds.escalate.Desc"]);
        Assert.DoesNotContain("때까지", TestStrings.Load("ko")["L.S.alerts.sounds.escalate.Desc"]);
        foreach (var lang in LocalizationConsistencyTests.Languages)
        {
            var catalog = TestStrings.Load(lang);
            // The help names the card by the title it has now.
            Assert.True(catalog["L.Help.alerts.sounds.escalation.Body"].Contains("**" + catalog["L.S.alerts.sounds.escalate"] + "**"), lang);
        }
        // And it says the new way a chain ends: its event is switched off.
        Assert.Contains("event off", TestStrings.English()["L.Help.alerts.sounds.escalation.Body"]);
    }
}
