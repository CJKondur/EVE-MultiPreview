using System.Collections.Generic;
using System.Linq;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #45: which client to tell about its memory, and when. Fed (character, process, MB) with the time handed
/// in, as App feeds it every 3 seconds; no test reads a real process.</summary>
public class MemoryWatchTests
{
    private const string A = "Fixture Alpha", B = "Fixture Bravo Two";
    private static readonly DateTime T0 = new(2026, 10, 21, 18, 0, 0, DateTimeKind.Utc);
    private static readonly MemoryOptions O = MemoryOptions.Default;

    private static IReadOnlyList<MemoryAlert> At(MemoryWatch w, double minutes, params (string Character, int Pid, long Mb)[] clients) =>
        w.Check(T0.AddMinutes(minutes), clients, O);

    [Fact]
    public void TheDefaults_AndTheRanges()
    {
        Assert.Equal((6144, 1024, 120), (O.LimitMb, O.GrowthMb, O.Minutes));
        Assert.Equal(new MemoryOptions(MemoryOptions.MinLimitMb, MemoryOptions.MinGrowthMb, MemoryOptions.MinMinutes), MemoryOptions.Held(0, -5, 1));
        Assert.Equal(new MemoryOptions(MemoryOptions.MaxLimitMb, MemoryOptions.MaxGrowthMb, MemoryOptions.MaxMinutes),
            MemoryOptions.Held(int.MaxValue, int.MaxValue, int.MaxValue));
        Assert.Equal(("client_memory", "warning"), (MemoryWatch.EventKey, MemoryWatch.Severity));
    }

    [Fact]
    public void AboveTheLimit_IsToldOnce_AndAgainOnlyAfterItCameWellBelow()
    {
        var w = new MemoryWatch();
        Assert.Empty(At(w, 0, (A, 10, 6143)));
        var told = Assert.Single(At(w, 0.05, (A, 10, 6200)));
        Assert.Equal((A, "6200 MB ≥ 6144 MB"), (told.Character, told.Text));
        Assert.Empty(At(w, 0.10, (A, 10, 7000)));
        Assert.Empty(At(w, 0.15, (A, 10, 5600)));                        // below, but above 90 % (5529.6)
        Assert.Empty(At(w, 0.20, (A, 10, 6300)));
        Assert.Empty(At(w, 0.25, (A, 10, 5529)));                        // at 90 % or below: may be told again
        Assert.Single(At(w, 0.30, (A, 10, 6144)));
    }

    [Fact]
    public void ANewProcess_OfTheSameCharacter_StartsAgain()
    {
        var w = new MemoryWatch();
        Assert.Single(At(w, 0, (A, 10, 6200)));
        Assert.Single(At(w, 0.05, (A, 11, 6300)));                       // a relog: another client
    }

    [Fact]
    public void EachCharacter_IsJudgedOnItsOwn_AndAGoneOneIsForgotten()
    {
        var w = new MemoryWatch();
        var both = At(w, 0, (A, 10, 6200), (B, 20, 7000));
        Assert.Equal(new[] { A, B }, both.Select(a => a.Character).OrderBy(n => n));
        Assert.Empty(At(w, 0.05));                                       // both gone
        Assert.Single(At(w, 0.10, (A, 10, 6200)));                       // back: judged afresh
    }

    [Fact]
    public void Growth_OverTheWholeWindow_IsTold_ThenCountedAfresh()
    {
        var w = new MemoryWatch();
        Assert.Empty(At(w, 0, (A, 10, 500)));                            // the first ten minutes are the client loading
        Assert.Empty(At(w, 5, (A, 10, 2000)));
        for (int m = 10; m < 130; m++)
            Assert.Empty(At(w, m, (A, 10, 2000 + ((m - 10) * 9))));     // +9 MB a minute; the samples cover less than 120 min
        var told = Assert.Single(At(w, 130, (A, 10, 3080)));
        Assert.Equal("+1080 MB / 120 min", told.Text);
        Assert.Empty(At(w, 131, (A, 10, 3090)));                         // counted afresh
    }

    [Fact]
    public void AClientThatLoadedAndThenStayedFlat_IsNotTold()
    {
        var w = new MemoryWatch();
        Assert.Empty(At(w, 0, (A, 10, 500)));
        Assert.Empty(At(w, 5, (A, 10, 2500)));
        for (int m = 10; m <= 400; m++) Assert.Empty(At(w, m, (A, 10, 2500 + (m % 7) * 10)));
    }

    [Fact]
    public void TheClockSetBack_StartsTheWindowAgain()
    {
        var w = new MemoryWatch();
        At(w, 0, (A, 10, 2000));
        for (int m = 10; m < 129; m++) At(w, m, (A, 10, 2000 + ((m - 10) * 9)));
        Assert.Empty(At(w, 60, (A, 10, 3500)));                          // set back: +1500 over the old lowest, but a new window
        for (int m = 61; m < 180; m++) Assert.Empty(At(w, m, (A, 10, 3500)));
    }

    [Fact]
    public void TheLimitComesFirst_AndACharacterIsToldOnceALook()
    {
        var w = new MemoryWatch();
        At(w, 0, (A, 10, 4000));
        for (int m = 10; m < 130; m++) At(w, m, (A, 10, 4000));
        var told = Assert.Single(At(w, 130, (A, 10, 6200)));             // above the limit and +2200 MB in the window
        Assert.Equal("6200 MB ≥ 6144 MB", told.Text);
    }

    private static int LowsCount(MemoryWatch w, string character)
    {
        var states = (System.Collections.IDictionary)typeof(MemoryWatch)
            .GetField("_states", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(w)!;
        var state = states[character]!;
        return ((System.Collections.IList)state.GetType().GetField("Lows")!.GetValue(state)!).Count;
    }

    [Fact]
    public void RealTimestamps_OffTheMinuteGrid_StillTellTheGrowth()
    {
        // Every 3 s from +7 s with a little jitter, as the polling timer delivers: no sample lands on a whole minute.
        var w = new MemoryWatch();
        var rnd = new Random(1);
        int told = 0; double first = -1;
        for (int i = 0; i < 150 * 20; i++)
        {
            double min = (7.37 + i * 3 + rnd.NextDouble() * 2) / 60.0;
            var r = At(w, min, (A, 10, 2000 + (long)(Math.Max(0, min - 10) * 9)));
            if (r.Count > 0) { told++; if (first < 0) first = min; }
        }
        Assert.InRange(first, 130, 135);                                 // 10 min loading + the 120 min window, not before
        Assert.Equal(1, told);                                           // then counted afresh: 20 more minutes is no growth
    }

    [Fact]
    public void ARelog_MidWindow_DoesNotCarryTheOldLows()
    {
        var w = new MemoryWatch();
        At(w, 0, (A, 10, 2000));
        for (int m = 10; m <= 125; m++) At(w, m, (A, 10, 2000));
        for (int m = 126; m <= 300; m++) Assert.Empty(At(w, m, (A, 11, 3300)));   // +1300 over the old process's low, flat in its own
    }

    [Fact]
    public void ABurstOfSamplesAtOneInstant_IsOneMinute()
    {
        var w = new MemoryWatch();
        At(w, 0, (A, 10, 2000));
        for (int i = 0; i < 1000; i++) At(w, 10, (A, 10, 2000 + i));
        Assert.Equal(1, LowsCount(w, A));
    }

    [Fact]
    public void TheLows_StayBounded_OverALongRun()
    {
        var w = new MemoryWatch();
        for (int i = 0; i < 700 * 20; i++) At(w, i * 3 / 60.0, (A, 10, 2000));
        Assert.InRange(LowsCount(w, A), 1, O.Minutes + 2);
    }
}
