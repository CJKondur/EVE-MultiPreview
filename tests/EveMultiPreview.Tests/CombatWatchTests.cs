using System.Collections.Generic;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #27 and #28: when sustained incoming damage, and a hit after the reps stopped, are alerts. The
/// clock is handed in; every answer here is exact.</summary>
public class CombatWatchTests
{
    private const string A = "Fixture Alpha", B = "Fixture Bravo Two";
    private static readonly DateTime T0 = new(2026, 10, 20, 12, 0, 0, DateTimeKind.Utc);
    private static DateTime At(double seconds) => T0.AddTicks((long)Math.Round(seconds * TimeSpan.TicksPerSecond));
    private const int Both = CombatWatch.DpsBit | CombatWatch.RepsBit;
    private static readonly CombatOptions Fast = new(100, 3, 5);   // 100 DPS over 3 s; reps 5 s

    [Fact]
    public void TheBits_FollowTheTable_AndAMissingKeyIsOff()
    {
        Assert.Equal(0, CombatWatch.Bits(null));
        Assert.Equal(0, CombatWatch.Bits(new Dictionary<string, bool> { ["attack"] = true }));
        Assert.Equal(CombatWatch.DpsBit, CombatWatch.Bits(new Dictionary<string, bool> { [CombatWatch.DpsHigh] = true, [CombatWatch.RepsStopped] = false }));
        Assert.Equal(Both, CombatWatch.Bits(new Dictionary<string, bool> { [CombatWatch.DpsHigh] = true, [CombatWatch.RepsStopped] = true }));
    }

    [Fact]
    public void TheOptions_AreHeldToTheirRanges()
    {
        Assert.Equal(new CombatOptions(400, 10, 10), CombatOptions.Default);
        Assert.Equal(new CombatOptions(1, 3, 3), CombatOptions.Held(0, 0, -5));
        Assert.Equal(new CombatOptions(100_000, 120, 120), CombatOptions.Held(int.MaxValue, 999, 999));
    }

    [Fact]
    public void SustainedFireAboveTheLine_ForTheWholeWindow_IsRaised()
    {
        var watch = new CombatWatch();
        Assert.Equal(0, watch.Hit(A, 123, At(0), Both, Fast));
        Assert.Equal(0, watch.Hit(A, 123, At(1), Both, Fast));
        Assert.Equal(0, watch.Hit(A, 123, At(2), Both, Fast));
        Assert.Equal(CombatWatch.DpsBit, watch.Hit(A, 123, At(3), Both, Fast));   // 3 s of fire; 369 in the last 3 s
        Assert.Equal(CombatWatch.DpsBit, watch.Hit(A, 123, At(4), Both, Fast));   // still true: the reader's quiet time spaces it
        Assert.Equal(0, watch.Hit(B, 500, At(4), Both, Fast));                    // another character has a window of its own
    }

    [Fact]
    public void BelowTheLine_OrNotForLongEnough_IsNot()
    {
        var watch = new CombatWatch();
        for (int s = 0; s <= 10; s++) Assert.Equal(0, watch.Hit(A, 99, At(s), Both, Fast));   // 99 DPS is under 100

        var shortFight = new CombatWatch();
        Assert.Equal(0, shortFight.Hit(A, 1000, At(0), Both, Fast));
        Assert.Equal(0, shortFight.Hit(A, 1000, At(2.9), Both, Fast));             // 2.9 s of fire: not yet the window
        Assert.Equal(0, shortFight.Hit(A, 1000, At(6.5), Both, Fast));             // a pause longer than the window: a new streak
    }

    [Fact]
    public void ABurstReadAtOnce_IsNotSustainedFire()
    {
        // A poll that delivers ten seconds of hits at once hands them all with one "now": that is no streak of 3 s.
        var watch = new CombatWatch();
        for (int i = 0; i < 10; i++) Assert.Equal(0, watch.Hit(A, 500, At(7), Both, Fast));
    }

    [Fact]
    public void TheClockSetBack_StartsTheWindowAgain()
    {
        var watch = new CombatWatch();
        watch.Hit(A, 200, At(10), Both, Fast);
        watch.Hit(A, 200, At(11), Both, Fast);
        Assert.Equal(0, watch.Hit(A, 200, At(5), Both, Fast));       // an hour's change of the clock, or a second: no negative window
        Assert.Equal(0, watch.Hit(A, 200, At(7), Both, Fast));
        Assert.Equal(CombatWatch.DpsBit, watch.Hit(A, 200, At(8), Both, Fast));
    }

    [Fact]
    public void AHitAfterTheRepsStopped_IsRaisedOnce_UntilTheNextRep()
    {
        var watch = new CombatWatch();
        watch.Repaired(A, At(0), Both);
        Assert.Equal(0, watch.Hit(A, 10, At(4.9), Both, Fast));
        Assert.Equal(CombatWatch.RepsBit, watch.Hit(A, 10, At(5), Both, Fast));
        Assert.Equal(0, watch.Hit(A, 10, At(6), Both, Fast));                      // once
        watch.Repaired(A, At(7), Both);
        Assert.Equal(0, watch.Hit(A, 10, At(8), Both, Fast));
        Assert.Equal(CombatWatch.RepsBit, watch.Hit(A, 10, At(12), Both, Fast));   // a new rep, a new chance
    }

    [Fact]
    public void NoRepsBefore_RepsOfAnotherFight_OrTheBitOff_RaiseNothing()
    {
        var never = new CombatWatch();
        for (int s = 0; s < 20; s++) Assert.Equal(0, never.Hit(A, 10, At(s), CombatWatch.RepsBit, Fast));

        var longAgo = new CombatWatch();
        longAgo.Repaired(A, At(0), Both);
        Assert.Equal(0, longAgo.Hit(A, 10, At(5 + 60.001), Both, Fast));           // older than the wait plus a minute

        var off = new CombatWatch();
        off.Repaired(A, At(0), CombatWatch.DpsBit);                                // reps not on: the repair is not kept
        Assert.Equal(0, off.Hit(A, 10, At(6), Both, Fast));

        var back = new CombatWatch();
        back.Repaired(A, At(100), Both);
        Assert.Equal(0, back.Hit(A, 10, At(50), Both, Fast));                       // the clock went back: forgotten
    }

    [Fact]
    public void AFightLongerThanMemory_KeepsTheNewestHits()
    {
        // 8192 hits, 10 ms apart. The oldest 4096 are heavy (1000 each), the newest 4096 light (1 each). Kept: the
        // newest, so the sum is light; the oldest kept (or damage left on the sum when a hit goes) would be heavy.
        var watch = new CombatWatch();
        var slow = new CombatOptions(100, 120, 10);   // line: 12,000 over 120 s
        int raised = 0;
        for (int i = 0; i < CombatWatch.MaxHits * 2; i++)
            raised |= watch.Hit(A, i < CombatWatch.MaxHits ? 1000 : 1, At(i * 0.01), Both, slow);
        Assert.Equal(0, raised);                                                    // 81.92 s of fire, under the 120 s window
        Assert.Equal(0, watch.Hit(A, 1, At(120.5), Both, slow));                    // 120 s of fire, but the kept damage is 4,097
        Assert.Equal(CombatWatch.DpsBit, watch.Hit(A, 8000, At(120.6), Both, slow)); // 4,097 + 8,000 crosses the line
    }
}
