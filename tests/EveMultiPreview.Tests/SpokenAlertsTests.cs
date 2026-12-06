using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #26: what is spoken, and when. Every rule has time in it, so every test hands in the time: the
/// stories are played against the real class by <see cref="Play"/>, with a stand-in voice that takes a fixed time for
/// each utterance. Nothing is spoken, and nothing reads the PC's clock.</summary>
public class SpokenAlertsTests
{
    private static readonly DateTime Start = new(2026, 10, 11, 12, 0, 0, DateTimeKind.Utc);
    private static readonly SpeechOptions Every = new(On: true, From: 2, Volume: 100);
    private static readonly SpeechOptions CriticalOnly = new(On: true, From: 0, Volume: 100);

    private const string A = "Fixture Alpha", B = "Fixture Bravo Two", C = "Fixture Charlie", D = "Fixture Delta";

    private static DateTime At(int tenths) => Start.AddMilliseconds(tenths * 100);

    /// <summary>One alert of a story. <paramref name="At"/> is in seconds from the story's start, to a tenth.</summary>
    private sealed record Alert(double At, string Who, string Event, string Severity = "critical", int Quiet = 0, bool Held = false, bool Insist = false);

    /// <summary>What an utterance is in a story's answer: its character, or how many, and its event. Not the sentence
    /// a player hears: that is <see cref="SpokenAlerts.Text"/>, and its wording may change.</summary>
    private static string Say(Utterance u) =>
        (u.Characters.Count == 1 ? u.Characters[0] : u.Characters.Count + "x") + ": " + u.EventKey;

    /// <summary>Plays a story: the alerts arrive at their times, and a stand-in voice takes <paramref name="sayFor"/>
    /// seconds for each utterance and asks for the next one the moment it is free. Answers with what was said and
    /// when ("2.4 2x: attack"), in steps of a tenth of a second, for a minute after the last alert.</summary>
    private static List<string> Play(SpokenAlerts spoken, SpeechOptions options, double sayFor, params Alert[] alerts)
    {
        var said = new List<string>();
        int last = alerts.Length == 0 ? 0 : alerts.Max(a => (int)Math.Round(a.At * 10));
        int busyUntil = -1;
        for (int tick = 0; tick <= last + 600; tick++)
        {
            if (tick == busyUntil)
            {
                spoken.Finished();
                busyUntil = -1;
            }
            foreach (var a in alerts.Where(a => (int)Math.Round(a.At * 10) == tick))
                spoken.Raised(new AlertNotice(At(tick), a.Who, a.Event, a.Severity, false), options, a.Quiet, a.Held, a.Insist);
            if (busyUntil >= 0) continue;
            var next = spoken.Next(At(tick), out _);
            if (next == null) continue;
            said.Add((tick / 10.0).ToString("0.0", CultureInfo.InvariantCulture) + " " + Say(next));
            busyUntil = tick + (int)Math.Round(sayFor * 10);
        }
        return said;
    }

    private static List<string> Play(double sayFor, params Alert[] alerts) => Play(new SpokenAlerts(), Every, sayFor, alerts);

    // ── the stories ──────────────────────────────────────────────────────────

    [Fact]
    public void OneAlert_IsSaidOnce_AfterTheGatherTime()
    {
        Assert.Equal(new[] { "0.4 " + A + ": attack" }, Play(2.0, new Alert(0, A, "attack")));
        Assert.Equal(TimeSpan.FromMilliseconds(400), SpokenAlerts.Gather);
    }

    /// <summary>Ten clients take one fleet warp within a tenth of a second: one sentence, not ten.</summary>
    [Fact]
    public void AlertsOfOneEventThatArriveTogether_AreSaidAsOne()
    {
        Assert.Equal(new[] { "0.4 3x: attack" },
            Play(2.0, new Alert(0, A, "attack"), new Alert(0.1, B, "attack"), new Alert(0.3, C, "attack")));
        // Two events at once are two sentences: who needs what is the point of a voice.
        Assert.Equal(new[] { "0.4 2x: attack", "2.4 " + C + ": decloak" },
            Play(2.0, new Alert(0, A, "attack"), new Alert(0, C, "decloak"), new Alert(0.2, B, "attack")));
    }

    /// <summary>What comes in while its event is being said can't join that sentence any more: it is said after it,
    /// and what came in meanwhile is one sentence again.</summary>
    [Fact]
    public void AlertsThatArriveWhileTheirEventIsBeingSaid_AreSaidAfterIt_AsOne()
    {
        Assert.Equal(new[] { "0.4 " + A + ": attack", "2.4 2x: attack" },
            Play(2.0, new Alert(0, A, "attack"), new Alert(1.0, B, "attack"), new Alert(1.5, C, "attack")));
    }

    /// <summary>Critical before warning before info. The info alert was ready first, and still the critical one that
    /// came two tenths later is said first: nothing had been started yet.</summary>
    [Fact]
    public void TheMostSevereIsSaidFirst_AndWithinOneSeverityTheOneThatCameFirst()
    {
        Assert.Equal(new[]
            {
                "0.6 " + C + ": attack", "2.6 " + D + ": decloak", "4.6 " + B + ": fleet_invite", "6.6 " + A + ": mine_asteroid_depleted",
            },
            Play(2.0, new Alert(0, A, "mine_asteroid_depleted", "info"), new Alert(0.1, B, "fleet_invite", "warning"),
                new Alert(0.2, C, "attack"), new Alert(0.3, D, "decloak")));
    }

    /// <summary>Review Focus: speech never tells of something old. Six events at once and a voice that takes three
    /// seconds each: four are said, and the two whose turn comes after ten seconds are never said.</summary>
    [Fact]
    public void WhatHasWaitedTooLong_IsNeverSaid()
    {
        var spoken = new SpokenAlerts();
        var said = Play(spoken, Every, 3.0, Enumerable.Range(1, 6).Select(i => new Alert(0, A, "custom:rule" + i)).ToArray());
        Assert.Equal(new[] { "0.4 " + A + ": custom:rule1", "3.4 " + A + ": custom:rule2", "6.4 " + A + ": custom:rule3", "9.4 " + A + ": custom:rule4" }, said);
        Assert.Equal(2, spoken.Dropped);
        Assert.Equal(0, spoken.Waiting);
        Assert.Equal(TimeSpan.FromSeconds(10), SpokenAlerts.MaxAge);
    }

    /// <summary>Under fire for a minute, an alert every five seconds: the voice says it at the start and again after
    /// half a minute, not twelve times. Another client that comes under fire meanwhile is said.</summary>
    [Fact]
    public void TheSameAlertOnTheSameClient_IsNotSaidAgainWithinHalfAMinute()
    {
        var fire = Enumerable.Range(0, 13).Select(i => new Alert(i * 5, A, "attack")).Append(new Alert(12, B, "attack")).ToArray();
        Assert.Equal(new[] { "0.4 " + A + ": attack", "12.4 " + B + ": attack", "30.4 " + A + ": attack", "60.4 " + A + ": attack" }, Play(2.0, fire));
        Assert.Equal(30, SpokenAlerts.SameAgainSeconds);
    }

    /// <summary>An event's own sound quiet time (Alerts › Sounds) holds its speech as it holds its sound, when it is
    /// the longer of the two.</summary>
    [Fact]
    public void AnEventsSoundQuietTime_HoldsItsSpeechToo_WhenItIsLonger()
    {
        Assert.Equal(new[] { "0.4 " + A + ": attack", "121.4 " + A + ": attack" },
            Play(2.0, new Alert(0, A, "attack", Quiet: 120), new Alert(60, A, "attack", Quiet: 120), new Alert(121, A, "attack", Quiet: 120)));
        // A quiet time shorter than half a minute changes nothing: the half minute stands.
        Assert.Equal(new[] { "0.4 " + A + ": attack", "30.4 " + A + ": attack" },
            Play(2.0, new Alert(0, A, "attack", Quiet: 5), new Alert(10, A, "attack", Quiet: 5), new Alert(30, A, "attack", Quiet: 5)));
    }

    /// <summary>What "insist" is for (the last word of a chain of repeats, Task 3): said although the same alert was
    /// said seconds ago.</summary>
    [Fact]
    public void AnAlertThatInsists_IsSaidWithinTheQuietTime()
    {
        Assert.Equal(new[] { "0.4 " + A + ": attack", "5.4 " + A + ": attack" },
            Play(2.0, new Alert(0, A, "attack"), new Alert(5, A, "attack", Insist: true)));
    }

    // ── what is taken and what is not ────────────────────────────────────────

    private static AlertNotice Notice(int tenths, string who, string evt, string severity = "critical") => new(At(tenths), who, evt, severity, false);

    [Fact]
    public void SwitchedOff_OrHeldByDoNotDisturb_OrBelowTheChosenSeverity_NothingIsTaken()
    {
        var spoken = new SpokenAlerts();
        Assert.Equal(SpokenAlerts.Taken.Off, spoken.Raised(Notice(0, A, "attack"), new SpeechOptions(false, 2, 100), 0, soundsHeld: false));
        Assert.Equal(SpokenAlerts.Taken.Held, spoken.Raised(Notice(0, A, "attack"), Every, 0, soundsHeld: true));
        Assert.Equal(SpokenAlerts.Taken.NotThisSeverity, spoken.Raised(Notice(0, A, "fleet_invite", "warning"), CriticalOnly, 0, soundsHeld: false));
        Assert.Equal(SpokenAlerts.Taken.NotThisSeverity, spoken.Raised(Notice(0, "", "attack"), Every, 0, soundsHeld: false));
        Assert.Equal(0, spoken.Waiting);
        // None of them counts as "said": the same alert is taken the moment nothing holds it.
        Assert.Equal(SpokenAlerts.Taken.Queued, spoken.Raised(Notice(1, A, "attack"), Every, 0, soundsHeld: false));
        Assert.Equal(1, spoken.Waiting);
    }

    [Theory]
    [InlineData(0, "critical", true)]
    [InlineData(0, "warning", false)]
    [InlineData(1, "warning", true)]
    [InlineData(1, "info", false)]
    [InlineData(2, "info", true)]
    public void OnlyTheSeveritiesThePlayerChose_AreSpoken(int from, string severity, bool taken)
    {
        var result = new SpokenAlerts().Raised(Notice(0, A, "attack", severity), new SpeechOptions(true, from, 100), 0, soundsHeld: false);
        Assert.Equal(taken ? SpokenAlerts.Taken.Queued : SpokenAlerts.Taken.NotThisSeverity, result);
    }

    /// <summary>A character is in a sentence once, whatever the case of its name. The same alert on the same client
    /// again while its sentence still waits is no second name and no second sentence, but it is not lost either: the
    /// sentence tells of the newest of them, under the spelling the name had first (RB-I1).</summary>
    [Fact]
    public void ACharacterIsCountedOnceInASentence_WhateverItsCase()
    {
        var spoken = new SpokenAlerts();
        Assert.Equal(SpokenAlerts.Taken.Queued, spoken.Raised(Notice(0, A, "attack"), Every, 0, false));
        Assert.Equal(SpokenAlerts.Taken.Merged, spoken.Raised(Notice(1, B, "attack"), Every, 0, false));
        Assert.Equal(SpokenAlerts.Taken.Quiet, spoken.Raised(Notice(2, A.ToUpperInvariant(), "attack"), Every, 0, false));
        Assert.Equal(SpokenAlerts.Taken.Again, spoken.Raised(Notice(3, A.ToUpperInvariant(), "attack"), Every, 0, false, insist: true));
        var said = spoken.Next(At(10), out _);
        Assert.Equal(new[] { A, B }, said!.Characters);                            // once, and as it was spelled first
        Assert.Equal(new[] { A, B }, said.Alerts.Select(alert => alert.Character));
        Assert.Equal(new[] { At(3), At(1) }, said.Alerts.Select(alert => alert.RaisedUtc));    // Alpha's alert is its newest
        Assert.Equal(At(1), said.FirstUtc);
    }

    /// <summary>RB-I1, the story: a twelve-second sentence is being said, and Alpha is hit at 1 s and again at 6 s and
    /// at 11 s, while its sentence waits. When the voice is free, the last hit is 1.4 s old: Alpha is said. (Held to
    /// the first hit's age, the sentence was let go as 11.4 s old, and Alpha was never told.) The half minute then
    /// counts from the hit the sentence told of.</summary>
    [Fact]
    public void ARepeatWhileItsSentenceWaits_MakesTheSentenceTellOfTheNewestHit()
    {
        var spoken = new SpokenAlerts();
        spoken.Raised(Notice(0, "Fixture Zulu", "fleet_invite", "info"), Every, 0, false);
        Assert.NotNull(spoken.Next(At(4), out _));                                  // being said, for twelve seconds
        Assert.Equal(SpokenAlerts.Taken.Queued, spoken.Raised(Notice(10, A, "attack"), Every, 0, false));
        Assert.Equal(SpokenAlerts.Taken.Quiet, spoken.Raised(Notice(60, A, "attack"), Every, 0, false));
        Assert.Equal(SpokenAlerts.Taken.Quiet, spoken.Raised(Notice(110, A, "attack"), Every, 0, false));
        Assert.Equal(1, spoken.Waiting);
        spoken.Finished();
        var said = spoken.Next(At(124), out _);
        Assert.NotNull(said);
        Assert.Equal((A, At(110)), (Assert.Single(said!.Characters), said.FirstUtc));
        Assert.Equal(0, spoken.Dropped);
        spoken.Finished();
        Assert.Equal(SpokenAlerts.Taken.Quiet, spoken.Raised(Notice(160, A, "attack"), Every, 0, false));
        Assert.Equal(SpokenAlerts.Taken.Quiet, spoken.Raised(Notice(409, A, "attack"), Every, 0, false));    // 29.9 s after the hit at 11 s
        Assert.Equal(SpokenAlerts.Taken.Queued, spoken.Raised(Notice(410, A, "attack"), Every, 0, false));

        // Only that client's alert is renewed: who shares the sentence keeps its own time, and goes when it is too old.
        var shared = new SpokenAlerts();
        shared.Raised(Notice(0, "Fixture Zulu", "fleet_invite", "info"), Every, 0, false);
        Assert.NotNull(shared.Next(At(4), out _));
        shared.Raised(Notice(10, A, "decloak"), Every, 0, false);
        shared.Raised(Notice(11, B, "decloak"), Every, 0, false);
        shared.Raised(Notice(100, B.ToLowerInvariant(), "decloak"), Every, 0, false);
        shared.Finished();
        Assert.Equal(new[] { B }, shared.Next(At(112), out _)!.Characters);         // Alpha's is 10.2 s old, Bravo's newest 1.2 s

        // What was renewed and then not said was never said: the mark it left goes with it, whichever hit made it.
        var unsaid = new SpokenAlerts();
        unsaid.Raised(Notice(0, A, "attack"), Every, 0, false);
        unsaid.Raised(Notice(2, A, "attack"), Every, 0, false);
        unsaid.NotSaid(unsaid.Next(At(4), out _)!.Alerts);
        unsaid.Finished();
        Assert.Equal(SpokenAlerts.Taken.Queued, unsaid.Raised(Notice(5, A, "attack"), Every, 0, false));
        var cleared = new SpokenAlerts();
        cleared.Raised(Notice(0, A, "attack"), Every, 0, false);
        cleared.Raised(Notice(2, A, "attack"), Every, 0, false);
        cleared.Clear();
        Assert.Equal(SpokenAlerts.Taken.Queued, cleared.Raised(Notice(5, A, "attack"), Every, 0, false));
    }

    /// <summary>RB-m1, the story: six fresh warning sentences wait, and a critical alert arrives that was raised eleven
    /// seconds before the ways were told of it. It can no longer be said when its turn comes, so it must not push a
    /// fresh sentence out and then be let go itself: it is refused, nothing is counted as let go, and it leaves no
    /// mark. Nor does it take the place of a fresher alert of its own client that waits.</summary>
    [Fact]
    public void AnAlertThatIsAlreadyTooOldWhenItIsTold_IsRefused_AndPushesNothingOut()
    {
        static AlertNotice Told(int tenths, int raisedTenths, string who, string evt) =>
            new(At(tenths), who, evt, "critical", false) { RaisedUtc = At(raisedTenths) };

        var spoken = new SpokenAlerts();
        spoken.Raised(Notice(0, "Fixture Zulu", "fleet_invite", "info"), Every, 0, false);
        Assert.NotNull(spoken.Next(At(4), out _));                                  // the voice is busy
        for (int i = 1; i <= 6; i++) spoken.Raised(Notice(50 + i, A, "custom:warn" + i, "warning"), Every, 0, false);
        Assert.Equal(SpokenAlerts.Taken.TooOld, spoken.Raised(Told(60, -50, B, "attack"), Every, 0, false));
        Assert.Equal((6, 0), (spoken.Waiting, spoken.Dropped));
        Assert.Equal(SpokenAlerts.Taken.TooOld, spoken.Raised(Told(61, -50, A, "custom:warn1"), Every, 0, false));   // not put in a fresher one's place
        spoken.Finished();
        var said = spoken.Next(At(94), out _)!;
        Assert.Equal(("custom:warn1", At(51)), (said.EventKey, said.FirstUtc));     // the sentence it would have pushed out is said
        spoken.Finished();
        // It left no mark: the same alert, fresh, is taken at once. Exactly ten seconds late is not "more than ten".
        Assert.Equal(SpokenAlerts.Taken.Queued, spoken.Raised(Told(95, -5, B, "attack"), Every, 0, false));
        Assert.Equal(SpokenAlerts.Taken.TooOld, spoken.Raised(Told(96, -5, B, "decloak"), Every, 0, false));
    }

    /// <summary>At most six wait. A seventh that is more severe than something waiting takes the place of the least
    /// severe one, the oldest of those; a seventh that is not is itself the one not said.</summary>
    [Fact]
    public void WhenTooManyWait_TheLeastSevereMakesRoom()
    {
        var spoken = new SpokenAlerts();
        Assert.Equal(6, SpokenAlerts.MaxWaiting);
        spoken.Raised(Notice(0, A, "warn1", "warning"), Every, 0, false);
        for (int i = 1; i <= 5; i++) Assert.Equal(SpokenAlerts.Taken.Queued, spoken.Raised(Notice(i, A, "info" + i, "info"), Every, 0, false));
        Assert.Equal(6, spoken.Waiting);

        Assert.Equal(SpokenAlerts.Taken.Full, spoken.Raised(Notice(6, A, "info6", "info"), Every, 0, false));
        Assert.Equal(SpokenAlerts.Taken.Queued, spoken.Raised(Notice(6, A, "attack"), Every, 0, false));
        Assert.Equal(6, spoken.Waiting);
        Assert.Equal(1, spoken.Dropped);

        var order = new List<string>();
        while (spoken.Next(At(60), out _) is { } next)
        {
            order.Add(next.EventKey);
            spoken.Finished();
        }
        // The critical one first; "info1", the oldest of the least severe, is the one that made room.
        Assert.Equal(new[] { "attack", "warn1", "info2", "info3", "info4", "info5" }, order);
    }

    [Fact]
    public void WhileSomethingIsBeingSaid_NothingElseIsHandedOut()
    {
        var spoken = new SpokenAlerts();
        spoken.Raised(Notice(0, A, "attack"), Every, 0, false);
        spoken.Raised(Notice(0, A, "decloak"), Every, 0, false);
        Assert.NotNull(spoken.Next(At(10), out _));
        Assert.Null(spoken.Next(At(11), out var wait));
        Assert.Equal(TimeSpan.Zero, wait);
        spoken.Finished();
        Assert.Equal("decloak", spoken.Next(At(12), out _)!.EventKey);
    }

    /// <summary>The voice's loop asks how long to wait when the next utterance is still gathering.</summary>
    [Fact]
    public void WhileTheNextOneIsStillGathering_TheAnswerIsHowLongToWait()
    {
        var spoken = new SpokenAlerts();
        Assert.Null(spoken.Next(At(0), out var none));
        Assert.Equal(TimeSpan.Zero, none);                              // nothing waits: nothing to wait for
        spoken.Raised(Notice(0, A, "attack"), Every, 0, false);
        Assert.Null(spoken.Next(At(1), out var wait));
        Assert.Equal(TimeSpan.FromMilliseconds(300), wait);
        Assert.NotNull(spoken.Next(At(4), out _));
    }

    /// <summary>The PC's clock set back or forward while something waits: what the clock can no longer place is not
    /// said, and nothing waits for ever.</summary>
    [Theory]
    [InlineData(-110)]
    [InlineData(110)]
    public void AClockThatJumped_DropsWhatItCanNoLongerPlace(int tenths)
    {
        var spoken = new SpokenAlerts();
        spoken.Raised(Notice(0, A, "attack"), Every, 0, false);
        Assert.Null(spoken.Next(At(tenths), out var wait));
        Assert.Equal(TimeSpan.Zero, wait);
        Assert.Equal(0, spoken.Waiting);
        Assert.Equal(1, spoken.Dropped);
    }

    [Fact]
    public void Clear_DropsWhatWaits()
    {
        var spoken = new SpokenAlerts();
        spoken.Raised(Notice(0, A, "attack"), Every, 0, false);
        spoken.Clear();
        Assert.Equal(0, spoken.Waiting);
        Assert.Null(spoken.Next(At(10), out _));
        // What was let go was never said: the same alert is taken the moment speech is on again.
        Assert.Equal(SpokenAlerts.Taken.Queued, spoken.Raised(Notice(20, A, "attack"), Every, 0, false));
    }

    // ── what was not said was never said ─────────────────────────────────────

    /// <summary>A sentence that is let go as too old was never said. The same alert on the same client must not be
    /// held as "said a moment ago" then: the client would stay silent through every further hit for half a minute.</summary>
    [Fact]
    public void WhatIsLetGoAsTooOld_WasNeverSaid_SoTheSameAlertIsTakenAgain()
    {
        var spoken = new SpokenAlerts();
        spoken.Raised(Notice(0, B, "regroup", "info"), Every, 0, false);
        Assert.NotNull(spoken.Next(At(4), out _));                                  // the voice starts, and hangs
        Assert.Equal(SpokenAlerts.Taken.Queued, spoken.Raised(Notice(10, A, "attack"), Every, 0, false));
        Assert.Equal(SpokenAlerts.Taken.Quiet, spoken.Raised(Notice(50, A, "attack"), Every, 0, false));    // while it waits to be said
        spoken.Finished();                                                          // the voice is given up after 20 s
        Assert.Null(spoken.Next(At(204), out _));                                   // Alpha's alert is 19.4 s old: let go
        Assert.Equal(1, spoken.Dropped);
        Assert.Equal(SpokenAlerts.Taken.Queued, spoken.Raised(Notice(210, A, "attack"), Every, 0, false));
    }

    /// <summary>A sentence that a more severe one pushed out was never said either.</summary>
    [Fact]
    public void WhatIsPushedOut_WasNeverSaid_SoTheSameAlertIsTakenAgain()
    {
        var spoken = new SpokenAlerts();
        for (int i = 1; i <= 6; i++) spoken.Raised(Notice(0, A, "custom:warn" + i, "warning"), Every, 0, false);
        Assert.Equal(SpokenAlerts.Taken.Queued, spoken.Raised(Notice(1, B, "attack"), Every, 0, false));    // pushes "custom:warn1" out
        Assert.Equal(1, spoken.Dropped);
        while (spoken.Next(At(10), out _) != null) spoken.Finished();               // everything that still waited is said
        Assert.Equal(SpokenAlerts.Taken.Queued, spoken.Raised(Notice(50, A, "custom:warn1", "warning"), Every, 0, false));
        Assert.Equal(SpokenAlerts.Taken.Quiet, spoken.Raised(Notice(50, A, "custom:warn2", "warning"), Every, 0, false));   // that one was said
    }

    /// <summary>What was handed out and then not said (the voice threw or hung, or whoever speaks let it go when its
    /// turn came) was never heard: its marks go, and only its own. What was said keeps them.</summary>
    [Fact]
    public void WhatWasHandedOutAndNotSaid_LosesItsMarks_AndOnlyItsOwn()
    {
        var spoken = new SpokenAlerts();
        AlertNotice a = Notice(0, A, "attack"), b = Notice(1, B, "attack");
        spoken.Raised(a, Every, 0, false);
        spoken.Raised(b, Every, 0, false);
        var said = spoken.Next(At(4), out _)!;
        spoken.NotSaid(new[] { b });                                                // Bravo left the sentence when its turn came
        spoken.Finished();
        Assert.Equal(SpokenAlerts.Taken.Quiet, spoken.Raised(Notice(50, A, "attack"), Every, 0, false));
        Assert.Equal(SpokenAlerts.Taken.Queued, spoken.Raised(Notice(50, B, "attack"), Every, 0, false));
        Assert.Equal(new[] { a, b }, said.Alerts);                                  // the sentence names the alerts behind it

        // A mark that a later alert of the same client and event has made is not the earlier sentence's to take.
        var again = new SpokenAlerts();
        again.Raised(a, Every, 0, false);
        Assert.NotNull(again.Next(At(4), out _));                                   // being said, and the voice hangs
        Assert.Equal(SpokenAlerts.Taken.Queued, again.Raised(Notice(100, A, "attack"), Every, 0, false, insist: true));   // the last word of a chain
        again.NotSaid(new[] { a });
        again.Finished();
        Assert.Equal(SpokenAlerts.Taken.Quiet, again.Raised(Notice(150, A, "attack"), Every, 0, false));
    }

    /// <summary>A client whose alert joins a sentence that has waited almost ten seconds keeps its own time: when the
    /// sentence's turn comes only the clients whose own alert is too old go, and the rest are said.</summary>
    [Fact]
    public void AMergedSentence_KeepsEachClientsOwnTime_AndOnlyTheOldOnesGo()
    {
        var spoken = new SpokenAlerts();
        spoken.Raised(Notice(0, C, "regroup", "info"), Every, 0, false);
        Assert.NotNull(spoken.Next(At(4), out _));                                  // the voice is busy
        spoken.Raised(Notice(5, A, "decloak"), Every, 0, false);
        Assert.Equal(SpokenAlerts.Taken.Merged, spoken.Raised(Notice(104, B, "decloak"), Every, 0, false));
        spoken.Finished();
        var next = spoken.Next(At(106), out _);                                     // Alpha's alert is 10.1 s old, Bravo's 0.2 s
        Assert.NotNull(next);
        Assert.Equal(new[] { B }, next!.Characters);
        Assert.Equal(At(104), next.FirstUtc);                                       // the first of those that are said
        Assert.Equal(0, spoken.Dropped);                                            // the sentence was said
        spoken.Finished();
        // Alpha was never told, so its alert is taken afresh. Bravo was told.
        Assert.Equal(SpokenAlerts.Taken.Queued, spoken.Raised(Notice(110, A, "decloak"), Every, 0, false));
        Assert.Equal(SpokenAlerts.Taken.Quiet, spoken.Raised(Notice(110, B, "decloak"), Every, 0, false));
    }

    /// <summary>Six sentences that are too old to be said must not make a fresh alert the one that is refused.</summary>
    [Fact]
    public void SentencesTooOldToBeSaid_DoNotRefuseAFreshAlert()
    {
        var spoken = new SpokenAlerts();
        spoken.Raised(Notice(0, C, "regroup", "info"), Every, 0, false);
        Assert.NotNull(spoken.Next(At(4), out _));                                  // the voice hangs
        for (int i = 1; i <= 6; i++) spoken.Raised(Notice(10, A, "custom:rule" + i), Every, 0, false);
        Assert.Equal(6, spoken.Waiting);
        Assert.Equal(SpokenAlerts.Taken.Queued, spoken.Raised(Notice(150, B, "warp_scramble"), Every, 0, false));
        Assert.Equal((1, 6), (spoken.Waiting, spoken.Dropped));
    }

    /// <summary>After letting a sentence go, the next one is looked at in the same breath. Whoever speaks is told
    /// "nothing waits" only when nothing does: it would go idle with a sentence still waiting.</summary>
    [Fact]
    public void AfterLettingOneGo_TheNextSentenceIsHandedOut()
    {
        var spoken = new SpokenAlerts();
        spoken.Raised(Notice(0, A, "attack"), Every, 0, false);
        spoken.Raised(Notice(90, B, "decloak"), Every, 0, false);
        var next = spoken.Next(At(105), out _);                                     // "attack" is 10.5 s old, "decloak" 1.5 s
        Assert.Equal("decloak", next?.EventKey);
        Assert.Equal((1, 0), (spoken.Dropped, spoken.Waiting));
    }

    /// <summary>The ten seconds are "more than ten": an alert that is exactly ten seconds old is still said.</summary>
    [Fact]
    public void AnAlertOfExactlyTenSeconds_IsStillSaid_AndATenthMoreIsNot()
    {
        var spoken = new SpokenAlerts();
        spoken.Raised(Notice(0, A, "attack"), Every, 0, false);
        var said = spoken.Next(At(100), out _);
        Assert.NotNull(said);
        Assert.Equal(At(0), said!.FirstUtc);                                        // when its alert was raised, not when it was handed out
        spoken.Finished();
        spoken.Raised(Notice(1000, A, "decloak"), Every, 0, false);
        Assert.Null(spoken.Next(At(1101), out _));
        Assert.Equal(1, spoken.Dropped);
    }

    // ── the clocks ───────────────────────────────────────────────────────────

    /// <summary>Two clocks. How old an alert is counts from when it was RAISED: the ways are told of an alert only
    /// after the border, the badge, the toast and the sound were posted (the dispatch can be held up), and an alert
    /// told eleven seconds late is not news any more. The gather time and the half minute count from when the ways were TOLD.</summary>
    [Fact]
    public void AnAlertsAge_CountsFromWhenItWasRaised_AndTheHalfMinute_FromWhenItWasTold()
    {
        static AlertNotice Told(int tenths, int raisedTenths, string who, string evt) =>
            new(At(tenths), who, evt, "critical", false) { RaisedUtc = At(raisedTenths) };

        var late = new SpokenAlerts();
        Assert.Equal(SpokenAlerts.Taken.TooOld, late.Raised(Told(110, 0, A, "attack"), Every, 0, false));    // told 11 s after it was raised
        Assert.Null(late.Next(At(114), out var wait));
        // Never said, and never taken (RB-m1): it did not wait, so it is not counted as let go either.
        Assert.Equal((TimeSpan.Zero, 0, 0), (wait, late.Dropped, late.Waiting));

        var spoken = new SpokenAlerts();
        spoken.Raised(Told(50, 0, A, "attack"), Every, 0, false);                   // raised at 0, told at 5 s
        Assert.Null(spoken.Next(At(52), out wait));
        Assert.Equal(TimeSpan.FromMilliseconds(200), wait);                         // it gathers from when it was told
        var said = spoken.Next(At(54), out _)!;
        Assert.Equal(At(0), said.FirstUtc);
        spoken.Finished();
        // 29.9 s after the first one was told, which is 34.9 s after it was raised: held. Half a minute after: said.
        Assert.Equal(SpokenAlerts.Taken.Quiet, spoken.Raised(Told(349, 349, A, "attack"), Every, 0, false));
        Assert.Equal(SpokenAlerts.Taken.Queued, spoken.Raised(Told(350, 350, A, "attack"), Every, 0, false));
    }

    /// <summary>The PC's clock stepped back between the raise and the tell: the alert's raise time is then LATER than
    /// the time the ways were told. The alert is no younger than "told just now": its ten seconds count from the
    /// earlier of the two, or it could be said up to twenty seconds after it was told.</summary>
    [Fact]
    public void AnAlertRaisedAfterItWasTold_ByAClockThatSteppedBack_IsNoYoungerThanWhenItWasTold()
    {
        var spoken = new SpokenAlerts();
        spoken.Raised(Notice(0, B, "regroup", "info"), Every, 0, false);
        Assert.NotNull(spoken.Next(At(4), out _));                                  // the voice is busy
        spoken.Raised(new AlertNotice(At(50), A, "attack", "critical", false) { RaisedUtc = At(140) }, Every, 0, false);
        spoken.Raised(new AlertNotice(At(50), A, "decloak", "critical", false) { RaisedUtc = At(140) }, Every, 0, false);
        spoken.Finished();
        var said = spoken.Next(At(54), out _);
        Assert.Equal(At(50), said?.FirstUtc);                                       // told at 5 s: that is its time
        spoken.Finished();
        Assert.Null(spoken.Next(At(151), out _));                                   // 10.1 s after it was told: let go
        Assert.Equal(1, spoken.Dropped);
    }

    /// <summary>A clock set back by a few seconds must not make a waiting sentence wait that long again, with the
    /// voice free and everything else behind it: its age starts anew.</summary>
    [Fact]
    public void AClockSetBackAFewSeconds_DoesNotHoldASentenceForThoseSeconds()
    {
        var spoken = new SpokenAlerts();
        spoken.Raised(Notice(50, A, "attack"), Every, 0, false);
        Assert.Null(spoken.Next(At(1), out var wait));                               // the clock was set back by 4.9 s
        Assert.Equal(SpokenAlerts.Gather, wait);
        var said = spoken.Next(At(1) + wait, out _);
        Assert.NotNull(said);
        Assert.Equal(At(1), said!.FirstUtc);                                        // and its ten seconds count from there too
    }

    /// <summary>Nor may a clock set back hold an alert as "said a moment ago" for as long as it went back.</summary>
    [Fact]
    public void AClockSetBack_DoesNotHoldTheSameAlertAsSaidAMomentAgo()
    {
        var spoken = new SpokenAlerts();
        spoken.Raised(Notice(1000, A, "attack"), Every, 0, false);
        Assert.NotNull(spoken.Next(At(1004), out _));
        spoken.Finished();
        Assert.Equal(SpokenAlerts.Taken.Queued, spoken.Raised(Notice(500, A, "attack"), Every, 0, false));   // fifty seconds "before" it was said
    }

    /// <summary>A client that joined a sentence was told as well: its alert is not said again within the half minute.</summary>
    [Fact]
    public void AClientThatJoinedASentence_IsNotToldAgainWithinHalfAMinute()
    {
        Assert.Equal(new[] { "0.4 2x: attack", "30.5 " + B + ": attack" },
            Play(2.0, new Alert(0, A, "attack"), new Alert(0.1, B, "attack"), new Alert(5, B, "attack"), new Alert(30.1, B, "attack")));
    }

    /// <summary>The "said at" marks are bounded. After hundreds of clients and events the old ones are let go, the
    /// ones older than an hour first, and with them only the memory that something was said.</summary>
    [Fact]
    public void TheMarks_AreBounded_AndTheOnesOlderThanAnHourGoFirst()
    {
        static void Say(SpokenAlerts spoken, int tenths, string evt)
        {
            Assert.Equal(SpokenAlerts.Taken.Queued, spoken.Raised(Notice(tenths, A, evt), Every, 0, false));
            Assert.NotNull(spoken.Next(At(tenths + 4), out _));
            spoken.Finished();
        }

        // 600 different alerts in one moment: more marks than are kept, and none of them old. The first is forgotten.
        var many = new SpokenAlerts();
        for (int i = 0; i < 600; i++) Say(many, 0, "custom:" + i);
        Assert.Equal(SpokenAlerts.Taken.Queued, many.Raised(Notice(5, A, "custom:0"), Every, 0, false));

        // 511 marks, and two hours later two more: the old ones make room, and the new ones are kept.
        const int twoHours = 2 * 60 * 60 * 10;
        var old = new SpokenAlerts();
        for (int i = 0; i < 511; i++) Say(old, 0, "custom:" + i);
        Say(old, twoHours, "attack");
        Say(old, twoHours + 10, "decloak");
        Assert.Equal(SpokenAlerts.Taken.Quiet, old.Raised(Notice(twoHours + 20, A, "attack"), Every, 0, false));
    }

    // ── the sentence ─────────────────────────────────────────────────────────

    /// <summary>The sentence is the name, a comma and the event's name; for two clients both names; for three or
    /// more one format with the count and the event's name as its arguments. A name is never a format, whatever it
    /// holds, and every name is cleaned for speaking.</summary>
    [Fact]
    public void TheSentence_NamesTheCharacterOrTheCount_AndANameIsOnlyEverAnArgument()
    {
        static string Str(string key, string english) => key == "L.Speech.Many" ? "<{0}|{1}>" : english;
        var one = new Utterance("attack", "critical", new[] { "Fixture {0}{1}{9}\r\nAlpha" }, Start);
        Assert.Equal("Fixture {0}{1}{9} Alpha, event attack", SpokenAlerts.Text(one, key => "event " + key, Str));
        // Two clients are both named, with the separator the sentence for one has: who needs you is the point of a voice.
        var two = new Utterance("attack", "critical", new[] { A, "Fixture {1}\tBravo" }, Start);
        Assert.Equal(A + ", Fixture {1} Bravo, event attack", SpokenAlerts.Text(two, key => "event " + key, Str));
        // Three or more are counted.
        var many = new Utterance("custom:ab12cd34", "warning", new[] { A, B, C }, Start);
        Assert.Equal("<3|a rule named {0}>", SpokenAlerts.Text(many, _ => "a rule named {0}", Str));
        Assert.Equal("<4|event attack>", SpokenAlerts.Text(new Utterance("attack", "critical", new[] { A, B, C, D }, Start), key => "event " + key, Str));

        // The English, as the app says it when no language is loaded: the name first, then the event.
        var english = SpokenAlerts.Text(new Utterance("attack", "critical", new[] { A }, Start), _ => "Under attack", (_, e) => e);
        Assert.StartsWith(A, english);
        Assert.EndsWith("Under attack", english);
        Assert.Contains("3", SpokenAlerts.Text(many, _ => "Under attack", (_, e) => e));

        // An event's or a rule's name is cleaned for speaking as a character's is: one line, whichever sentence it is.
        Assert.Equal(A + ", first line second line", SpokenAlerts.Text(new Utterance("x", "critical", new[] { A }, Start), _ => "first line\r\nsecond\tline", Str));
        Assert.Equal("<3|first line second line>", SpokenAlerts.Text(many, _ => "first line\r\nsecond\tline", Str));
    }

    /// <summary>What is spoken is short, so that no sentence keeps the voice about as long as an alert may wait: a
    /// character's name up to 40 characters, an event's or a rule's up to 48, cut at the end of a word where there
    /// is one, and never inside a character that takes two units.</summary>
    [Fact]
    public void WhatIsSpoken_IsCapped_AtTheEndOfAWord_AndNeverInsideACharacter()
    {
        Assert.Equal((40, 48), (SpokenAlerts.MaxNameLength, SpokenAlerts.MaxEventLength));
        static string Str(string key, string english) => key == "L.Speech.Many" ? "<{0}|{1}>" : english;
        static string Name(string who) => SpokenAlerts.Text(new Utterance("x", "critical", new[] { who }, Start), _ => "E", Str)[..^3];
        static string Event(string name) => SpokenAlerts.Text(new Utterance("x", "critical", new[] { "N" }, Start), _ => name, Str)[3..];

        string a = new('a', 20), b = new('b', 20);
        string longest = "Fixture Abcdefghijklmnopq Rstuvwxyzabc";                  // 38 characters; EVE allows 37
        Assert.Equal(longest, Name(longest));
        Assert.Equal("Fixture " + a, Name("Fixture " + a + " " + b));               // the cut would fall inside the last word
        Assert.Equal(new string('n', 40), Name(new string('n', 60)));               // one long word: no end of a word to cut at
        string exact = "Fixture " + a + " " + new string('c', 11);
        Assert.Equal(40, exact.Length);
        Assert.Equal(exact, Name(exact));
        Assert.Equal(exact, Name(exact + " dddd"));                                 // the cut is at the end of a word already
        string twoUnits = char.ConvertFromUtf32(0x1F534);
        Assert.Equal(new string('x', 39), Name(new string('x', 39) + twoUnits + "yyy"));
        Assert.Equal("Fixture", Name("Fixture " + new string('x', 31) + twoUnits + "yyy"));

        string words = string.Join(" ", Enumerable.Repeat("word", 20));             // 99 characters
        string kept = string.Join(" ", Enumerable.Repeat("word", 9));               // 44: the tenth word would be cut
        Assert.Equal(kept, Event(words));
        Assert.Equal("<3|" + kept + ">", SpokenAlerts.Text(new Utterance("x", "critical", new[] { A, B, C }, Start), _ => words, Str));
        // Both names of a sentence for two are held to their length.
        Assert.Equal("Fixture " + a + ", " + new string('n', 40) + ", E",
            SpokenAlerts.Text(new Utterance("x", "critical", new[] { "Fixture " + a + " " + b, new string('n', 60) }, Start), _ => "E", Str));
    }

    /// <summary>B-c1: no sentence keeps the voice longer than the longest sentence for one client does (a name of 40,
    /// a comma, an event's name of 48: 90 characters, about seven seconds). Two of EVE's longest names with the
    /// longest name a rule can have would be 118: such a sentence is said as the sentence that counts.</summary>
    [Fact]
    public void ASentenceForTwoThatWouldBeTooLong_IsSaidAsTheSentenceThatCounts()
    {
        Assert.Equal(90, SpokenAlerts.MaxSentenceLength);
        Assert.Equal(SpokenAlerts.MaxSentenceLength, SpokenAlerts.MaxNameLength + ", ".Length + SpokenAlerts.MaxEventLength);
        static string Str(string key, string english) => key == "L.Speech.Many" ? "<{0}|{1}>" : english;
        static string Said(string rule, params string[] clients) =>
            SpokenAlerts.Text(new Utterance("custom:ab12cd34", "critical", clients, Start), _ => rule, Str);

        const string first = "Fixture Abcdefghijklmnopq Rstuvwxyzab", second = "Fixture Bcdefghijklmnopqr Stuvwxyzabc";
        const string rule = "Fixture rule with a name of forty chars.";
        Assert.Equal((37, 37, 40), (first.Length, second.Length, rule.Length));
        Assert.Equal("<2|" + rule + ">", Said(rule, first, second));
        Assert.Equal(first + ", " + rule, Said(rule, first));                       // one client is always named

        // To the character: ninety is still said with both names, ninety-one is counted.
        string a = new('a', 40), b = new('b', 40);
        Assert.Equal(a + ", " + b + ", abcdef", Said("abcdef", a, b));
        Assert.Equal(90, Said("abcdef", a, b).Length);
        Assert.Equal("<2|abcdefg>", Said("abcdefg", a, b));

        // So nothing the app can say with names in it is longer than that, whatever the names and the rule are.
        string longName = string.Join(" ", Enumerable.Repeat("Fixture", 20)), longRule = string.Join(" ", Enumerable.Repeat("rule", 30));
        Assert.All(new[] { Said(longRule, longName), Said(longRule, longName, longName), Said(longRule, longName, longName, longName) },
            sentence => Assert.InRange(sentence.Length, 1, SpokenAlerts.MaxSentenceLength));
    }

    /// <summary>The sentence for several clients, in all nine languages: it keeps both of its arguments.</summary>
    [Fact]
    public void TheSentenceForSeveralClients_KeepsItsArguments_InEveryLanguage()
    {
        foreach (var lang in new[] { "en", "zh", "ru", "de", "fr", "es", "ja", "ko", "it" })
        {
            var many = TestStrings.Load(lang)["L.Speech.Many"];
            Assert.Contains("{0}", many);
            Assert.Contains("{1}", many);
        }
    }

    /// <summary>In Russian, Spanish and Italian an event's name is a singular participle ("Rezagado"), which a count
    /// before it would contradict aloud. There the event's name comes first, as a label, and the count after it.</summary>
    [Theory]
    [InlineData("ru")]
    [InlineData("es")]
    [InlineData("it")]
    public void WhereAnEventsNameIsASingularParticiple_TheSentenceForSeveralNamesTheEventFirst(string lang)
    {
        var many = TestStrings.Load(lang)["L.Speech.Many"];
        Assert.True(many.IndexOf("{1}", StringComparison.Ordinal) < many.IndexOf("{0}", StringComparison.Ordinal), lang + ": " + many);
    }

    /// <summary>FX-m8: a repeat of an alert that waits takes its place only when it was raised LATER. One raised
    /// earlier (the clock was set back eight seconds between the two) made the sentence eight seconds older than it
    /// was, and it was then let go as too old, unsaid. A repeat raised later still takes the place, as before.</summary>
    [Fact]
    public void ARepeatRaisedEarlierThanTheAlertThatWaits_DoesNotTakeItsPlace()
    {
        var spoken = new SpokenAlerts();
        Assert.Equal(SpokenAlerts.Taken.Queued, spoken.Raised(new AlertNotice(At(0), A, "attack", "critical", false), Every, 0, false));
        Assert.Equal(SpokenAlerts.Taken.Again, spoken.Raised(new AlertNotice(At(-80), A, "attack", "critical", false), Every, 0, false));
        var next = spoken.Next(At(30), out _);
        Assert.NotNull(next);
        Assert.Equal(At(0), Assert.Single(next!.Alerts).RaisedUtc);                  // said: three seconds old, not eleven
        spoken.Finished();

        var later = new SpokenAlerts();
        later.Raised(new AlertNotice(At(0), A, "attack", "critical", false), Every, 0, false);
        Assert.Equal(SpokenAlerts.Taken.Quiet, later.Raised(new AlertNotice(At(5), A, "attack", "critical", false), Every, 0, false));
        Assert.Equal(At(5), Assert.Single(later.Next(At(10), out _)!.Alerts).RaisedUtc);
    }

    // ── P85: "more clients" and "Still:" ─────────────────────────────────────

    private static string StrMoreStill(string key, string english) => key switch
    {
        "L.Speech.Many" => "<{0}|{1}>",
        "L.Speech.More" => "<+{0}|{1}>",
        "L.Speech.Still" => "~{0}~",
        _ => english,
    };

    /// <summary>"More" only changes the sentence that counts: a sentence that names its clients is the same, and
    /// whatever is in a name is only ever an argument.</summary>
    [Fact]
    public void TheSentenceThatCounts_CanSayMoreClients_AndOnlyThatOne()
    {
        static string EventName(string key) => "event " + key;
        var three = new Utterance("attack", "critical", new[] { A, B, C }, Start);
        Assert.Equal("<3|event attack>", SpokenAlerts.Text(three, EventName, StrMoreStill));
        Assert.Equal("<+3|event attack>", SpokenAlerts.Text(three, EventName, StrMoreStill, more: true));
        Assert.True(SpokenAlerts.Counts(three, EventName));

        var one = new Utterance("attack", "critical", new[] { "Fixture {0}" }, Start);
        var two = new Utterance("attack", "critical", new[] { A, B }, Start);
        Assert.Equal("Fixture {0}, event attack", SpokenAlerts.Text(one, EventName, StrMoreStill, more: true));
        Assert.Equal(A + ", " + B + ", event attack", SpokenAlerts.Text(two, EventName, StrMoreStill, more: true));
        Assert.False(SpokenAlerts.Counts(one, EventName));
        Assert.False(SpokenAlerts.Counts(two, EventName));

        // Two clients whose names would make the sentence too long are counted, and so can be "more".
        var tooLong = new Utterance("attack", "critical", new[] { new string('n', 60), new string('m', 60) }, Start);
        Assert.True(SpokenAlerts.Counts(tooLong, _ => "a rule name of twenty"));
        Assert.Equal("<+2|a rule name of twenty>", SpokenAlerts.Text(tooLong, _ => "a rule name of twenty", StrMoreStill, more: true));
    }

    /// <summary>"Still:" goes before the sentence, whichever sentence it is, and takes it as an argument: a name with
    /// braces in it is no format.</summary>
    [Fact]
    public void TheLastWordOfAChain_HasStillBeforeItsSentence_WhateverTheSentenceIs()
    {
        static string EventName(string key) => "event " + key;
        Assert.Equal("~Fixture {0}, event attack~",
            SpokenAlerts.Text(new Utterance("attack", "critical", new[] { "Fixture {0}" }, Start) { Still = true }, EventName, StrMoreStill));
        Assert.Equal("~<3|event attack>~",
            SpokenAlerts.Text(new Utterance("attack", "critical", new[] { A, B, C }, Start) { Still = true }, EventName, StrMoreStill));
        Assert.Equal("~<+3|event attack>~",
            SpokenAlerts.Text(new Utterance("attack", "critical", new[] { A, B, C }, Start) { Still = true }, EventName, StrMoreStill, more: true));
        // The English, as the app says it when no language is loaded.
        Assert.Equal("Still: " + A + ", Under attack",
            SpokenAlerts.Text(new Utterance("attack", "critical", new[] { A }, Start) { Still = true }, _ => "Under attack", (_, e) => e));
        Assert.Equal("3 more clients: Under attack",
            SpokenAlerts.Text(new Utterance("attack", "critical", new[] { A, B, C }, Start), _ => "Under attack", (_, e) => e, more: true));
    }

    /// <summary>The sentence is "Still" when every alert in it insists (the last word of a chain). One that merged
    /// with an ordinary alert of the same event is an ordinary sentence: it tells of someone new.</summary>
    [Fact]
    public void ASentenceIsStill_WhenEveryAlertInItInsists()
    {
        static bool Still(Utterance? u) => u!.Still;
        var spoken = new SpokenAlerts();
        spoken.Raised(new AlertNotice(At(0), A, "attack", "critical", false), Every, 0, false, insist: true);
        Assert.True(Still(spoken.Next(At(5), out _)));
        spoken.Finished();

        var ordinary = new SpokenAlerts();
        ordinary.Raised(new AlertNotice(At(0), A, "attack", "critical", false), Every, 0, false);
        Assert.False(Still(ordinary.Next(At(5), out _)));

        var both = new SpokenAlerts();
        both.Raised(new AlertNotice(At(0), A, "attack", "critical", false), Every, 0, false, insist: true);
        both.Raised(new AlertNotice(At(1), B, "attack", "critical", false), Every, 0, false);
        Assert.False(Still(both.Next(At(5), out _)));

        var bothTheOtherWay = new SpokenAlerts();
        bothTheOtherWay.Raised(new AlertNotice(At(0), A, "attack", "critical", false), Every, 0, false);
        bothTheOtherWay.Raised(new AlertNotice(At(1), B, "attack", "critical", false), Every, 0, false, insist: true);
        Assert.False(Still(bothTheOtherWay.Next(At(5), out _)));

        var chains = new SpokenAlerts();
        chains.Raised(new AlertNotice(At(0), A, "attack", "critical", false), Every, 0, false, insist: true);
        chains.Raised(new AlertNotice(At(1), B, "attack", "critical", false), Every, 0, false, insist: true);
        var together = chains.Next(At(5), out _);
        Assert.True(Still(together));
        Assert.Equal(2, together!.Characters.Count);
    }

    /// <summary>The new sentence for several clients keeps its arguments in every language, and where the count
    /// sentence has the event first (a singular participle), so does this one.</summary>
    [Fact]
    public void TheMoreSentence_KeepsItsArguments_InEveryLanguage_AndTheEventComesFirstWhereItDoesInTheCountSentence()
    {
        foreach (var lang in new[] { "en", "zh", "ru", "de", "fr", "es", "ja", "ko", "it" })
        {
            var strings = TestStrings.Load(lang);
            var more = strings["L.Speech.More"];
            Assert.Contains("{0}", more);
            Assert.Contains("{1}", more);
            Assert.NotEqual(strings["L.Speech.Many"], more);
            Assert.Equal(strings["L.Speech.Many"].IndexOf("{1}", StringComparison.Ordinal) < strings["L.Speech.Many"].IndexOf("{0}", StringComparison.Ordinal),
                more.IndexOf("{1}", StringComparison.Ordinal) < more.IndexOf("{0}", StringComparison.Ordinal));
            var still = strings["L.Speech.Still"];
            Assert.Contains("{0}", still);
            Assert.DoesNotContain("{1}", still);
        }
    }
}
