using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using EveMultiPreview.Models;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #5: after a jump wave, the member of a group that did not make the jump is found: once, only when
/// most of them went, and never while an ordinary wave is still arriving.</summary>
public class StragglerWatchTests
{
    private const string A = "Fixture Alpha", B = "Fixture Bravo Two", C = "Fixture Charlie", D = "Fixture Delta";
    private static readonly string[] Pack = { A, B, C, D };
    private static readonly DateTime T0 = new(2026, 10, 11, 12, 0, 0, DateTimeKind.Utc);
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);
    private static DateTime At(double seconds) => T0.AddSeconds(seconds);

    private static IReadOnlyList<(string Name, IReadOnlyList<string> Members)> Groups(params (string Name, string[] Members)[] groups) =>
        groups.Select(g => (g.Name, (IReadOnlyList<string>)g.Members)).ToList();

    private static readonly IReadOnlyList<(string Name, IReadOnlyList<string> Members)> OnePack = Groups(("Pack", Pack));

    /// <summary>A watch that has seen each of them in Jita: what the log monitor says once at startup.</summary>
    private static StragglerWatch InJita(params string[] who)
    {
        var watch = new StragglerWatch();
        foreach (var name in who) watch.Moved(name, "Jita", At(-600));
        return watch;
    }

    private static void Jump(StragglerWatch watch, double at, string to, params string[] who)
    {
        foreach (var name in who) watch.Moved(name, to, At(at));
    }

    private static IReadOnlyList<Straggler> Look(StragglerWatch watch, double at,
        IReadOnlyList<(string Name, IReadOnlyList<string> Members)>? groups = null, IEnumerable<string>? running = null) =>
        watch.Check(At(at), groups ?? OnePack, running ?? Pack, _ => null, Wait);

    private static readonly string[] Route = { "Jita", "Perimeter", "Urlen", "Kusomonmon", "Suroken", "Haatomo", "Uminas" };

    /// <summary>A watch that has seen the others a system ahead of Delta: they are in Perimeter, Delta is in Jita.</summary>
    private static StragglerWatch OneJumpBehind()
    {
        var watch = new StragglerWatch();
        Jump(watch, -600, "Perimeter", A, B, C);
        watch.Moved(D, "Jita", At(-600));
        return watch;
    }

    /// <summary>Asks the watch every second from one second to another, as App does, and keeps who was told when.
    /// What happens in a second happens before that second's look.</summary>
    private static List<(int At, Straggler Who)> AskedEverySecond(StragglerWatch watch, int from, int to, Action<int> happens,
        TimeSpan? wait = null, IReadOnlyList<(string Name, IReadOnlyList<string> Members)>? groups = null, IEnumerable<string>? running = null)
    {
        var told = new List<(int At, Straggler Who)>();
        for (int t = from; t <= to; t++)
        {
            happens(t);
            foreach (var left in watch.Check(At(t), groups ?? OnePack, running ?? Pack, _ => null, wait ?? Wait)) told.Add((t, left));
        }
        return told;
    }

    [Fact]
    public void ThreeJump_OneStays_ItIsFlagged_OnceTheWaveHasBeenStillForTheWait()
    {
        var watch = InJita(Pack);
        watch.Moved(A, "Perimeter", At(0));
        watch.Moved(B, "Perimeter", At(2));
        watch.Moved(C, "Perimeter", At(3));
        for (int t = 3; t < 13; t++) Assert.Empty(Look(watch, t));          // not yet: the wave may still be going
        var left = Assert.Single(Look(watch, 13));
        Assert.Equal(new Straggler(D, "Pack", "Jita", "Perimeter", 3, 4), left);
        Assert.Equal("Jita → Perimeter 3/4", left.Text);
        Assert.Equal(left.Text, watch.WaveOf(D));
        Assert.Equal(left.Text, watch.WaveOf("FIXTURE delta"));
        Assert.Null(watch.WaveOf(A));
        Assert.Null(watch.WaveOf("Nobody"));
        for (int t = 14; t < 600; t += 7) Assert.Empty(Look(watch, t));     // and the same wave is never judged twice
    }

    /// <summary>Review Focus 5: an ordinary jump wave. Some clients arrive in the same second and the rest load one
    /// after another, seconds apart; the watch is asked every second, as App asks it. Nobody is flagged at any moment,
    /// however long the whole wave takes, and nobody afterwards. With three arriving together, the fourth is "the one
    /// that has not jumped" for some seconds in every row: the wait is all that keeps its alert from being raised.</summary>
    [Theory]
    [InlineData(4, 0)]      // all four in the same second
    [InlineData(3, 1)]      // three at once, the last one a second later
    [InlineData(3, 4)]
    [InlineData(3, 9)]      // … or nine: still inside the wait
    [InlineData(2, 3)]
    [InlineData(1, 1)]      // one after another
    [InlineData(1, 4)]
    [InlineData(1, 9)]
    [InlineData(1, 10)]     // as far apart as the wait itself
    [InlineData(1, 25)]     // a slow pack, each jump a wave of its own
    public void AnOrdinaryJumpWave_FlagsNobody(int together, int secondsApart)
    {
        var watch = InJita(Pack);
        var flagged = new List<Straggler>();
        int next = 0;
        for (int t = 0; t <= (secondsApart * Pack.Length) + 60; t++)
        {
            // The first ones arrive together at 0; each one after them, secondsApart behind the one before.
            while (next < Pack.Length && (next < together || t >= (next - together + 1) * secondsApart))
                watch.Moved(Pack[next++], "Perimeter", At(t));
            flagged.AddRange(Look(watch, t));
        }
        Assert.Equal(Pack.Length, next);
        Assert.Empty(flagged);
    }

    [Fact]
    public void AScoutAhead_HalfThePack_OrAPair_FlagsNobody()
    {
        var scout = InJita(Pack);
        scout.Moved(A, "Perimeter", At(0));
        Assert.Empty(Look(scout, 10));
        Assert.Empty(Look(scout, 30));

        var half = InJita(Pack);
        Jump(half, 0, "Perimeter", A, B);
        Assert.Empty(Look(half, 10));                   // two went, two stayed: who is to say which two are right

        var pair = InJita(A, B);
        pair.Moved(A, "Perimeter", At(0));
        Assert.Empty(pair.Check(At(10), Groups(("Two", new[] { A, B })), Pack, _ => null, Wait));
    }

    [Fact]
    public void TheOneThatTookAnotherGate_IsLeftBehindToo()
    {
        var watch = InJita(Pack);
        Jump(watch, 0, "Perimeter", A, B, C);
        watch.Moved(D, "New Caldari", At(2));
        var left = Assert.Single(Look(watch, 12));
        Assert.Equal(new Straggler(D, "Pack", "Jita", "Perimeter", 3, 4), left);
    }

    [Fact]
    public void TwoDestinationsWithTheSameNumber_SayNothing()
    {
        var watch = InJita(Pack);
        Jump(watch, 0, "Perimeter", A, B);
        Jump(watch, 1, "New Caldari", C, D);
        Assert.Empty(Look(watch, 11));
        Assert.Empty(Look(watch, 60));
    }

    [Fact]
    public void ToldOnce_UntilItMoves_OrThePackComesBackForIt()
    {
        const string E = "Fixture Echo", F = "Fixture Foxtrot", G = "Fixture Golf";
        var seven = new[] { A, B, C, D, E, F, G };
        var groups = Groups(("Seven", seven));
        var watch = InJita(seven);
        IReadOnlyList<Straggler> LookAt(double at) => watch.Check(At(at), groups, seven, _ => null, Wait);

        // Four jump, three stay.
        Jump(watch, 0, "Perimeter", A, B, C, D);
        Assert.Equal(new[] { E, F, G }, LookAt(10).Select(s => s.Character));
        // Two of the three catch up. The last one was told already, and has not moved: not again.
        Jump(watch, 30, "Perimeter", E, F);
        Assert.Empty(LookAt(40));
        Assert.NotNull(watch.WaveOf(G));

        // The pack comes back for it, and leaves again without it: that is news again.
        Jump(watch, 100, "Jita", A, B, C, D, E, F);
        Assert.Empty(LookAt(110));
        Assert.Null(watch.WaveOf(G));
        Jump(watch, 200, "Perimeter", A, B, C, D, E, F);
        var again = Assert.Single(LookAt(210));
        Assert.Equal((G, 6, 7), (again.Character, again.Arrived, again.Of));

        // It catches up at last, and is left behind at the next gate: a new stay, told again.
        watch.Moved(G, "Perimeter", At(300));
        Assert.Null(watch.WaveOf(G));
        Assert.Empty(LookAt(310));
        Jump(watch, 400, "Urlen", A, B, C, D, E, F);
        Assert.Equal(new Straggler(G, "Seven", "Perimeter", "Urlen", 6, 7), Assert.Single(LookAt(410)));
    }

    /// <summary>The log monitor reports each character's system once at startup, and never the same system twice.
    /// Neither is a jump.</summary>
    [Fact]
    public void WhereACharacterIsFirstSeen_IsNotAMove()
    {
        var watch = new StragglerWatch();
        Jump(watch, 0, "Perimeter", A, B, C);
        watch.Moved(D, "Jita", At(0));
        for (int t = 1; t < 60; t++) Assert.Empty(Look(watch, t));
        Jump(watch, 60, "Perimeter", A, B, C);          // told the same system again
        watch.Moved(D, "", At(60));                     // and a line with no system in it
        watch.Moved("", "Jita", At(60));
        for (int t = 61; t < 120; t++) Assert.Empty(Look(watch, t));
    }

    [Fact]
    public void OnlyMembersWithAClientAndAKnownSystem_Count()
    {
        // Delta's client is closed: three jump, and nobody is left behind.
        var closed = InJita(Pack);
        Jump(closed, 0, "Perimeter", A, B, C);
        Assert.Empty(Look(closed, 10, running: new[] { A, B, C }));

        // A member that has not been seen in any system yet is not counted either way.
        var unknown = InJita(A, B, C);
        Jump(unknown, 0, "Perimeter", A, B, C);
        Assert.Empty(Look(unknown, 10));

        // Somebody outside the group is nobody's straggler, and a member listed twice is one member.
        var outside = InJita(Pack);
        Jump(outside, 0, "Perimeter", A, B, C);
        Assert.Empty(Look(outside, 10, groups: Groups(("Three", new[] { A, B, C, "fixture alpha" }))));
        Assert.Empty(Look(outside, 11, groups: Groups()));
    }

    /// <summary>A character that logged in after MultiPreview started: the log monitor knows its system, but never
    /// reported a change. The watch learns it at the next look, and counts it from then on.</summary>
    [Fact]
    public void ACharacterThatLoggedInLater_IsLearnedFromTheLogMonitor()
    {
        var watch = InJita(A, B, C);
        Func<string, string?> monitor = who => who == D ? "Jita" : null;
        Assert.Empty(watch.Check(At(-5), OnePack, Pack, monitor, Wait));
        Jump(watch, 0, "Perimeter", A, B, C);
        Assert.Equal(D, Assert.Single(watch.Check(At(10), OnePack, Pack, monitor, Wait)).Character);
    }

    [Fact]
    public void ACharacterInTwoGroups_IsToldOnce_ByTheFirst()
    {
        var watch = InJita(Pack);
        Jump(watch, 0, "Perimeter", A, B, C);
        var left = Assert.Single(Look(watch, 10, groups: Groups(("Pack", Pack), ("Everyone", Pack))));
        Assert.Equal("Pack", left.Group);
    }

    /// <summary>The event was off, or the PC slept: the first look comes long after the wave. That is no news, then
    /// or later.</summary>
    [Fact]
    public void AWaveFirstLookedAtTooLate_IsNoNews()
    {
        var late = InJita(Pack);
        Jump(late, 0, "Perimeter", A, B, C);
        Assert.Empty(Look(late, Wait.TotalSeconds + StragglerWatch.TooLate.TotalSeconds + 1));
        Assert.Empty(Look(late, 600));

        var inTime = InJita(Pack);
        Jump(inTime, 0, "Perimeter", A, B, C);
        Assert.Single(Look(inTime, Wait.TotalSeconds + StragglerWatch.TooLate.TotalSeconds));
    }

    [Fact]
    public void ALongerWait_GivesASlowClientMoreTime()
    {
        var watch = InJita(Pack);
        Jump(watch, 0, "Perimeter", A, B, C);
        var patient = TimeSpan.FromSeconds(60);
        for (int t = 1; t < 45; t++) Assert.Empty(watch.Check(At(t), OnePack, Pack, _ => null, patient));
        watch.Moved(D, "Perimeter", At(45));            // loaded at last, inside the wait
        for (int t = 45; t < 200; t++) Assert.Empty(watch.Check(At(t), OnePack, Pack, _ => null, patient));
    }

    /// <summary>With a long wait, a pack on the move makes its next jump before the wait after the last one is over.
    /// Each system it left is judged on its own, by the jumps out of it: the member that never left the first system
    /// and the one that missed the second gate are both found, each the wait after the others left it.</summary>
    [Fact]
    public void APackThatKeepsJumping_IsJudgedSystemBySystem()
    {
        const string E = "Fixture Echo";
        var five = new[] { A, B, C, D, E };
        var groups = Groups(("Five", five));
        var watch = InJita(five);
        var patient = TimeSpan.FromSeconds(45);
        var flagged = new List<(int At, Straggler Who)>();
        void LookEverySecond(int first, int lastSecond)
        {
            for (int t = first; t <= lastSecond; t++)
                foreach (var left in watch.Check(At(t), groups, five, _ => null, patient)) flagged.Add((t, left));
        }

        Jump(watch, 0, "Perimeter", A, B, C, D);        // Echo misses the first gate
        LookEverySecond(0, 29);
        Jump(watch, 30, "Urlen", A, B, C);              // Delta misses the second one, 30 seconds later: inside the wait
        LookEverySecond(30, 59);
        Jump(watch, 60, "Kusomonmon", A, B, C);
        LookEverySecond(60, 200);

        Assert.Equal(new[]
        {
            (45, new Straggler(E, "Five", "Jita", "Perimeter", 4, 5)),
            (75, new Straggler(D, "Five", "Perimeter", "Urlen", 3, 4)),
        }, flagged);
    }

    // ── who counts as arrived, and who as left behind ────────────────────────

    /// <summary>With a long wait (the help advises one for clients that load slowly) three members look through a
    /// gate and are back before the wave is judged. All four are in Jita then: nobody was left behind. A jumper that
    /// is back where the wave started has not arrived anywhere.</summary>
    [Fact]
    public void AJumperThatIsBackWhenTheWaveIsJudged_HasNotArrived()
    {
        var patient = TimeSpan.FromSeconds(60);
        IReadOnlyList<Straggler> Told(int back)
        {
            var watch = InJita(Pack);
            var told = new List<Straggler>();
            for (int t = 0; t <= 300; t++)
            {
                if (t == 0) Jump(watch, t, "Perimeter", A, B, C);
                if (t == 38) Jump(watch, t, "Jita", new[] { A, B, C }.Take(back).ToArray());      // back within 40 seconds
                told.AddRange(watch.Check(At(t), OnePack, Pack, _ => null, patient));
            }
            return told;
        }

        Assert.Empty(Told(back: 3));                    // the whole pack is back: all four are in Jita
        // Two came back and one stayed out: nobody was left in Jita, and the one still out is the one left behind now.
        Assert.Equal(new[] { new Straggler(C, "Pack", "Perimeter", "Jita", 2, 3) }, Told(back: 2));
        // Two are still out, and one never left Jita: it is told, and the numbers are those that are away.
        Assert.Equal(new[] { new Straggler(D, "Pack", "Jita", "Perimeter", 2, 3) }, Told(back: 1));
        Assert.Equal(new[] { new Straggler(D, "Pack", "Jita", "Perimeter", 3, 4) }, Told(back: 0));
    }

    /// <summary>A member that is one jump behind the others and follows them through every gate, a few seconds after
    /// them: when the others' wave is judged it sits in the system they left, but it came there after they had gone.
    /// It was never left behind in it. It keeps moving, less than a minute in each system, and comes through the last
    /// gate to where the others stopped: the rule for one that stays after following (below) says nothing either.</summary>
    [Theory]
    [InlineData(20)]
    [InlineData(30)]
    [InlineData(59)]        // just under the minute a follower may stay
    public void AMemberOneJumpBehind_ThatFollowsThroughEveryGate_IsNotLeftBehind(int secondsASystem)
    {
        var watch = OneJumpBehind();
        Assert.Empty(AskedEverySecond(watch, 0, 900, t =>
        {
            for (int gate = 1; gate <= 5; gate++)
            {
                if (t == gate * secondsASystem) Jump(watch, t, Route[gate + 1], A, B, C);
                if (t == (gate * secondsASystem) + 3) watch.Moved(D, Route[gate], At(t));       // the same key round, three seconds later
            }
            if (t == (6 * secondsASystem) + 3) watch.Moved(D, Route[6], At(t));                 // the others stopped there
        }));
    }

    /// <summary>A character that turns up in the system after the others left it was never there with them: it
    /// logged in, or the log monitor read its system only now.</summary>
    [Fact]
    public void ACharacterThatAppearsAfterTheOthersLeft_WasNotLeftBehind()
    {
        // Its own log says so, five seconds after the wave.
        var seen = InJita(A, B, C);
        Jump(seen, 0, "Perimeter", A, B, C);
        seen.Moved(D, "Jita", At(5));
        for (int t = 5; t < 120; t++) Assert.Empty(Look(seen, t));

        // The log monitor knows where it is, and the watch learns that at a look after the wave.
        var learned = InJita(A, B, C);
        Func<string, string?> monitor = who => who == D ? "Jita" : null;
        Jump(learned, 0, "Perimeter", A, B, C);
        for (int t = 5; t < 120; t++) Assert.Empty(learned.Check(At(t), OnePack, Pack, monitor, Wait));

        // In the same instant as the last jump is not before it.
        var together = InJita(A, B, C);
        Jump(together, 0, "Perimeter", A, B, C);
        together.Moved(D, "Jita", At(0));
        for (int t = 1; t < 120; t++) Assert.Empty(Look(together, t));

        // It came by a gate after they had gone, and they did not come back: that wave did not leave it behind, then or
        // when it is judged. What it is told for staying on there is another rule's (below), a minute after it came.
        var arrived = InJita(A, B, C);
        arrived.Moved(D, "New Caldari", At(-600));
        Jump(arrived, 0, "Perimeter", A, B, C);
        arrived.Moved(D, "Jita", At(4));
        for (int t = 4; t < 4 + StragglerWatch.LateStay.TotalSeconds; t++) Assert.Empty(Look(arrived, t));
        Assert.Equal(new Straggler(D, "Pack", "Jita", "Perimeter", 3, 4),
            Assert.Single(Look(arrived, 4 + StragglerWatch.LateStay.TotalSeconds)));
    }

    /// <summary>The pack came back for the one it left, and nobody looked for a while (the event was off, or the PC
    /// slept). That wave is too old to tell anybody about, but it did end what the one waiting had been told: when
    /// the pack leaves without it again, that is news again.</summary>
    [Theory]
    [InlineData(true)]      // a look finds the pack's return too late, long before the pack leaves again
    [InlineData(false)]     // the first look after the return is the one that judges the next wave
    public void AReturnNobodyLookedAtInTime_StillEndsWhatTheOneWaitingWasTold(bool lookInBetween)
    {
        var watch = InJita(Pack);
        Jump(watch, 0, "Perimeter", A, B, C);
        Assert.Equal(D, Assert.Single(Look(watch, 10)).Character);
        Jump(watch, 20, "Jita", A, B, C);
        if (lookInBetween)
        {
            Assert.Empty(Look(watch, 20 + Wait.TotalSeconds + StragglerWatch.TooLate.TotalSeconds + 1));
            Assert.Null(watch.WaveOf(D));
        }
        Jump(watch, 100, "Perimeter", A, B, C);
        Assert.Equal(new Straggler(D, "Pack", "Jita", "Perimeter", 3, 4), Assert.Single(Look(watch, 110)));
    }

    /// <summary>The waves a look finds are judged in the order they happened, whoever stands first in the group: the
    /// return that ends what the one waiting was told comes before the wave that leaves it behind again. The order is
    /// that of each wave's last jump: a system somebody left long before the wave out of it is not judged early for that.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]      // the first member looks through the gate before the others return: the oldest open jump is out of Jita
    public void TheWavesOfOneLook_AreJudgedInTheOrderTheyHappened(bool theFirstScoutsOut)
    {
        const string E = "Fixture Echo";
        var five = new[] { A, B, C, D, E };
        var groups = Groups(("Five", five));
        var watch = InJita(five);
        IReadOnlyList<Straggler> LookAt(double at) => watch.Check(At(at), groups, five, _ => null, Wait);

        Jump(watch, 0, "Perimeter", B, C, E);               // Alpha and Delta stay
        Assert.Equal(new[] { A, D }, LookAt(10).Select(s => s.Character));
        if (theFirstScoutsOut) watch.Moved(A, "Perimeter", At(15));
        Jump(watch, 20, "Jita", B, C, E);                   // they come back, and nobody looks
        if (theFirstScoutsOut) watch.Moved(A, "Jita", At(25));
        Jump(watch, 100, "Perimeter", A, B, C, E);          // they leave again, Alpha with them
        Assert.Equal(new Straggler(D, "Five", "Jita", "Perimeter", 4, 5), Assert.Single(LookAt(110)));
    }

    /// <summary>A wave can be judged a second time: what was judged long ago is let go, and a group that was renamed
    /// or moved in the list is judged afresh. An arrival from before what somebody was told ends none of it, and
    /// nobody is told twice.</summary>
    [Fact]
    public void AWaveJudgedASecondTime_EndsNothingThatWasToldSince_AndTellsNobodyTwice()
    {
        var watch = new StragglerWatch();
        watch.Moved(D, "Jita", At(-600));
        Jump(watch, -600, "Amarr", A, B, C);
        Jump(watch, 0, "Jita", A, B, C);                    // they arrive where Delta is
        Assert.Empty(Look(watch, 10));
        Jump(watch, 100, "Perimeter", A, B, C);             // and leave without it
        var left = Assert.Single(Look(watch, 110));
        Assert.Equal(left.Text, watch.WaveOf(D));

        // Under a new name both waves are judged again: the old arrival, and the wave Delta was told about.
        var renamed = Groups(("Pack, renamed", Pack));
        for (int t = 111; t < 200; t++) Assert.Empty(Look(watch, t, groups: renamed));
        Assert.Equal(left.Text, watch.WaveOf(D));

        // An arrival in the same instant as the wave is not after it either.
        const string E = "Fixture Echo";
        var five = new[] { A, B, C, D, E };
        var instant = InJita(Pack);
        instant.Moved(E, "Amarr", At(-600));
        Jump(instant, 0, "Perimeter", A, B, C);
        instant.Moved(E, "Jita", At(0));
        var told = Assert.Single(instant.Check(At(10), Groups(("Five", five)), five, _ => null, Wait));
        Assert.Equal(told.Text, instant.WaveOf(D));
    }

    /// <summary>What a member was told can be over while the wave it was told about is still young: one of the
    /// others came back for it. A group that is judged afresh then (renamed, or moved in the list) does not tell it
    /// that wave a second time, and the one that came back is not told either.</summary>
    [Fact]
    public void AWaveJudgedASecondTime_AfterWhatWasToldIsOver_TellsNobodyAgain()
    {
        const string E = "Fixture Echo";
        var five = new[] { A, B, C, D, E };
        var watch = InJita(five);
        IReadOnlyList<Straggler> LookAt(double at, string name) => watch.Check(At(at), Groups((name, five)), five, _ => null, Wait);

        Jump(watch, 0, "Perimeter", A, B, C, E);
        for (int t = 0; t < 10; t++) Assert.Empty(LookAt(t, "1: Five"));
        Assert.Equal(new Straggler(D, "1: Five", "Jita", "Perimeter", 4, 5), Assert.Single(LookAt(10, "1: Five")));
        for (int t = 11; t <= 25; t++)
        {
            if (t == 15) watch.Moved(E, "Jita", At(t));             // one comes back for it
            Assert.Empty(LookAt(t, "1: Five"));
        }
        Assert.Null(watch.WaveOf(D));                               // what it was told is over
        for (int t = 26; t < 300; t++) Assert.Empty(LookAt(t, "2: Five"));     // the group is moved in the list
    }

    /// <summary>What a member was told is over when another member arrives where it waits, whichever way most of
    /// that wave went: the two that come back for it end it, although the other three went on. So when those two
    /// leave without it again, that is news again.</summary>
    [Fact]
    public void AnArrivalWhereItWaits_EndsWhatItWasTold_AlsoWhenMostOfThatWaveWentElsewhere()
    {
        const string E = "Fixture Echo", F = "Fixture Foxtrot";
        var six = new[] { A, B, C, D, E, F };
        var watch = InJita(six);
        var told = AskedEverySecond(watch, 0, 150, t =>
        {
            if (t == 0) Jump(watch, t, "Perimeter", A, B, C, E, F);
            if (t == 50) Jump(watch, t, "Urlen", A, B, C);              // most go on
            if (t == 50) Jump(watch, t, "Jita", E, F);                  // two go back to where Delta waits
            if (t == 60) Assert.NotNull(watch.WaveOf(D));               // until the look that judges their wave
            if (t == 61) Assert.Null(watch.WaveOf(D));
            if (t == 100) Jump(watch, t, "Perimeter", E, F);            // and they leave without it again
        }, groups: Groups(("Six", six)), running: six);
        Assert.Equal(new[]
        {
            (10, new Straggler(D, "Six", "Jita", "Perimeter", 5, 6)),
            (60, new Straggler(E, "Six", "Perimeter", "Urlen", 3, 5)),      // the two took another gate than most
            (60, new Straggler(F, "Six", "Perimeter", "Urlen", 3, 5)),
            (110, new Straggler(D, "Six", "Jita", "Perimeter", 2, 3)),
        }, told);
    }

    private sealed class Spied<T> : IReadOnlyList<T>
    {
        private readonly IReadOnlyList<T> _items;
        private readonly Action _read;
        public Spied(IReadOnlyList<T> items, Action read) { _items = items; _read = read; }
        public int Count { get { _read(); return _items.Count; } }
        public T this[int index] { get { _read(); return _items[index]; } }
        public IEnumerator<T> GetEnumerator()
        {
            foreach (var item in _items)
            {
                _read();
                yield return item;
            }
        }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>Check is handed lists of the caller's: the characters that have a client are read from the
    /// thumbnails as they are asked for. None of it is read while the watch holds its lock, where the log monitor's
    /// thread waits in Moved. The lock is found by its field's name; no thread is started.</summary>
    [Fact]
    public void NothingOfTheCallers_IsReadUnderTheLock()
    {
        var watch = InJita(Pack);
        Jump(watch, 0, "Perimeter", A, B, C);
        var field = typeof(StragglerWatch).GetField("_gate", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(field);
        var gate = field!.GetValue(watch)!;
        int reads = 0, underLock = 0;
        void Read()
        {
            reads++;
            if (Monitor.IsEntered(gate)) underLock++;
        }
        var running = new Spied<string>(Pack, Read);
        var groups = new Spied<(string Name, IReadOnlyList<string> Members)>(
            new[] { ("Pack", (IReadOnlyList<string>)new Spied<string>(Pack, Read)) }, Read);

        Assert.Equal(D, Assert.Single(watch.Check(At(10), groups, running, _ => null, Wait)).Character);
        Assert.True(reads >= Pack.Length * 2, "both lists were read");
        Assert.Equal(0, underLock);
    }

    /// <summary>With the longest wait a pack goes through many gates before the first one is judged. A character's
    /// jumps are kept up to a number: as many gates as that are all judged, the first one too. One gate more, and the
    /// oldest jump is the one let go: the last gate is still judged.</summary>
    [Theory]
    [InlineData(9, true)]                               // nine gates inside the longest wait
    [InlineData(StragglerWatch.MaxJumps, true)]
    [InlineData(StragglerWatch.MaxJumps + 1, false)]
    public void APacksJumpsAreKept_UpToANumber_AndThenTheOldestIsLetGo(int gates, bool theFirstGateIsJudged)
    {
        const string E = "Fixture Echo";
        var five = new[] { A, B, C, D, E };
        var groups = Groups(("Five", five));
        var longest = StragglerWatch.Wait(StragglerWatch.MaxWaitSeconds);
        string SystemName(int n) => "J" + (100001 + n);         // wormhole systems, as the game names them
        var watch = new StragglerWatch();
        foreach (var name in five) watch.Moved(name, SystemName(0), At(-600));

        // Delta never leaves the first system. Echo goes along through every gate but the last. A gate every 10 seconds.
        int lastGate = (gates - 1) * 10;
        var told = new List<(int At, Straggler Who)>();
        for (int t = 0; t <= lastGate + StragglerWatch.MaxWaitSeconds + 60; t++)
        {
            if (t % 10 == 0 && t <= lastGate)
            {
                int gate = (t / 10) + 1;
                Jump(watch, t, SystemName(gate), A, B, C);
                if (gate < gates) watch.Moved(E, SystemName(gate), At(t));
            }
            foreach (var left in watch.Check(At(t), groups, five, _ => null, longest)) told.Add((t, left));
        }

        var expected = new List<(int At, Straggler Who)>();
        if (theFirstGateIsJudged)
            expected.Add((StragglerWatch.MaxWaitSeconds, new Straggler(D, "Five", SystemName(0), SystemName(1), 4, 5)));
        expected.Add((lastGate + StragglerWatch.MaxWaitSeconds, new Straggler(E, "Five", SystemName(gates - 1), SystemName(gates), 3, 4)));
        Assert.Equal(expected, told);
    }

    [Fact]
    public void AskedAboutNobody_TheAnswerIsNothing()
    {
        var watch = InJita(Pack);
        Jump(watch, 0, "Perimeter", A, B, C);
        Assert.Single(Look(watch, 10));
        Assert.Null(watch.WaveOf(null!));
        Assert.Null(watch.WaveOf(""));
        Assert.NotNull(watch.WaveOf(D));
    }

    /// <summary>A wave is judged once. What its straggler was told is over when another member arrives where it
    /// waits; the wave it was told about is not news a second time for that. The one that arrived came into that
    /// system after the others had left it: it is told for staying on there, a minute after it came.</summary>
    [Fact]
    public void AWaveIsJudgedOnce_AlsoWhenWhatItsStragglerWasToldIsOver()
    {
        const string E = "Fixture Echo";
        var five = new[] { A, B, C, D, E };
        var groups = Groups(("Five", five));
        var watch = InJita(A, B, C, D);
        watch.Moved(E, "Amarr", At(-600));
        var told = new List<(int At, string Who)>();
        for (int t = 0; t <= 120; t++)
        {
            if (t == 0) Jump(watch, t, "Perimeter", A, B, C);
            if (t == 12) watch.Moved(E, "Jita", At(t));             // another member arrives where Delta waits
            foreach (var left in watch.Check(At(t), groups, five, _ => null, Wait)) told.Add((t, left.Character));
            if (t == 12) Assert.NotNull(watch.WaveOf(D));
        }
        Assert.Equal(new[] { (10, D), (72, E) }, told);
        Assert.Null(watch.WaveOf(D));
    }

    /// <summary>The log monitor can say a character's system again (after the log folder changed, every system is
    /// sent again). That is no move: the one left behind is found at the same moment as without it, and what it was
    /// told stays.</summary>
    [Fact]
    public void ToldTheSameSystemAgain_NothingChangesForAnybody()
    {
        var watch = InJita(Pack);
        var told = new List<(int At, string Who)>();
        for (int t = 0; t <= 60; t++)
        {
            if (t == 0) Jump(watch, t, "Perimeter", A, B, C);
            if (t == 5 || t == 30)
            {
                Jump(watch, t, "Perimeter", A, B, C);
                watch.Moved(D, "JITA", At(t));                      // in another case, too
            }
            foreach (var left in Look(watch, t)) told.Add((t, left.Character));
            if (t == 30) Assert.Equal("Jita → Perimeter 3/4", watch.WaveOf(D));
        }
        Assert.Equal(new[] { (10, D) }, told);
    }

    /// <summary>The wave out of a system is its newest jump and each one before it that is less than the wait from
    /// the one after. A jump longer ago is not part of it, also when nobody looked in between (the event was switched
    /// on later): it is neither one of those that went, nor does it make its character one that took another gate.</summary>
    [Fact]
    public void AJumpLongBeforeTheOthers_IsNotPartOfTheirWave()
    {
        var scout = InJita(Pack);
        scout.Moved(A, "New Caldari", At(0));               // through another gate, long before
        Jump(scout, 100, "Perimeter", B, C);
        Assert.Equal(new Straggler(D, "Pack", "Jita", "Perimeter", 2, 3), Assert.Single(Look(scout, 111)));

        // As far before the others as the wait itself is not "less than the wait": a wave of its own.
        var ahead = InJita(Pack);
        ahead.Moved(A, "Perimeter", At(100 - Wait.TotalSeconds));
        Jump(ahead, 100, "Perimeter", B, C);
        Assert.Equal(new Straggler(D, "Pack", "Jita", "Perimeter", 2, 3), Assert.Single(Look(ahead, 111)));

        // One second closer, and it is one of them.
        var close = InJita(Pack);
        close.Moved(A, "Perimeter", At(101 - Wait.TotalSeconds));
        Jump(close, 100, "Perimeter", B, C);
        Assert.Equal(new Straggler(D, "Pack", "Jita", "Perimeter", 3, 4), Assert.Single(Look(close, 111)));
    }

    [Fact]
    public void AMemberListedTwice_IsOneMember()
    {
        var watch = InJita(Pack);
        Jump(watch, 0, "Perimeter", A, B, C);
        var twice = Groups(("Pack", new[] { A, B, C, D, "fixture delta", "FIXTURE ALPHA" }));
        var left = Assert.Single(Look(watch, 10, groups: twice));
        Assert.Equal((D, 3, 4), (left.Character, left.Arrived, left.Of));

        // Counted twice, the one that stayed would weigh as much as the two that went.
        var three = InJita(A, B, C);
        Jump(three, 0, "Perimeter", A, B);
        Assert.Equal(C, Assert.Single(Look(three, 10, groups: Groups(("Three", new[] { A, B, C, "fixture charlie" })))).Character);
    }

    /// <summary>A hand-edited settings file can hold an empty member or none at all, and a client without a name is
    /// no character. Neither stops the look, and neither counts.</summary>
    [Fact]
    public void AnEmptyOrMissingName_IsNobody()
    {
        var watch = InJita(Pack);
        Jump(watch, 0, "Perimeter", A, B, C);
        var holed = Groups(("Pack", new[] { A, "", B, null!, C, D }));
        var left = Assert.Single(Look(watch, 10, groups: holed, running: new[] { A, null!, B, "", C, D }));
        Assert.Equal((D, 3, 4), (left.Character, left.Arrived, left.Of));
    }

    /// <summary>Names of systems and of characters are the same whatever their case: in what the log monitor says,
    /// in the list of running clients and in a group's member list.</summary>
    [Fact]
    public void SystemsAndCharacters_AreTheSameWhateverTheirCase()
    {
        var watch = InJita(A, B, C);
        watch.Moved(D, "JITA", At(-600));
        watch.Moved(A, "Perimeter", At(0));
        watch.Moved(B, "PERIMETER", At(0));
        watch.Moved(C, "perimeter", At(0));
        var left = Assert.Single(Look(watch, 10, running: new[] { "FIXTURE ALPHA", B, C, "fixture DELTA" }));
        Assert.Equal((3, 4), (left.Arrived, left.Of));
        Assert.Equal(D, left.Character, ignoreCase: true);
        Assert.Equal(left.Text, watch.WaveOf(D));

        // One that follows late came into the system the others left, however its own log writes that name: it is
        // told with the name as the wave has it.
        var late = OneJumpBehind();
        Assert.Equal(new[] { (80, new Straggler(D, "Pack", "Perimeter", "Urlen", 3, 4)) }, AskedEverySecond(late, 0, 600, t =>
        {
            if (t == 15) Jump(late, t, "Urlen", A, B, C);
            if (t == 20) late.Moved(D, "PERIMETER", At(t));
        }));
    }

    /// <summary>A group's member list is typed by the player; the name of a client is the game's. The one left
    /// behind is named as its client has it: that is the name the thumbnails, the log monitor and the history know.
    /// A member that logged in later is asked for by that name too.</summary>
    [Fact]
    public void TheOneLeftBehind_IsNamedAsItsClientHasIt()
    {
        var typed = Groups(("Pack", new[] { A, B, C, "fixture delta" }));
        var watch = InJita(Pack);
        Jump(watch, 0, "Perimeter", A, B, C);
        var left = Assert.Single(Look(watch, 10, groups: typed));
        Assert.Equal("Fixture Delta", left.Character);
        Assert.Equal(left.Text, watch.WaveOf("Fixture Delta"));

        var later = InJita(A, B, C);
        var asked = new List<string>();
        Func<string, string?> monitor = who =>
        {
            asked.Add(who);
            return who == "Fixture Delta" ? "Jita" : null;          // the log monitor knows the game's spelling only
        };
        Assert.Empty(later.Check(At(-5), typed, Pack, monitor, Wait));
        Jump(later, 0, "Perimeter", A, B, C);
        Assert.Equal("Fixture Delta", Assert.Single(later.Check(At(10), typed, Pack, monitor, Wait)).Character);
        Assert.Equal(new[] { "Fixture Delta" }, asked);
    }

    /// <summary>What was judged is remembered per group and system, so that no jump is judged twice. That list is not
    /// kept for ever: once it is long, what is older than an hour is let go. The list is found by its field's name.</summary>
    [Fact]
    public void WhatWasJudgedLongAgo_IsLetGo_OnceThereIsALotOfIt()
    {
        static int Judged(StragglerWatch watch)
        {
            var field = typeof(StragglerWatch).GetField("_judged", BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.NotNull(field);
            return ((System.Collections.ICollection)field!.GetValue(watch)!).Count;
        }

        var many = Groups(Enumerable.Range(1, 300).Select(n => ($"Group {n}", Pack)).ToArray());
        var watch = InJita(Pack);
        Jump(watch, 0, "Perimeter", A, B, C);
        Assert.Single(watch.Check(At(10), many, Pack, _ => null, Wait));        // told once, by the first group
        Assert.Equal(300, Judged(watch));
        Assert.Empty(watch.Check(At(3500), many, Pack, _ => null, Wait));       // not an hour old yet
        Assert.Equal(300, Judged(watch));
        Assert.Empty(watch.Check(At(3700), many, Pack, _ => null, Wait));
        Assert.Equal(0, Judged(watch));
        Assert.Empty(watch.Check(At(3701), many, Pack, _ => null, Wait));       // and letting go is no news

        // A short list is kept however old it is.
        var few = InJita(Pack);
        Jump(few, 0, "Perimeter", A, B, C);
        Assert.Single(Look(few, 10));
        Assert.Empty(Look(few, 7200));
        Assert.Equal(1, Judged(few));
    }

    // ── stayed after following ───────────────────────────────────────────────

    /// <summary>A member a jump behind follows late: the others have left the system it comes into. No wave left it
    /// behind there, so the rule above says nothing, however long it sits. If it stays put for the longer of the
    /// wait and a minute while the others are away, it is told: once, with the line of the wave it came after.</summary>
    [Theory]
    [InlineData(10, 80)]        // a minute after it arrived
    [InlineData(60, 80)]
    [InlineData(61, 81)]        // the wait, where that is the longer one
    [InlineData(300, 320)]
    public void AMemberThatFollowsLate_AndThenStaysPut_IsToldOnce(int waitSeconds, int toldAt)
    {
        Assert.Equal(TimeSpan.FromSeconds(60), StragglerWatch.LateStay);
        var watch = OneJumpBehind();
        var told = AskedEverySecond(watch, 0, 3600, t =>
        {
            if (t == 15) Jump(watch, t, "Urlen", A, B, C);              // the others go on
            if (t == 20) watch.Moved(D, "Perimeter", At(t));            // Delta comes in five seconds after they left
            if (t == 45) Jump(watch, t, "Kusomonmon", A, B, C);
        }, TimeSpan.FromSeconds(waitSeconds));
        Assert.Equal(new[] { (toldAt, new Straggler(D, "Pack", "Perimeter", "Urlen", 3, 4)) }, told);
        Assert.Equal("Perimeter → Urlen 3/4", watch.WaveOf(D));
    }

    /// <summary>The story this rule was made for. The wait is 60 because one client loads slowly; that client jumps
    /// 20 seconds after the others, who are through the next gate by then, and is caught there. With the wait at 10
    /// it is told twice: by the first rule in the system where it missed the jump, and by this one where it got stuck.</summary>
    [Fact]
    public void TheClientThatFallsAGateBehind_AndIsCaughtThere_IsTold()
    {
        List<(int At, Straggler Who)> Told(int waitSeconds)
        {
            var watch = InJita(Pack);
            return AskedEverySecond(watch, 0, 3600, t =>
            {
                if (t == 0) Jump(watch, t, "Perimeter", A, B, C);
                if (t == 15) Jump(watch, t, "Urlen", A, B, C);
                if (t == 20) watch.Moved(D, "Perimeter", At(t));
                if (t == 45) Jump(watch, t, "Kusomonmon", A, B, C);
            }, TimeSpan.FromSeconds(waitSeconds));
        }

        var stuck = (80, new Straggler(D, "Pack", "Perimeter", "Urlen", 3, 4));
        Assert.Equal(new[] { stuck }, Told(60));
        Assert.Equal(new[] { (10, new Straggler(D, "Pack", "Jita", "Perimeter", 3, 4)), stuck }, Told(10));
    }

    /// <summary>A follower that stops is told a minute after it came into the system it stopped in: whether the
    /// others go on from there, or stop a system ahead of it for good.</summary>
    [Theory]
    [InlineData(3)]     // it does not take the fourth gate, and the others go on
    [InlineData(5)]     // it follows through all five, and stays a jump behind where the others stopped
    public void AFollowerThatStops_IsToldAMinuteAfterItCameThere(int gatesFollowed)
    {
        var watch = OneJumpBehind();
        var told = AskedEverySecond(watch, 0, 3600, t =>
        {
            for (int gate = 1; gate <= 5; gate++)
            {
                if (t == gate * 30) Jump(watch, t, Route[gate + 1], A, B, C);
                if (gate <= gatesFollowed && t == (gate * 30) + 3) watch.Moved(D, Route[gate], At(t));
            }
        });
        int came = (gatesFollowed * 30) + 3;
        Assert.Equal(new[] { (came + 60, new Straggler(D, "Pack", Route[gatesFollowed], Route[gatesFollowed + 1], 3, 4)) }, told);
    }

    /// <summary>The ruled cost: a slow ship that trails the others and needs more than a minute for each system is
    /// told once in each of them, as long as it comes into it within five minutes of the others leaving it. Every
    /// system is a new stay. It falls 70 seconds further behind with each gate: into the fourth system it comes 310
    /// seconds after them, and nothing is said there; nor where it catches up.</summary>
    [Fact]
    public void ASlowFollower_IsToldOnceInEachSystemItStaysAMinuteIn_UntilItIsFiveMinutesBehind()
    {
        var watch = OneJumpBehind();
        var told = AskedEverySecond(watch, 0, 1200, t =>
        {
            for (int gate = 1; gate <= 4; gate++)
            {
                if (t == (gate - 1) * 20) Jump(watch, t, Route[gate + 1], A, B, C);         // the others: a gate every 20 seconds
                if (t == 100 + ((gate - 1) * 90)) watch.Moved(D, Route[gate], At(t));       // Delta: 90 seconds a system
            }
            if (t == 460) watch.Moved(D, Route[5], At(t));                                  // and it catches up at last
        });
        Assert.Equal(new[] { 160, 250, 340 }, told.Select(x => x.At));
        Assert.Equal(Enumerable.Range(1, 3).Select(gate => new Straggler(D, "Pack", Route[gate], Route[gate + 1], 3, 4)), told.Select(x => x.Who));
        Assert.Null(watch.WaveOf(D));
    }

    /// <summary>A follower is one that came within five minutes of the wave it follows. One that comes into a system
    /// the others left longer ago is on a trip of its own, and staying there is no news.</summary>
    [Theory]
    [InlineData(60, true)]
    [InlineData(240, true)]
    [InlineData(300, true)]         // five minutes after them is still following
    [InlineData(301, false)]
    [InlineData(360, false)]
    [InlineData(1800, false)]
    [InlineData(7200, false)]       // two hours
    public void OnlyOneThatCameWithinFiveMinutesOfTheOthersLeaving_IsAFollower(int secondsAfter, bool isTold)
    {
        Assert.Equal(TimeSpan.FromMinutes(5), StragglerWatch.LateAfter);
        var watch = new StragglerWatch();
        Jump(watch, -600, "Perimeter", A, B, C);
        watch.Moved(D, "Amarr", At(-600));
        var told = AskedEverySecond(watch, 0, secondsAfter + 3600, t =>
        {
            if (t == 0) Jump(watch, t, "Urlen", A, B, C);
            if (t == secondsAfter) watch.Moved(D, "Perimeter", At(t));
        });
        var expected = isTold
            ? new[] { (secondsAfter + (int)StragglerWatch.LateStay.TotalSeconds, new Straggler(D, "Pack", "Perimeter", "Urlen", 3, 4)) }
            : Array.Empty<(int, Straggler)>();
        Assert.Equal(expected, told);
    }

    /// <summary>The story the five minutes are for: a hauler of the group takes the route the others took two hours
    /// before, a minute and a half in each system, and reaches them. It is not told in any system on the way.</summary>
    [Fact]
    public void AHaulerOnTheRouteTheOthersTookTwoHoursBefore_IsNotTold()
    {
        var watch = InJita(A, B, C);
        watch.Moved(D, "Amarr", At(-600));
        Assert.Empty(AskedEverySecond(watch, 0, 8000, t =>
        {
            for (int gate = 0; gate <= 5; gate++)
                if (t == gate * 60) Jump(watch, t, Route[gate + 1], A, B, C);
            for (int gate = 0; gate <= 6; gate++)
                if (t == 7200 + (gate * 90)) watch.Moved(D, Route[gate], At(t));
        }));
    }

    /// <summary>A character that logs in where the others have been is no follower: it did not come there by a jump.
    /// However long it sits, nothing is said. Neither is a parked alt that never jumps: it is the first rule's, told
    /// once each time the others leave it, and the others are no followers of their own wave when they are back.</summary>
    [Fact]
    public void ACharacterFirstSeenOrLearnedThere_OrOneThatNeverJumps_IsNoFollower()
    {
        var seen = InJita(A, B, C);
        Assert.Empty(AskedEverySecond(seen, 0, 3600, t =>
        {
            if (t == 0) Jump(seen, t, "Perimeter", A, B, C);
            if (t == 5) seen.Moved(D, "Jita", At(t));               // its own log names the system
        }));

        var learned = InJita(A, B, C);
        Func<string, string?> monitor = who => who == D ? "Jita" : null;
        Jump(learned, 0, "Perimeter", A, B, C);
        for (int t = 5; t <= 3600; t++) Assert.Empty(learned.Check(At(t), OnePack, Pack, monitor, Wait));

        var parked = InJita(Pack);
        var told = AskedEverySecond(parked, 0, 700, t =>
        {
            if (t % 200 == 0 && t < 600) Jump(parked, t, "Perimeter", A, B, C);       // out at 0, 200 and 400
            if (t % 200 == 100) Jump(parked, t, "Jita", A, B, C);                     // and back 100 seconds later
        });
        Assert.Equal(new[] { 10, 210, 410 }, told.Select(x => x.At));
        Assert.All(told, x => Assert.Equal(new Straggler(D, "Pack", "Jita", "Perimeter", 3, 4), x.Who));
    }

    /// <summary>It is told only while more of that wave are away than members are in the system with it. The others
    /// that came back before its minute was over are there with it.</summary>
    [Theory]
    [InlineData(3)]     // the whole pack is back
    [InlineData(2)]     // two are back: the first rule tells the one they left a system ahead
    [InlineData(1)]     // one is back: two there, two away
    public void WhenTheOthersComeBackBeforeTheMinuteIsOver_ItIsNotTold(int back)
    {
        var watch = OneJumpBehind();
        var told = AskedEverySecond(watch, 0, 600, t =>
        {
            if (t == 15) Jump(watch, t, "Urlen", A, B, C);
            if (t == 20) watch.Moved(D, "Perimeter", At(t));
            if (t == 70) Jump(watch, t, "Perimeter", new[] { A, B, C }.Take(back).ToArray());
        });
        var expected = back == 2 ? new[] { (80, new Straggler(C, "Pack", "Urlen", "Perimeter", 2, 3)) } : Array.Empty<(int, Straggler)>();
        Assert.Equal(expected, told);
    }

    /// <summary>The same where fewer than half of the group are in the system with it: a fifth member is parked
    /// elsewhere all along. One of the three is back. It is there with the one that followed late, not away: two
    /// there and two away says nothing.</summary>
    [Fact]
    public void OneThatCameBack_IsThereWithIt_AlsoWhereAnotherMemberIsParkedElsewhere()
    {
        const string E = "Fixture Echo";
        var five = new[] { A, B, C, D, E };
        var watch = OneJumpBehind();
        watch.Moved(E, "Amarr", At(-600));
        Assert.Empty(AskedEverySecond(watch, 0, 600, t =>
        {
            if (t == 15) Jump(watch, t, "Urlen", A, B, C);
            if (t == 20) watch.Moved(D, "Perimeter", At(t));
            if (t == 70) watch.Moved(A, "Perimeter", At(t));
        }, groups: Groups(("Five", five)), running: five));
    }

    /// <summary>The wave it came after is weighed as any wave is: its members that took another gate count with
    /// those that are not away, and two destinations with the same number say nothing.</summary>
    [Fact]
    public void TheWaveItCameAfter_IsWeighedAsAnyWaveIs()
    {
        const string E = "Fixture Echo";
        var five = new[] { A, B, C, D, E };
        List<(int At, Straggler Who)> Told(params string[] wrongGate)
        {
            var watch = new StragglerWatch();
            Jump(watch, -600, "Perimeter", A, B, C, E);
            watch.Moved(D, "Jita", At(-600));
            return AskedEverySecond(watch, 0, 600, t =>
            {
                if (t == 15) Jump(watch, t, "Urlen", new[] { A, B, C, E }.Except(wrongGate).ToArray());
                if (t == 15) Jump(watch, t, "Sobaseki", wrongGate);
                if (t == 20) watch.Moved(D, "Perimeter", At(t));
            }, groups: Groups(("Five", five)), running: five);
        }

        Assert.Equal(new[] { (80, new Straggler(D, "Five", "Perimeter", "Urlen", 4, 5)) }, Told());
        Assert.Equal(new[]
        {
            (25, new Straggler(E, "Five", "Perimeter", "Urlen", 3, 4)),     // the first rule: it took another gate
            (80, new Straggler(D, "Five", "Perimeter", "Urlen", 3, 5)),     // three away; Delta, and Echo that went elsewhere
        }, Told(E));
        Assert.Empty(Told(C, E));                                           // two and two: no telling who is wrong
    }

    /// <summary>The wave is the newest one whose last jump is older than its arrival, and all of it. A member that
    /// left later, alone, is a wave of its own that it did not come after; one that left within the wait of the
    /// others makes their wave one it was there for, and that is the first rule's to tell.</summary>
    [Fact]
    public void TheWaveItCameAfter_IsTheNewestThatHadLeftBeforeItCame()
    {
        List<(int At, Straggler Who)> Told(int waitSeconds)
        {
            var watch = OneJumpBehind();
            return AskedEverySecond(watch, 0, 600, t =>
            {
                if (t == 15) Jump(watch, t, "Urlen", A, B);
                if (t == 20) watch.Moved(D, "Perimeter", At(t));
                if (t == 50) watch.Moved(C, "Urlen", At(t));            // the third leaves 30 seconds after Delta came
            }, TimeSpan.FromSeconds(waitSeconds));
        }

        // With the wait at 10 the two are a wave (the first rule tells the third, which stayed), and the third, leaving
        // later, is a wave of its own: a scout, nobody is told for it. Delta came after the two.
        Assert.Equal(new[]
        {
            (25, new Straggler(C, "Pack", "Perimeter", "Urlen", 2, 3)),
            (80, new Straggler(D, "Pack", "Perimeter", "Urlen", 2, 3)),
        }, Told(10));
        // With the wait at 60 all three are one wave, and Delta was there for its last jump: left behind by it.
        Assert.Equal(new[] { (110, new Straggler(D, "Pack", "Perimeter", "Urlen", 3, 4)) }, Told(60));
    }

    /// <summary>The wave it came after is every jump out of that system in the five minutes before it came, however
    /// far apart they are: one member that left a little later than the others does not hide them. Two slow clients
    /// at a wait of 10: the first of them leaves after the others (the first rule tells it, where it left more than
    /// the wait after them), the second comes in after all three have gone and is stuck there alone.</summary>
    [Theory]
    [InlineData(9, false)]          // inside the wait: one wave of three for either rule
    [InlineData(10, false)]         // as far behind the others as the wait: nobody was there to be left behind by it
    [InlineData(12, true)]
    [InlineData(15, true)]
    public void AMemberThatLeftALittleAfterTheOthers_DoesNotHideThemFromOneThatCameAfterThemAll(int theThirdLeaves, bool theThirdIsTold)
    {
        var watch = OneJumpBehind();
        var told = AskedEverySecond(watch, 0, 3600, t =>
        {
            if (t == 0) Jump(watch, t, "Urlen", A, B);
            if (t == theThirdLeaves) watch.Moved(C, "Urlen", At(t));
            if (t == 20) watch.Moved(D, "Perimeter", At(t));            // alone there, three away
        });
        var expected = new List<(int, Straggler)>();
        if (theThirdIsTold) expected.Add((10, new Straggler(C, "Pack", "Perimeter", "Urlen", 2, 3)));
        expected.Add((80, new Straggler(D, "Pack", "Perimeter", "Urlen", 3, 4)));
        Assert.Equal(expected, told);
    }

    /// <summary>The same with five: three leave, the fourth 15 seconds after them, and the fifth comes in when all
    /// four are away. Its line counts all four.</summary>
    [Fact]
    public void TwoSlowClients_TheSecondIsToldThatAllTheOthersAreAway()
    {
        const string E = "Fixture Echo";
        var five = new[] { A, B, C, D, E };
        var pack = OneJumpBehind();
        pack.Moved(E, "Perimeter", At(-600));
        Assert.Equal(new[]
        {
            (10, new Straggler(E, "Five", "Perimeter", "Urlen", 3, 4)),
            (80, new Straggler(D, "Five", "Perimeter", "Urlen", 4, 5)),
        }, AskedEverySecond(pack, 0, 3600, t =>
        {
            if (t == 0) Jump(pack, t, "Urlen", A, B, C);
            if (t == 15) pack.Moved(E, "Urlen", At(t));
            if (t == 20) pack.Moved(D, "Perimeter", At(t));
        }, groups: Groups(("Five", five)), running: five));
    }

    /// <summary>The wave reaches back five minutes from its arrival, and no further: a jump out of that system longer
    /// ago is none of those it came after. Three: one left 20 seconds before it came, the other five minutes before.</summary>
    [Theory]
    [InlineData(0, true)]           // exactly five minutes before it came: two away, one here
    [InlineData(-1, false)]         // a second more: one away and one here says nothing
    public void TheWaveItCameAfter_ReachesBackFiveMinutesFromItsArrival(int theFirstLeft, bool isTold)
    {
        var three = new[] { A, B, D };
        var watch = new StragglerWatch();
        Jump(watch, -600, "Perimeter", A, B);
        watch.Moved(D, "Jita", At(-600));
        int came = (int)StragglerWatch.LateAfter.TotalSeconds;
        var told = AskedEverySecond(watch, -10, came + 600, t =>
        {
            if (t == theFirstLeft) watch.Moved(B, "Urlen", At(t));
            if (t == came - 20) watch.Moved(A, "Urlen", At(t));
            if (t == came) watch.Moved(D, "Perimeter", At(t));
        }, groups: Groups(("Three", three)), running: three);
        var expected = isTold
            ? new[] { (came + (int)StragglerWatch.LateStay.TotalSeconds, new Straggler(D, "Three", "Perimeter", "Urlen", 2, 3)) }
            : Array.Empty<(int, Straggler)>();
        Assert.Equal(expected, told);
    }

    /// <summary>A wave that was still going when it came is one it was there for, and the first rule's. Still going:
    /// a jump after it came that is less than the wait after the one before. A jump exactly the wait after is a wave
    /// of its own, and the two that left before it came are what it came after.</summary>
    [Theory]
    [InlineData(24, 34, 3, 4)]      // nine seconds after the two: one wave of three, and it was there for the last jump
    [InlineData(25, 80, 2, 3)]      // ten: the two had left before it came, and it stays a minute
    public void AJumpAfterItCame_MakesTheWaveBeforeItOneItWasThereFor_OnlyInsideTheWait(int theThirdLeaves, int toldAt, int arrived, int of)
    {
        Assert.Equal(TimeSpan.FromSeconds(10), Wait);
        var watch = OneJumpBehind();
        var told = AskedEverySecond(watch, 0, 600, t =>
        {
            if (t == 15) Jump(watch, t, "Urlen", A, B);
            if (t == 20) watch.Moved(D, "Perimeter", At(t));
            if (t == theThirdLeaves) watch.Moved(C, "Urlen", At(t));
        });
        Assert.Equal(new[] { (toldAt, new Straggler(D, "Pack", "Perimeter", "Urlen", arrived, of)) }, told);
    }

    /// <summary>A wave that was still going when it came is the first rule's also where that rule says nothing. Two
    /// had left before it came; the third takes another gate nine seconds after them, and it stays: two went on and
    /// two did not, so there is no telling who is wrong. This rule does not make the two that left first a wave of
    /// their own for it.</summary>
    [Fact]
    public void AWaveThatWasStillGoingWhenItCame_IsNotCutInTwoForIt()
    {
        var watch = OneJumpBehind();
        Assert.Empty(AskedEverySecond(watch, 0, 600, t =>
        {
            if (t == 15) Jump(watch, t, "Urlen", A, B);
            if (t == 20) watch.Moved(D, "Perimeter", At(t));
            if (t == 24) watch.Moved(C, "Sobaseki", At(t));
        }));
    }

    /// <summary>A member that left that system twice in the five minutes before it came counts once, by its newest
    /// jump: where it went the last time is where it is away to.</summary>
    [Fact]
    public void AMemberThatLeftThatSystemTwice_CountsOnce_ByItsNewestJump()
    {
        var watch = OneJumpBehind();
        var told = AskedEverySecond(watch, -120, 600, t =>
        {
            if (t == -100) watch.Moved(A, "Sobaseki", At(t));           // Alpha looks through another gate,
            if (t == -50) watch.Moved(A, "Perimeter", At(t));           // is back,
            if (t == 15) Jump(watch, t, "Urlen", A, B, C);              // and leaves with the others
            if (t == 20) watch.Moved(D, "Perimeter", At(t));
        });
        Assert.Equal(new[] { (80, new Straggler(D, "Pack", "Perimeter", "Urlen", 3, 4)) }, told);
    }

    /// <summary>What a member was told in the very instant it came into the system it is in now is this stay's: it
    /// took another gate than the others, and its own jump was the last of the wave it was told about. When what it
    /// was told is over (another member came by), staying on there is not news a second time, although the others had
    /// left that system too before it came.</summary>
    [Fact]
    public void ToldForTheJumpThatBroughtItThere_ItIsNotToldAgainForStayingThere()
    {
        const string E = "Fixture Echo";
        var five = new[] { A, B, C, D, E };
        var watch = new StragglerWatch();
        Jump(watch, -600, "New Caldari", A, B, C);
        watch.Moved(D, "Jita", At(-600));
        watch.Moved(E, "Amarr", At(-600));
        var told = AskedEverySecond(watch, -40, 600, t =>
        {
            if (t == -30) Jump(watch, t, "Jita", A, B, C);              // the others come to where Delta is,
            if (t == 0) Jump(watch, t, "Perimeter", A, B, C);           // and go on
            if (t == 2) watch.Moved(D, "New Caldari", At(t));           // Delta takes the gate they came by
            if (t == 13) Assert.NotNull(watch.WaveOf(D));
            if (t == 20) watch.Moved(E, "New Caldari", At(t));          // another member comes by,
            if (t == 40) watch.Moved(E, "Amarr", At(t));                // and leaves again
        }, groups: Groups(("Five", five)), running: five);
        Assert.Equal(new[] { (12, new Straggler(D, "Five", "Jita", "Perimeter", 3, 4)) }, told);
        Assert.Null(watch.WaveOf(D));
    }

    /// <summary>Only one that came after the others had left. One that was there when they left is the first rule's,
    /// also where that rule says nothing (nobody looked in time). And one that left with that wave and came back
    /// alone is no follower of the wave it was part of: it made the jump.</summary>
    [Fact]
    public void OnlyOneThatCameAfterTheOthersHadLeft_IsAFollower()
    {
        // It came in with them by a jump, and they left it there. Nobody looked until that wave was no news.
        var there = InJita(Pack);
        Jump(there, 0, "Perimeter", A, B, C, D);
        Jump(there, 5, "Urlen", A, B, C);
        Assert.Empty(AskedEverySecond(there, 60, 600, _ => { }));

        // In the same instant as the last of them left is not after them (nor before them: the first rule says nothing).
        var instant = OneJumpBehind();
        Jump(instant, 15, "Urlen", A, B, C);
        instant.Moved(D, "Perimeter", At(15));
        Assert.Empty(AskedEverySecond(instant, 15, 600, _ => { }));

        // Five: four jump, and one of them is back eight seconds later, beside the one that never left.
        const string E = "Fixture Echo";
        var five = new[] { A, B, C, D, E };
        var back = InJita(five);
        var told = AskedEverySecond(back, 0, 600, t =>
        {
            if (t == 0) Jump(back, t, "Perimeter", A, B, C, D);
            if (t == 8) back.Moved(A, "Jita", At(t));
        }, groups: Groups(("Five", five)), running: five);
        Assert.Equal(new[] { (10, new Straggler(E, "Five", "Jita", "Perimeter", 3, 4)) }, told);
    }

    /// <summary>It is a member of the wave it came after only where its own jump out of that system is part of that
    /// wave as the first rule cuts one: less than the wait before the jump after it. A jump of its own longer before
    /// the others left was another trip. It went back a system, the others went on, and it is back where they were
    /// five seconds after them and held there: a follower like any other, told a minute after it came.</summary>
    [Theory]
    [InlineData(-60, 80)]       // it went back 75 seconds before the others left
    [InlineData(3, 80)]         // twelve seconds before them
    [InlineData(5, 80)]         // exactly the wait before them: no part of their wave
    [InlineData(6, 25)]         // nine seconds: one wave with them, and it took another gate (the first rule tells it)
    public void OneThatLeftThatSystemItself_BeforeTheOthersDid_IsAFollowerWhenItComesBack_UnlessItLeftWithThem(int itWentBack, int toldAt)
    {
        Assert.Equal(TimeSpan.FromSeconds(10), Wait);
        var watch = new StragglerWatch();
        foreach (var name in Pack) watch.Moved(name, "Perimeter", At(-600));
        var told = AskedEverySecond(watch, -100, 3600, t =>
        {
            if (t == itWentBack) watch.Moved(D, "Jita", At(t));         // Delta goes back a system
            if (t == 15) Jump(watch, t, "Urlen", A, B, C);              // the others go on
            if (t == 20) watch.Moved(D, "Perimeter", At(t));            // Delta is back where they were, and stays
        });
        Assert.Equal(new[] { (toldAt, new Straggler(D, "Pack", "Perimeter", "Urlen", 3, 4)) }, told);
    }

    /// <summary>One that left within the wait before the others is one of that wave whoever looked. Nobody did until
    /// the wave was no news (the event was switched on then): the first rule says nothing any more, and this one does
    /// not take a member of the wave for a follower of it.</summary>
    [Fact]
    public void OneThatLeftWithinTheWaitBeforeTheOthers_IsNoFollowerOfTheirWave_AlsoWhenNobodyLookedInTime()
    {
        var watch = new StragglerWatch();
        foreach (var name in Pack) watch.Moved(name, "Perimeter", At(-600));
        watch.Moved(D, "Jita", At(6));
        Jump(watch, 15, "Urlen", A, B, C);
        watch.Moved(D, "Perimeter", At(20));
        Assert.Empty(AskedEverySecond(watch, 60, 600, _ => { }));
    }

    /// <summary>Crossing at a gate. All four came through it together; three go back without the fourth (the first
    /// rule tells it), and are back for it five seconds before it jumps after them. It is alone in the system all
    /// four had left together two minutes before: its own jump out of it then makes it no member of the wave that
    /// has just left it there. It is told a minute after it came.</summary>
    [Fact]
    public void OneThatCrossesTheOthersAtAGate_AndIsLeftWhereAllOfThemHadBeenBefore_IsTold()
    {
        var watch = new StragglerWatch();
        foreach (var name in Pack) watch.Moved(name, "Urlen", At(-600));
        var told = AskedEverySecond(watch, -200, 3600, t =>
        {
            if (t == -100) Jump(watch, t, "Perimeter", Pack);           // all four take the gate
            if (t == 0) Jump(watch, t, "Urlen", A, B, C);               // three go back without Delta,
            if (t == 20) Jump(watch, t, "Perimeter", A, B, C);          // and come for it again
            if (t == 25) watch.Moved(D, "Urlen", At(t));                // while it jumps the other way
        });
        Assert.Equal(new[]
        {
            (10, new Straggler(D, "Pack", "Perimeter", "Urlen", 3, 4)),
            (85, new Straggler(D, "Pack", "Urlen", "Perimeter", 3, 4)),
        }, told);
    }

    /// <summary>The check an owner does first, done twice over one route: the others take two gates, and the last
    /// client follows through the first one five seconds after they left the system behind it, and is held there.
    /// Each lap tells it twice: for the gate it missed, and a minute after it came into the system it is held in.
    /// On the way home it left that system itself; that jump, more than a minute old on the second lap, is no part
    /// of the wave it follows then.</summary>
    [Fact]
    public void HeldAtAGate_OnASecondLapOverTheSameRoute_IsToldAsOnTheFirst()
    {
        var watch = InJita(Pack);
        var told = AskedEverySecond(watch, -10, 3600, t =>
        {
            foreach (int lap in new[] { 0, 200 })
            {
                if (t == lap) Jump(watch, t, "Perimeter", A, B, C);
                if (t == lap + 30) Jump(watch, t, "Urlen", A, B, C);
                if (t == lap + 35) watch.Moved(D, "Perimeter", At(t));      // follows late, and is held at the next gate
            }
            if (t == 120) Jump(watch, t, "Perimeter", A, B, C);             // the others come back to it,
            if (t == 150) Jump(watch, t, "Jita", Pack);                     // and all four go home
        });
        var missed = new Straggler(D, "Pack", "Jita", "Perimeter", 3, 4);
        var held = new Straggler(D, "Pack", "Perimeter", "Urlen", 3, 4);
        Assert.Equal(new[] { (10, missed), (95, held), (210, missed), (295, held) }, told);
    }

    /// <summary>A look that comes more than 30 seconds after its stay reached that length is no news, as for a wave:
    /// the event was switched on while it had been sitting there for ten minutes, or the PC slept.</summary>
    [Theory]
    [InlineData(80, true)]
    [InlineData(110, true)]     // 30 seconds late: still news
    [InlineData(111, false)]
    [InlineData(620, false)]    // switched on ten minutes after it came
    public void StayedAfterFollowing_FirstLookedAtTooLate_IsNoNews(int firstLook, bool isNews)
    {
        var watch = OneJumpBehind();
        Jump(watch, 15, "Urlen", A, B, C);
        watch.Moved(D, "Perimeter", At(20));
        var told = AskedEverySecond(watch, firstLook, 3600, _ => { });
        Assert.Equal(isNews ? new[] { firstLook } : Array.Empty<int>(), told.Select(x => x.At));
    }

    /// <summary>Once for a stay. What it was told is over when a member arrives where it waits after that, and that
    /// does not make its stay news a second time. The one that arrived came after the others had left too: it is a
    /// follower itself, told for its own stay.</summary>
    [Fact]
    public void StayedAfterFollowing_IsToldOnceForAStay_AlsoWhenWhatItWasToldIsOver()
    {
        const string E = "Fixture Echo";
        var five = new[] { A, B, C, D, E };
        var watch = OneJumpBehind();
        watch.Moved(E, "Amarr", At(-600));
        var told = AskedEverySecond(watch, 0, 600, t =>
        {
            if (t == 15) Jump(watch, t, "Urlen", A, B, C);
            if (t == 20) watch.Moved(D, "Perimeter", At(t));
            if (t == 85) watch.Moved(E, "Perimeter", At(t));            // another member arrives where Delta waits
            if (t == 95) Assert.Equal("Perimeter → Urlen 3/4", watch.WaveOf(D));
            if (t == 96) Assert.Null(watch.WaveOf(D));                  // the look at 95 judged that arrival
        }, groups: Groups(("Five", five)), running: five);
        Assert.Equal(new[]
        {
            (80, new Straggler(D, "Five", "Perimeter", "Urlen", 3, 4)),
            (145, new Straggler(E, "Five", "Perimeter", "Urlen", 3, 5)),
        }, told);

        // And when it moves, what it was told is over.
        Assert.Equal("Perimeter → Urlen 3/5", watch.WaveOf(E));
        watch.Moved(E, "Urlen", At(700));
        Assert.Null(watch.WaveOf(E));
    }

    /// <summary>One that is told already is not told again for staying on. It took another gate than the others,
    /// came on into the system they had gone to a second after they left that one too, and was told for the gate it
    /// missed when it was there already: that is what it stays told.</summary>
    [Fact]
    public void OneThatIsToldAlready_IsNotToldAgainForStayingOn()
    {
        var watch = new StragglerWatch();
        foreach (var name in Pack) watch.Moved(name, "Perimeter", At(-600));
        var told = AskedEverySecond(watch, 90, 600, t =>
        {
            if (t == 100) watch.Moved(D, "New Caldari", At(t));         // the wrong gate
            if (t == 105) Jump(watch, t, "Jita", A, B, C);
            if (t == 107) Jump(watch, t, "Maurasi", A, B, C);           // the others go on
            if (t == 108) watch.Moved(D, "Jita", At(t));
        });
        Assert.Equal(new[] { (115, new Straggler(D, "Pack", "Perimeter", "Jita", 3, 4)) }, told);
        Assert.Equal("Perimeter → Jita 3/4", watch.WaveOf(D));
    }

    /// <summary>Under a new name a group's remembered jumps are judged again. One that was told for staying after
    /// following is not told again, and an arrival from before it was told ends none of it: not the member that was
    /// there before it came, and not the one that came while it waited.</summary>
    [Fact]
    public void StayedAfterFollowing_AGroupJudgedAfresh_TellsNobodyAgain_AndEndsNothing()
    {
        const string E = "Fixture Echo";
        var five = new[] { A, B, C, D, E };
        var watch = OneJumpBehind();
        watch.Moved(E, "Amarr", At(-600));
        IReadOnlyList<Straggler> LookAt(double at, string name) => watch.Check(At(at), Groups((name, five)), five, _ => null, Wait);

        var told = new List<(int At, Straggler Who)>();
        for (int t = 0; t <= 80; t++)
        {
            if (t == 15) Jump(watch, t, "Urlen", A, B, C);
            if (t == 18) watch.Moved(E, "Perimeter", At(t));            // Echo comes in after the others left
            if (t == 20) watch.Moved(D, "Perimeter", At(t));            // and Delta two seconds after Echo
            foreach (var left in LookAt(t, "1: Five")) told.Add((t, left));
        }
        Assert.Equal(new[]
        {
            (78, new Straggler(E, "1: Five", "Perimeter", "Urlen", 3, 5)),
            (80, new Straggler(D, "1: Five", "Perimeter", "Urlen", 3, 5)),
        }, told);

        for (int t = 81; t < 300; t++) Assert.Empty(LookAt(t, "2: Five"));
        Assert.Equal("Perimeter → Urlen 3/5", watch.WaveOf(D));
        Assert.Equal("Perimeter → Urlen 3/5", watch.WaveOf(E));
    }

    /// <summary>This rule says nothing while members are still leaving the system, as the first rule judges nothing
    /// then: the newest jump out of it must be as old as the wait. The others came back for the one that followed
    /// late, and a minute after it came in all four jump on together. Its own line is read two seconds after theirs,
    /// and for those two seconds it is the only one there.</summary>
    [Theory]
    [InlineData(10, "Urlen")]
    [InlineData(60, "Urlen")]           // the wait the help advises for a client that loads slowly
    [InlineData(10, "Sobaseki")]        // through another gate than the one it came after them by
    public void WhileTheOthersAreLeavingWithIt_OneThatFollowedLate_IsNotTold(int waitSeconds, string onTo)
    {
        var watch = OneJumpBehind();
        Assert.Empty(AskedEverySecond(watch, 0, 600, t =>
        {
            if (t == 15) Jump(watch, t, "Urlen", A, B, C);
            if (t == 20) watch.Moved(D, "Perimeter", At(t));            // Delta comes in after they left
            if (t == 50) Jump(watch, t, "Perimeter", A, B, C);          // they come back for it
            if (t == 85) Jump(watch, t, onTo, A, B, C);                 // and all four go on, 65 seconds into its stay
            if (t == 87) watch.Moved(D, onTo, At(t));
        }, TimeSpan.FromSeconds(waitSeconds)));
    }

    /// <summary>Two wings of three, the second a jump behind the first and more than a minute in each system. Its
    /// members' lines are read a second or two apart: when the first of them has just jumped on, the other two are
    /// not told that they stayed.</summary>
    [Fact]
    public void AWingThatTrailsByAJump_AndMovesOnTogether_IsNotTold()
    {
        const string E = "Fixture Echo", F = "Fixture Foxtrot";
        var six = new[] { A, B, C, D, E, F };
        var watch = new StragglerWatch();
        Jump(watch, -600, Route[1], A, B, C);
        Jump(watch, -600, Route[0], D, E, F);
        Assert.Empty(AskedEverySecond(watch, 0, 900, t =>
        {
            for (int gate = 1; gate <= 4; gate++)
            {
                if (t == gate * 70) Jump(watch, t, Route[gate + 1], A, B, C);
                if (t == (gate * 70) + 5) watch.Moved(D, Route[gate], At(t));
                if (t == (gate * 70) + 6) watch.Moved(E, Route[gate], At(t));
                if (t == (gate * 70) + 8) watch.Moved(F, Route[gate], At(t));
            }
            if (t == 355) watch.Moved(D, Route[5], At(t));              // and the second wing joins the first
            if (t == 356) watch.Moved(E, Route[5], At(t));
            if (t == 358) watch.Moved(F, Route[5], At(t));
        }, groups: Groups(("Six", six)), running: six));
    }

    /// <summary>The others came back for the one that followed late, and then leave without it. That is the first
    /// rule's to tell: once, the wait after they left, with the line of the wave that left it there. This rule does
    /// not tell it in the second they leave, with the line of the wave it came after.</summary>
    [Fact]
    public void WhenThoseThatCameBackLeaveWithoutIt_TheFirstRuleTellsIt_Once()
    {
        // All three come back, and leave through another gate.
        var anotherGate = OneJumpBehind();
        Assert.Equal(new[] { (95, new Straggler(D, "Pack", "Perimeter", "Sobaseki", 3, 4)) }, AskedEverySecond(anotherGate, 0, 600, t =>
        {
            if (t == 15) Jump(anotherGate, t, "Urlen", A, B, C);
            if (t == 20) anotherGate.Moved(D, "Perimeter", At(t));
            if (t == 50) Jump(anotherGate, t, "Perimeter", A, B, C);
            if (t == 85) Jump(anotherGate, t, "Sobaseki", A, B, C);
        }));

        // Two come back for it, one after the other, and go on together five seconds after the second came.
        var two = OneJumpBehind();
        Assert.Equal(new[] { (100, new Straggler(D, "Pack", "Perimeter", "Urlen", 2, 3)) }, AskedEverySecond(two, 0, 600, t =>
        {
            if (t == 15) Jump(two, t, "Urlen", A, B, C);
            if (t == 20) two.Moved(D, "Perimeter", At(t));
            if (t == 60) two.Moved(A, "Perimeter", At(t));
            if (t == 85) two.Moved(B, "Perimeter", At(t));
            if (t == 90) Jump(two, t, "Urlen", A, B);
        }));
    }

    /// <summary>One of the others came back and sits with the one that followed late; later that one goes on alone.
    /// For the wait after that jump this rule says nothing: the one that followed late may be going with it. If it
    /// stays, it is told when that wait is over, as long as its stay is still news then. The ruled cost: left alone
    /// later than that, it is not told by this rule.</summary>
    [Theory]
    [InlineData(85, 88, null)]          // it goes with the one that came back, its line read three seconds later
    [InlineData(100, null, 110)]        // it stays: told the wait after that jump, in the last second its stay is news
    [InlineData(101, null, null)]       // a second later, and the wait is over when its stay is no news any more
    [InlineData(105, null, null)]
    public void WhenTheOneThatCameBackGoesOnAlone_ItIsToldOnlyAfterTheWait(int goesOn, int? follows, int? toldAt)
    {
        Assert.Equal(TimeSpan.FromSeconds(10), Wait);
        var watch = OneJumpBehind();
        var told = AskedEverySecond(watch, 0, 600, t =>
        {
            if (t == 15) Jump(watch, t, "Urlen", A, B, C);
            if (t == 20) watch.Moved(D, "Perimeter", At(t));            // its stay is news from 80 to 110
            if (t == 53) watch.Moved(A, "Perimeter", At(t));            // two there, two away
            if (t == goesOn) watch.Moved(A, "Urlen", At(t));
            if (t == follows) watch.Moved(D, "Urlen", At(t));
        });
        var expected = toldAt is { } at ? new[] { (at, new Straggler(D, "Pack", "Perimeter", "Urlen", 3, 4)) } : Array.Empty<(int, Straggler)>();
        Assert.Equal(expected, told);
    }

    /// <summary>The 30 seconds in which a stay is news are counted from the first moment this rule could answer: when
    /// the stay reached its length, or, where a member was leaving that system then, when that jump was as old as the
    /// wait. With the wait at a minute (what the help advises for a client that loads slowly) the one that came back
    /// keeps this rule silent for a minute by going on: counted from the stay's own minute, the one it leaves alone
    /// would never be told. One that goes on only after an answer could be given moves nothing: the ruled cost above,
    /// at any wait.</summary>
    [Theory]
    [InlineData(75, 135)]       // it goes on five seconds before the stay is a minute old (and a minute after the others: a wave of its own)
    [InlineData(80, 140)]       // in the second the stay is a minute old
    [InlineData(81, null)]      // a second later: at 80 an answer could be given (two there, two away), and this wait is over long after 110
    public void AtAWaitOfAMinute_WhenTheOneThatCameBackGoesOnAlone_ItIsToldWhenThatWaitIsOver(int goesOn, int? toldAt)
    {
        var watch = OneJumpBehind();
        var told = AskedEverySecond(watch, 0, 900, t =>
        {
            if (t == 15) Jump(watch, t, "Urlen", A, B, C);
            if (t == 20) watch.Moved(D, "Perimeter", At(t));            // its stay is a minute old at 80
            if (t == 53) watch.Moved(A, "Perimeter", At(t));            // two there, two away
            if (t == goesOn) watch.Moved(A, "Urlen", At(t));
        }, TimeSpan.FromSeconds(60));
        var expected = toldAt is { } at ? new[] { (at, new Straggler(D, "Pack", "Perimeter", "Urlen", 3, 4)) } : Array.Empty<(int, Straggler)>();
        Assert.Equal(expected, told);
    }

    /// <summary>Two slow clients at a wait of a minute. Both follow late, twenty seconds apart. The first is told and
    /// goes on in the second the other's stay is a minute old; the one that stays is told when the wait after that
    /// jump is over.</summary>
    [Fact]
    public void TwoThatFollowedLate_AtAWaitOfAMinute_TheOneThatStaysIsToldWhenTheOtherHasGoneOn()
    {
        const string E = "Fixture Echo";
        var five = new[] { A, B, C, D, E };
        var watch = OneJumpBehind();
        watch.Moved(E, "Jita", At(-600));
        var told = AskedEverySecond(watch, 0, 900, t =>
        {
            if (t == 15) Jump(watch, t, "Urlen", A, B, C);
            if (t == 20) watch.Moved(D, "Perimeter", At(t));            // the first follows late,
            if (t == 40) watch.Moved(E, "Perimeter", At(t));            // the second twenty seconds after it
            if (t == 100) watch.Moved(D, "Urlen", At(t));               // the first goes on; the second's stay is a minute old
        }, TimeSpan.FromSeconds(60), Groups(("Five", five)), five);
        Assert.Equal(new[]
        {
            (80, new Straggler(D, "Five", "Perimeter", "Urlen", 3, 5)),
            (160, new Straggler(E, "Five", "Perimeter", "Urlen", 3, 4)),
        }, told);
    }

    /// <summary>The same where the one that goes on had been in that system all along: it did not jump with the three
    /// (the first rule tells it), and leaves in the second the stay of the one that followed late is a minute old.</summary>
    [Fact]
    public void AtAWaitOfAMinute_WhenTheLastOneThereGoesOn_TheOneThatFollowedLateIsToldWhenThatWaitIsOver()
    {
        const string E = "Fixture Echo";
        var five = new[] { A, B, C, D, E };
        var watch = OneJumpBehind();
        watch.Moved(E, "Perimeter", At(-600));
        var told = AskedEverySecond(watch, 0, 3600, t =>
        {
            if (t == 15) Jump(watch, t, "Urlen", A, B, C);              // three go on, Echo stays
            if (t == 20) watch.Moved(D, "Perimeter", At(t));            // Delta comes in after them
            if (t == 80) watch.Moved(E, "Urlen", At(t));                // Echo goes on, and Delta is alone there
        }, TimeSpan.FromSeconds(60), Groups(("Five", five)), five);
        Assert.Equal(new[]
        {
            (75, new Straggler(E, "Five", "Perimeter", "Urlen", 3, 4)),
            (140, new Straggler(D, "Five", "Perimeter", "Urlen", 3, 4)),
        }, told);
    }

    /// <summary>Leaving that goes on moves that moment on: each jump out of that system that is younger than the wait
    /// when the moment before it comes. The first of two that followed late goes on ten seconds before the other's
    /// stay is a minute old, comes back, and goes on again fifty seconds after its first jump: the one that stays is
    /// told the wait after the second jump.</summary>
    [Fact]
    public void WhereTheLeavingGoesOn_TheStayIsNewsFromTheEndOfIt()
    {
        const string E = "Fixture Echo";
        var five = new[] { A, B, C, D, E };
        var watch = OneJumpBehind();
        watch.Moved(E, "Jita", At(-600));
        var told = AskedEverySecond(watch, 0, 900, t =>
        {
            if (t == 15) Jump(watch, t, "Urlen", A, B, C);
            if (t == 20) watch.Moved(D, "Perimeter", At(t));
            if (t == 40) watch.Moved(E, "Perimeter", At(t));            // its stay is a minute old at 100
            if (t == 90) watch.Moved(D, "Urlen", At(t));                // silent until 150 for this jump,
            if (t == 120) watch.Moved(D, "Perimeter", At(t));
            if (t == 140) watch.Moved(D, "Urlen", At(t));               // and until 200 for this one
        }, TimeSpan.FromSeconds(60), Groups(("Five", five)), five);
        Assert.Equal(new[]
        {
            (80, new Straggler(D, "Five", "Perimeter", "Urlen", 3, 5)),
            (200, new Straggler(E, "Five", "Perimeter", "Urlen", 3, 4)),
        }, told);
    }

    /// <summary>A look that comes more than 30 seconds after that moment is no news, as one that comes more than 30
    /// seconds after the stay reached its length is none where nobody was leaving.</summary>
    [Theory]
    [InlineData(140, true)]
    [InlineData(170, true)]     // 30 seconds after that wait was over: still news
    [InlineData(171, false)]
    public void AStayThatIsNewsFromTheEndOfTheLeaving_FirstLookedAtTooLate_IsNoNews(int firstLook, bool isNews)
    {
        var watch = OneJumpBehind();
        Jump(watch, 15, "Urlen", A, B, C);
        watch.Moved(D, "Perimeter", At(20));                            // its stay is a minute old at 80
        watch.Moved(A, "Perimeter", At(53));
        watch.Moved(A, "Urlen", At(80));                                // silent until 140 for this jump
        var told = AskedEverySecond(watch, firstLook, 3600, _ => { }, TimeSpan.FromSeconds(60));
        Assert.Equal(isNews ? new[] { firstLook } : Array.Empty<int>(), told.Select(x => x.At));
    }

    /// <summary>What one that stayed after following is told is as new as the look that tells it, which can come
    /// later than the moment its stay was long enough (the event was switched on then). A member that arrived where
    /// it waits before that look is counted in what it is told: that arrival, judged afterwards, does not end it. One
    /// that arrives after the look does: somebody came back for it.</summary>
    [Theory]
    [InlineData(95, 5, true)]           // there with it when it is told
    [InlineData(102, 4, false)]         // comes two seconds after it was told
    public void WhatOneThatStayedIsTold_IsAsNewAsTheLookThatTellsIt(int anotherArrives, int of, bool stillToldAfterwards)
    {
        const string E = "Fixture Echo";
        var five = new[] { A, B, C, D, E };
        var watch = OneJumpBehind();
        watch.Moved(E, "Amarr", At(-600));
        Jump(watch, 15, "Urlen", A, B, C);
        watch.Moved(D, "Perimeter", At(20));                            // its stay is long enough at 80
        if (anotherArrives < 100) watch.Moved(E, "Perimeter", At(anotherArrives));

        var told = AskedEverySecond(watch, 100, 140, t =>               // the first look comes at 100
        {
            if (t == anotherArrives) watch.Moved(E, "Perimeter", At(t));
        }, groups: Groups(("Five", five)), running: five);
        var line = new Straggler(D, "Five", "Perimeter", "Urlen", 3, of);
        Assert.Equal(new[] { (100, line) }, told);
        Assert.Equal(stillToldAfterwards ? line.Text : null, watch.WaveOf(D));
    }

    /// <summary>Where half of a group or more is in the system with the one asked about, most of a wave cannot be
    /// away, and the rule builds nothing to find that out. Thirty in three groups go to and fro eight times and come
    /// in together: in the 31 looks in which the rule asks about each of them, a look allocates about what a look
    /// after them does (it was twenty times as much). Bytes allocated by this thread; no time is measured.</summary>
    [Fact]
    public void WhereHalfOfAGroupIsWithTheOneAskedAbout_TheRuleBuildsNothing()
    {
        var names = Enumerable.Range(0, 30).Select(n => "Fixture N" + n).ToList();
        var groups = Enumerable.Range(0, 3).Select(g => ($"{g + 1}: Group", (IReadOnlyList<string>)names.Skip(g * 10).Take(10).ToList())).ToList();

        // Each has 16 remembered jumps, eight of them out of Perimeter, and is in Perimeter from 320 on.
        StragglerWatch CameInTogether()
        {
            var watch = new StragglerWatch();
            foreach (var name in names) watch.Moved(name, "Perimeter", At(-600));
            for (int jump = 1; jump <= StragglerWatch.MaxJumps; jump++)
                foreach (var name in names) watch.Moved(name, jump % 2 == 1 ? "Jita" : "Perimeter", At(jump * 20));
            for (int t = 321; t < 380; t++) Assert.Empty(watch.Check(At(t), groups, names, _ => null, Wait));
            return watch;
        }
        int told = 0;
        long Allocated(StragglerWatch watch, int from, int to)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int t = from; t <= to; t++) told += watch.Check(At(t), groups, names, _ => null, Wait).Count;
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }

        Allocated(CameInTogether(), 380, 441);              // once before, so that nothing compiled or cached is counted
        var counted = CameInTogether();
        long asked = Allocated(counted, 380, 410);          // their stay is a minute old, and news for 30 seconds
        long after = Allocated(counted, 411, 441);
        Assert.Equal(0, told);
        Assert.True(asked < after * 2, $"31 looks in which the rule asks about them allocated {asked} B, the 31 after them {after} B");
    }

    /// <summary>Once a stay is no news any more, nothing is built for the one that was not told, as nothing is built
    /// before its stay is long enough: its news can only begin later where members were leaving its system, and
    /// nobody of the group has moved for longer than the wait and those 30 seconds. Thirty in three groups: of each
    /// ten, seven went to and fro and are away, five by one gate and two by another, and three came in after them and
    /// sit there (five away and five not: nobody is told). The 31 looks after their stay was news allocate about what
    /// the 31 before it was long enough do. Bytes allocated by this thread; no time is measured.</summary>
    [Fact]
    public void LongAfterAStayWasNews_WhereNobodyHasMoved_TheRuleBuildsNothing()
    {
        var names = Enumerable.Range(0, 30).Select(n => "Fixture N" + n).ToList();
        var groups = Enumerable.Range(0, 3).Select(g => ($"{g + 1}: Group", (IReadOnlyList<string>)names.Skip(g * 10).Take(10).ToList())).ToList();

        // Seven of each ten have 16 remembered jumps, eight of them out of Perimeter: the last at 288, to Urlen for
        // five and to Sobaseki for two. The other three come into Perimeter at 320 with 16 jumps of their own. The
        // first look comes when every wave but the three's own arrival is too old to tell anybody about.
        StragglerWatch SevenAwayAndThreeThatCameAfter()
        {
            var watch = new StragglerWatch();
            for (int n = 0; n < names.Count; n++)
            {
                int member = n % 10;
                watch.Moved(names[n], member < 7 ? "Urlen" : "Amarr", At(-600));
                for (int jump = 1; jump <= StragglerWatch.MaxJumps; jump++)
                {
                    bool last = jump == StragglerWatch.MaxJumps;
                    if (member < 5) watch.Moved(names[n], jump % 2 == 1 ? "Perimeter" : "Urlen", At(jump * 18));
                    else if (member < 7) watch.Moved(names[n], jump % 2 == 1 ? "Perimeter" : last ? "Sobaseki" : "Urlen", At(jump * 18));
                    else if (!last) watch.Moved(names[n], jump % 2 == 1 ? "Jita" : "Amarr", At(jump * 18));
                    else watch.Moved(names[n], "Perimeter", At(320));
                }
            }
            for (int t = 330; t < 349; t++) Assert.Empty(watch.Check(At(t), groups, names, _ => null, Wait));
            return watch;
        }
        int told = 0;
        long Allocated(StragglerWatch watch, int from, int to)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int t = from; t <= to; t++) told += watch.Check(At(t), groups, names, _ => null, Wait).Count;
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }

        Allocated(SevenAwayAndThreeThatCameAfter(), 349, 441);      // once before, so that nothing compiled or cached is counted
        var counted = SevenAwayAndThreeThatCameAfter();
        long tooShort = Allocated(counted, 349, 379);               // their stay is not a minute old yet
        long asked = Allocated(counted, 380, 410);                  // news for 30 seconds: the rule asks, and tells nobody
        long after = Allocated(counted, 411, 441);
        Assert.Equal(0, told);
        Assert.True(asked > tooShort, $"the rule did not ask about them: {asked} B in the 31 looks of their news, {tooShort} B before");
        Assert.True(after < tooShort * 2, $"the 31 looks after their stay was news allocated {after} B, the 31 before it was long enough {tooShort} B");
    }

    // ── the switch and the wait ──────────────────────────────────────────────

    /// <summary>Every other event is on when its key is missing. This one is off: nobody gets a new alert they did
    /// not ask for, in a settings file of any age.</summary>
    [Fact]
    public void TheEvent_IsOffUntilThePlayerTurnsItOn()
    {
        var s = new AppSettings();
        Assert.False(s.EnabledAlertTypes.ContainsKey(StragglerWatch.EventKey));
        Assert.False(StragglerWatch.IsOn(s));
        s.EnabledAlertTypes[StragglerWatch.EventKey] = false;
        Assert.False(StragglerWatch.IsOn(s));
        s.EnabledAlertTypes[StragglerWatch.EventKey] = true;
        Assert.True(StragglerWatch.IsOn(s));
        Assert.Equal(("straggler", "warning"), (StragglerWatch.EventKey, StragglerWatch.Severity));
    }

    [Theory]
    [InlineData(10, 10)]
    [InlineData(0, 5)]
    [InlineData(-3, 5)]
    [InlineData(300, 300)]
    [InlineData(9999, 300)]
    public void TheWait_IsHeldToItsRange(int stored, int seconds) =>
        Assert.Equal(TimeSpan.FromSeconds(seconds), StragglerWatch.Wait(stored));

    /// <summary>Moved comes from the log monitor's thread and Check from the window's. No test starts a thread; that
    /// each of the three public methods takes the one lock is read from the source.</summary>
    [Fact]
    public void EveryWayIn_TakesTheOneLock()
    {
        var source = File.ReadAllText(RepoPaths.File("Services", "StragglerWatch.cs"));
        Assert.Equal(3, source.Split("lock (_gate)").Length - 1);
        foreach (var method in new[] { "public void Moved(", "public IReadOnlyList<Straggler> Check(", "public string? WaveOf(" })
        {
            int at = source.IndexOf(method, StringComparison.Ordinal);
            Assert.True(at > 0, method);
            Assert.Contains("lock (_gate)", source[at..source.IndexOf("\n    }", at, StringComparison.Ordinal)]);
        }
        Assert.DoesNotContain("Debug.", source);                 // and it logs nothing
        Assert.DoesNotContain("DiagnosticsService", source);
    }
}
