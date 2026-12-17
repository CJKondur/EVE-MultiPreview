using System.IO;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>The log reader's clock for its quiet times, handed in (LogMonitorService.AlertClock): it stands still
/// until a test moves it. Time passes when a test says so, and the clock is set back or forward when a test says
/// so; the PC's own clock is never read.</summary>
public sealed class ReaderClock
{
    public DateTime UtcNow { get; private set; } = new(2026, 10, 25, 0, 30, 0, DateTimeKind.Utc);

    public ReaderClock(GoldenLog golden) => golden.Monitor.AlertClock = () => UtcNow;

    /// <summary>Time goes by.</summary>
    public void Pass(double seconds) => UtcNow += Exactly(seconds);

    /// <summary>The clock is SET, by so many seconds (back with a negative number): no time goes by.</summary>
    public void SetBy(double seconds) => UtcNow += Exactly(seconds);

    /// <summary>To the tick: 4.999 seconds and then 0.001 are five seconds, not a tick less.</summary>
    private static TimeSpan Exactly(double seconds) => TimeSpan.FromTicks((long)Math.Round(seconds * TimeSpan.TicksPerSecond));
}

/// <summary>RF-I1: the quiet time between two alerts of one character and event, and the clock it is counted by.
/// The reader noted the moment of an alert in LOCAL wall-clock time. When that clock steps back (daylight saving
/// time ends: 2026-10-25 in the EU, 2026-11-01 in the US; a time sync; a change by hand) the noted moment lay ahead
/// of "now", and that character's alert of that event stayed silent until the clock had caught up: up to an hour and
/// the quiet time, "Under attack" included. Now the moment is noted in UTC, which daylight saving time does not
/// move, and a moment that still lies ahead of now (the clock itself was set back) counts as past: when in doubt,
/// the player is told. Every line here is INVENTED, with placeholder names, in the shape of a real miss.</summary>
public class ReaderQuietTimeTests
{
    private static string Miss => $"[ {LogFixtures.Timestamp} ] (combat) Some Rat misses you completely - Some Weapon";

    private static readonly string[] UnderAttack = { "alert:attack:critical" };

    private static GoldenLog Reader(int quietSeconds, out ReaderClock clock)
    {
        var golden = new GoldenLog();
        golden.Monitor.SetCooldown(quietSeconds);
        clock = new ReaderClock(golden);
        return golden;
    }

    /// <summary>The story of the finding: an attack, the clock set back one hour, and an attack again six seconds
    /// later. It is told (it was silent for an hour and five seconds). From then on the quiet time counts from that
    /// alert, on the clock as it now is.</summary>
    [Fact]
    public void AfterTheClockIsSetBackAnHour_TheNextAttackIsTold_AndTheQuietTimeCountsFromIt()
    {
        using var golden = Reader(5, out var clock);
        Assert.Equal(UnderAttack, golden.Game(Miss));
        clock.SetBy(-3600);                                              // daylight saving time ends, as a clock set back shows it
        clock.Pass(6);
        Assert.Equal(UnderAttack, golden.Game(Miss));                    // told
        clock.Pass(2);
        Assert.Empty(golden.Game(Miss));                                 // two seconds after that alert: the ordinary quiet time
        clock.Pass(3);
        Assert.Equal(UnderAttack, golden.Game(Miss));                    // five seconds after it
    }

    /// <summary>A moment that lies ahead of now is no reason for silence, however near it is: a time sync that sets
    /// the clock back by two seconds right after an alert does not swallow the alert one second later. When in
    /// doubt, the player is told; the quiet time then counts from that alert.</summary>
    [Fact]
    public void AMomentThatLiesAheadOfNow_CountsAsPast_WhenInDoubtThePlayerIsTold()
    {
        using var golden = Reader(5, out var clock);
        Assert.Equal(UnderAttack, golden.Game(Miss));
        clock.SetBy(-2);
        clock.Pass(1);
        Assert.Equal(UnderAttack, golden.Game(Miss));                    // the noted moment is one second ahead: told
        clock.Pass(4.5);
        Assert.Empty(golden.Game(Miss));
        clock.Pass(0.5);
        Assert.Equal(UnderAttack, golden.Game(Miss));
    }

    /// <summary>The clock set forward (daylight saving time begins, as a clock set forward shows it): the next
    /// attack is told, as it always was.</summary>
    [Fact]
    public void AfterTheClockIsSetForward_TheNextAttackIsTold()
    {
        using var golden = Reader(5, out var clock);
        Assert.Equal(UnderAttack, golden.Game(Miss));
        clock.Pass(2);
        Assert.Empty(golden.Game(Miss));                                 // within the quiet time
        clock.SetBy(3600);
        Assert.Equal(UnderAttack, golden.Game(Miss));
    }

    /// <summary>The ordinary quiet time is what it was, to the moment: silent until the seconds are over, told when
    /// they are; and with no quiet time every line is told.</summary>
    [Theory]
    [InlineData(5)]
    [InlineData(30)]
    [InlineData(1)]
    public void TheOrdinaryQuietTime_IsUnchanged(int seconds)
    {
        using var golden = Reader(seconds, out var clock);
        Assert.Equal(UnderAttack, golden.Game(Miss));
        Assert.Empty(golden.Game(Miss));                                 // at once
        clock.Pass(seconds - 0.001);
        Assert.Empty(golden.Game(Miss));                                 // a moment before it is over
        clock.Pass(0.001);
        Assert.Equal(UnderAttack, golden.Game(Miss));                    // over
        Assert.Empty(golden.Game(Miss));                                 // and it counts from this alert again
        clock.Pass(seconds);
        Assert.Equal(UnderAttack, golden.Game(Miss));

        using var none = Reader(0, out _);
        Assert.Equal(UnderAttack, none.Game(Miss));
        Assert.Equal(UnderAttack, none.Game(Miss));                      // no quiet time: every line, also on a clock that stands still
    }

    /// <summary>IDEAS P88: an event that is off for the character's group is no alert, so it does not note the moment
    /// either. It used to: the gate was asked after the moment was noted, and an event switched back on inside the
    /// quiet time stayed silent until the time was over. The reader asks the gate (IsOnFor) with the character and
    /// the event, before the quiet time; a gate that says on changes nothing; no gate is the reader as it was.</summary>
    [Fact]
    public void AnEventThatIsOffForTheCharacter_UsesUpNoQuietTime_AndIsToldAtOnceWhenSwitchedBackOn()
    {
        using var golden = Reader(30, out var clock);
        bool on = false;
        var asked = new List<(string Character, string Event)>();
        golden.Monitor.IsOnFor = (character, type) => { asked.Add((character, type)); return on; };

        Assert.Empty(golden.Game(Miss));                                 // off for this character
        Assert.Empty(golden.Game(Miss));
        clock.Pass(5);
        Assert.Empty(golden.Game(Miss));
        Assert.Equal(new[] { (GoldenLog.Listener, "attack") }, asked.Distinct());

        on = true;                                                       // switched back on, well inside the 30 s
        Assert.Equal(UnderAttack, golden.Game(Miss));                    // told at once
        Assert.Empty(golden.Game(Miss));                                 // and from this alert the quiet time counts
        clock.Pass(29.999);
        Assert.Empty(golden.Game(Miss));
        clock.Pass(0.001);
        Assert.Equal(UnderAttack, golden.Game(Miss));

        golden.Monitor.IsOnFor = null;                                   // no gate: the reader as it was
        clock.Pass(30);
        Assert.Equal(UnderAttack, golden.Game(Miss));
    }

    /// <summary>App hands the reader the group gate (the very one the dispatcher asks), where the reader is made; and the
    /// reader asks it before the quiet time, in TriggerAlert: read from the source, since App is not built in a test.</summary>
    [Fact]
    public void App_HandsTheReaderTheGroupGate_AndTheRaiseAsksItBeforeTheQuietTime()
    {
        var app = SourceText.Code("App.xaml.cs");
        int made = app.IndexOf("_logMonitor = new LogMonitorService();", StringComparison.Ordinal);
        Assert.True(made > 0);
        Assert.Contains("_logMonitor.IsOnFor = _alertProfiles.IsOn;", app[made..(made + 400)]);

        var code = File.ReadAllText(RepoPaths.File("Services", "LogMonitorService.cs")).Replace("\r\n", "\n");
        var raise = code[code.IndexOf("    private void TriggerAlert(", StringComparison.Ordinal)..];
        Assert.Contains("    private bool GroupHasOn(string character, string alertType) => IsOnFor is not { } gate || gate(character, alertType);", code);
        int gate = raise.IndexOf("!GroupHasOn(character, alertType)", StringComparison.Ordinal);
        Assert.True(gate > 0, "the raise does not ask the group gate");
        Assert.True(gate < raise.IndexOf("_alertCooldowns.TryGetValue(key", StringComparison.Ordinal), "the gate is asked after the quiet time was looked at");
        Assert.True(gate < raise.IndexOf("_alertCooldowns[key] = now;", StringComparison.Ordinal), "the gate is asked after the moment was noted");
    }

    /// <summary>IDEAS P67: App hands the reader the reach gate beside the group gate, where the reader is made. Without it
    /// a muted, snoozed or window-less first reader claims a Once line again and no listener who can be told is told.</summary>
    [Fact]
    public void App_HandsTheReaderTheReachGate_WhereTheReaderIsMade()
    {
        var app = SourceText.Code("App.xaml.cs");
        int made = app.IndexOf("_logMonitor = new LogMonitorService();", StringComparison.Ordinal);
        Assert.True(made > 0);
        Assert.Contains("_logMonitor.CanReach = (who, type) => alertTargets == null || AlertDispatcher.CanReach(_settings.Settings, alertTargets, who, type);", app[made..(made + 500)]);
    }

    /// <summary>The reader's own clock, when no test hands one in, is UTC (only its kind is looked at here: no test
    /// decides anything by the PC's clock). And the raise takes its moment from that clock alone, once: read from
    /// the source, because the clock a test hands in can't show that the real one is not the local wall clock.</summary>
    [Fact]
    public void TheReadersOwnClock_IsUtc_AndTheRaiseAsksNoOtherClock()
    {
        using var monitor = new LogMonitorService();
        var own = monitor.AlertClock;
        Assert.Equal(DateTimeKind.Utc, own().Kind);
        monitor.AlertClock = null!;                                      // nothing instead of a clock changes nothing
        Assert.Same(own, monitor.AlertClock);

        var code = File.ReadAllText(RepoPaths.File("Services", "LogMonitorService.cs")).Replace("\r\n", "\n");
        Assert.Contains("    private Func<DateTime> _alertClock = () => DateTime.UtcNow;\n", code);
        int start = code.IndexOf("    private void TriggerAlert(", StringComparison.Ordinal);
        Assert.True(start > 0, "the reader has no TriggerAlert");
        var raise = code[start..code.IndexOf("\n    }\n", start, StringComparison.Ordinal)];
        Assert.Contains("        var now = _alertClock();\n", raise);
        Assert.Contains("            double elapsed = (now - lastTime).TotalSeconds;\n", raise);
        Assert.Contains("        _alertCooldowns[key] = now;\n", raise);
        Assert.DoesNotContain("DateTime.Now", raise);
        Assert.DoesNotContain("DateTime.UtcNow", raise);
        // Asked in the raise, by the jump that waits for Local (FX-m10, the test below): noted and counted; and by the two
        // combat events (IDEAS #27, #28), at a hit and at a repair, and by Logi idle (P109), at a hit, at a repair sent and at a repair line it cannot read;
        // and by the jam clock of the live-state reply (Plan 40), when a jam line arrives and when the reply asks what is left.
        Assert.Equal(10, code.Split("_alertClock()").Length - 1);
        Assert.Contains("                _pendingGameSystem[character] = (destSystem, _alertClock());\n", code);
        int flush = code.IndexOf("    private void FlushPendingGameSystems()", StringComparison.Ordinal);
        var wait = code[flush..code.IndexOf("\n    }\n", flush, StringComparison.Ordinal)];
        Assert.Contains("        var now = _alertClock();\n", wait);
        Assert.DoesNotContain("DateTime.Now", wait);
    }

    // ── FX-m10: a jump that waits for Local ──────────────────────────────────

    private static string Stamp => $"[ {LogFixtures.Timestamp} ] ";

    /// <summary>A jump in the game log, for a character whose Local chat log names systems, waits up to thirty
    /// seconds for Local to confirm (#98), and is then applied: the system changes, and that raises the alert of a
    /// system change and feeds "Left behind". The wait is counted by the alert clock.</summary>
    private static GoldenLog InTheTunnel(out ReaderClock clock, out List<string> moved)
    {
        var golden = new GoldenLog();
        clock = new ReaderClock(golden);
        var seen = moved = new List<string>();
        golden.Monitor.SystemChanged += (_, system) => seen.Add(system);
        golden.Chat(Stamp + "EVE System > Channel changed to Local : Jita");
        seen.Clear();
        Assert.Empty(golden.Game(Stamp + "(None) Jumping from Jita to Perimeter"));     // waits for Local
        return golden;
    }

    /// <summary>The reading thread applies a jump that waited enough (FlushPendingGameSystems, which PollOnce does
    /// not run): called here as the thread calls it.</summary>
    private static void Flush(GoldenLog golden) =>
        typeof(LogMonitorService).GetMethod("FlushPendingGameSystems", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(golden.Monitor, null);

    /// <summary>The ordinary wait is unchanged: not before thirty seconds, then once.</summary>
    [Fact]
    public void AJumpThatWaitsForLocal_IsAppliedAfterThirtySeconds()
    {
        using var golden = InTheTunnel(out var clock, out var moved);
        clock.Pass(29.999);
        Flush(golden);
        Assert.Empty(moved);
        clock.Pass(0.001);
        Flush(golden);
        Assert.Equal(new[] { "Perimeter" }, moved);
        Flush(golden);
        Assert.Equal(new[] { "Perimeter" }, moved);                      // once
    }

    /// <summary>The story of FX-m10: the jump, then the clock set back one hour. On the local wall clock the jump
    /// waited until the clock had caught up, an hour and thirty seconds, and the system change and its alert with it.
    /// A jump noted ahead of now has waited enough. Set forward, it is applied too.</summary>
    [Fact]
    public void AfterTheClockIsSetBack_AJumpThatWaitsForLocal_IsAppliedAtOnce_AndSetForwardToo()
    {
        using (var golden = InTheTunnel(out var clock, out var moved))
        {
            clock.SetBy(-3600);
            clock.Pass(1);
            Flush(golden);
            Assert.Equal(new[] { "Perimeter" }, moved);
        }
        using (var golden = InTheTunnel(out var clock, out var moved))
        {
            clock.SetBy(-0.001);                                         // the least step back
            Flush(golden);
            Assert.Equal(new[] { "Perimeter" }, moved);
        }
        using (var golden = InTheTunnel(out var clock, out var moved))
        {
            clock.SetBy(3600);
            Flush(golden);
            Assert.Equal(new[] { "Perimeter" }, moved);
        }
    }
}
