using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using static EveMultiPreview.Tests.Waits;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS batch 6, the shared piece: the further ways an alert reaches the player (spoken, as a Windows
/// notification, by an enlarged thumbnail) are told of an alert in one place, after every gate, and none of them
/// runs its device on the thread that raised the alert.</summary>
public class AlertWaysTests
{
    private static readonly DateTime Noon = new(2026, 10, 11, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>A way that can fail as a real one would: with what a dictionary keyed by the character says when it
    /// has no entry, so the character's name is in the exception's message.</summary>
    private sealed class Way : IAlertWay
    {
        public bool On = true;
        public bool Throws;
        public bool SwitchThrows;
        public Exception? Thrown;       // what Raised throws instead, when a test hands it one
        public int Asked;
        public readonly List<AlertNotice> Got = new();
        public bool IsOn(AppSettings s)
        {
            Asked++;
            if (SwitchThrows) throw new KeyNotFoundException("The given key 'Fixture Alpha' was not present in the dictionary.");
            return On;
        }
        public void Raised(AlertNotice notice, AppSettings s)
        {
            if (Thrown != null) throw Thrown;
            if (Throws) throw new KeyNotFoundException($"The given key '{notice.Character}' was not present in the dictionary.");
            Got.Add(notice);
        }
    }

    /// <summary>What a player has who switched none of the new ways on: nothing is asked, nothing is made.</summary>
    [Fact]
    public void WithNoWaySwitchedOn_NothingIsAsked()
    {
        var none = new AlertWays(utcNow: () => Noon);
        int front = 0;
        none.Raised(new AppSettings(), "Fixture Alpha", "attack", "critical", () => { front++; return false; });
        Assert.Equal(0, none.Count);
        Assert.False(none.AnyOn(new AppSettings()));

        var off = new Way { On = false };
        var ways = new AlertWays(utcNow: () => Noon);
        ways.Add(off);
        ways.Raised(new AppSettings(), "Fixture Alpha", "attack", "critical", () => { front++; return false; });
        Assert.Equal(0, front);                 // which window is in front was never asked
        Assert.Empty(off.Got);
        Assert.False(ways.AnyOn(new AppSettings()));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EachWayThatIsOn_GetsTheAlertOnce_WithWhetherItsClientIsInFront(bool inFront)
    {
        var a = new Way();
        var b = new Way { On = false };
        var c = new Way();
        var ways = new AlertWays(utcNow: () => Noon);
        ways.Add(a);
        ways.Add(b);
        ways.Add(c);
        int front = 0;
        ways.Raised(new AppSettings(), "Fixture Alpha", "warp_scramble", "critical", () => { front++; return inFront; });

        var expected = new AlertNotice(Noon, "Fixture Alpha", "warp_scramble", "critical", inFront);
        Assert.Equal(expected, Assert.Single(a.Got));
        Assert.Equal(expected, Assert.Single(c.Got));
        Assert.Empty(b.Got);
        Assert.Equal(1, front);                 // asked once for all of them
        Assert.Equal(3, ways.Count);
        Assert.True(ways.AnyOn(new AppSettings()));
    }

    /// <summary>A way that throws costs only itself: the others still get the alert, nothing leaves Raised as an
    /// exception (on the log reader's thread it would cost the rest of that line's events), and what it threw is
    /// reported: by its type (T1-m2; the test below says why not by its message).</summary>
    [Fact]
    public void AWayThatThrows_CostsOnlyItself_AndIsReported()
    {
        var failed = new List<Exception>();
        var bad = new Way { Throws = true };
        var good = new Way();
        var ways = new AlertWays(failed.Add, () => Noon);
        ways.Add(bad);
        ways.Add(good);
        ways.Raised(new AppSettings(), "Fixture Alpha", "attack", "critical", () => false);
        Assert.Single(good.Got);
        var reported = Assert.Single(failed);
        Assert.Contains(nameof(KeyNotFoundException), reported.Message);
        // RA-m3: and by which way it was (its class's name): with no message, that is the only locator the log has.
        Assert.Contains(" " + nameof(Way) + " ", reported.Message);

        // Neither does a failing "is that client in front", nor a reporter that throws itself.
        var silent = new AlertWays(_ => throw new InvalidOperationException("the reporter fails too"), () => Noon);
        silent.Add(new Way { Throws = true });
        silent.Raised(new AppSettings(), "Fixture Alpha", "attack", "critical", () => throw new InvalidOperationException("no window"));
    }

    /// <summary>T1-m2: App writes what it is told to error_log.txt, and players post that file in bug reports. An
    /// exception's message can hold a character's name, so a failure is reported by its type alone: no name reaches
    /// the file, and the same failure for 150 characters is one entry and not the session's hundred.</summary>
    [Fact]
    public void WhatAWayThrew_IsReportedByItsTypeAlone_SoNoNameReachesTheErrorLog()
    {
        var failed = new List<Exception>();
        var ways = new AlertWays(failed.Add, () => Noon);
        ways.Add(new Way { Throws = true });
        ways.Raised(new AppSettings(), "Fixture Alpha", "attack", "critical", () => false);
        var reported = Assert.Single(failed);
        Assert.Contains(nameof(KeyNotFoundException), reported.Message);
        Assert.DoesNotContain("Fixture", reported.ToString());      // not in its message, and in nothing it carries

        using var dir = new TempDir();
        var log = new ErrorLog(() => dir.File("error_log.txt"));
        var logged = new AlertWays(ex => log.Record(ex, "App", Noon), () => Noon);
        logged.Add(new Way { Throws = true });
        for (int i = 0; i < 150; i++) logged.Raised(new AppSettings(), "Fixture Pilot " + i, "attack", "critical", () => false);
        var text = File.ReadAllText(dir.File("error_log.txt"));
        Assert.DoesNotContain("Fixture", text);
        Assert.Contains(nameof(KeyNotFoundException), text);
        Assert.Equal(150, log.Count);                               // every failure is counted
        Assert.Equal(1, text.Split("App: ").Length - 1);            // and written once: it is one kind of failure
    }

    /// <summary>T1-m3: "is that client in front" is asked in a try of its own. When the question throws, it is
    /// reported once and answered "no", and every way is told: an alert told once too often is better than one that
    /// reaches nobody. (What each way then does with that "no" is the way's own: AlertWays.InFront says it.)</summary>
    [Fact]
    public void WhenAskingWhatIsInFrontThrows_ItIsReportedOnce_TakenAsNo_AndEveryWayIsTold()
    {
        var failed = new List<Exception>();
        var a = new Way();
        var b = new Way();
        var ways = new AlertWays(failed.Add, () => Noon);
        ways.Add(a);
        ways.Add(b);
        int front = 0;
        ways.Raised(new AppSettings(), "Fixture Alpha", "attack", "critical",
            () => { front++; throw new TimeoutException("no window for Fixture Alpha"); });

        var expected = new AlertNotice(Noon, "Fixture Alpha", "attack", "critical", false);
        Assert.Equal(expected, Assert.Single(a.Got));
        Assert.Equal(expected, Assert.Single(b.Got));
        Assert.Equal(1, front);
        var reported = Assert.Single(failed);
        Assert.Contains(nameof(TimeoutException), reported.Message);
        Assert.Contains("in front", reported.Message);              // RA-m3: it says that it was the question, not a way
        Assert.DoesNotContain("Fixture", reported.ToString());
    }

    /// <summary>RA-m1: a way that is not there (null) cannot throw out of Raised or AnyOn either: naming the way that
    /// failed must not fail itself. It is reported, and the ways behind it are still asked and told.</summary>
    [Fact]
    public void AWayThatIsNotThere_CostsOnlyItself_WhenAnAlertIsToldAndWhenAnyOnAsks()
    {
        var failed = new List<Exception>();
        var good = new Way();
        var ways = new AlertWays(failed.Add, () => Noon);
        ways.Add(null!);
        ways.Add(good);

        ways.Raised(new AppSettings(), "Fixture Alpha", "attack", "critical", () => false);
        Assert.Single(good.Got);
        Assert.Contains(nameof(NullReferenceException), Assert.Single(failed).Message);

        failed.Clear();
        Assert.True(ways.AnyOn(new AppSettings()));
        Assert.Contains(nameof(NullReferenceException), Assert.Single(failed).Message);
    }

    /// <summary>RA-m2: a wrapper's type says nothing (AggregateException, TargetInvocationException), and a
    /// COMException without its code does not say which error of Windows it was. The report names the type that was
    /// thrown, the type at its root and the root's error code, and it carries the stack of the original, which names
    /// methods and no player. Still no message of any of them.</summary>
    [Fact]
    public void WhatAWayThrew_IsReportedWithTheTypeAtItsRoot_ItsErrorCode_AndWhereItWasThrown()
    {
        var failed = new List<Exception>();
        var ways = new AlertWays(failed.Add, () => Noon);
        ways.Add(new Way
        {
            Thrown = new AggregateException("two things failed for Fixture Alpha",
                new COMException("Element not found: Fixture Alpha", unchecked((int)0x80070490))),
        });
        ways.Raised(new AppSettings(), "Fixture Alpha", "attack", "critical", () => false);
        var reported = Assert.Single(failed);
        Assert.Contains(nameof(AggregateException), reported.Message);
        Assert.Contains(nameof(COMException), reported.Message);
        Assert.Contains("0x80070490", reported.Message);
        Assert.Contains(nameof(AlertWaysTests) + "." + nameof(Way) + "." + nameof(Way.Raised), reported.StackTrace);
        Assert.DoesNotContain("Fixture", reported.ToString());
    }

    /// <summary>A way whose "am I switched on" throws costs only itself, when an alert is told and when AnyOn asks:
    /// it counts as off, the ways behind it are still asked and told, and it is reported by its type.</summary>
    [Fact]
    public void AWayWhoseSwitchThrows_CountsAsOff_AndTheOthersAreStillAskedAndTold()
    {
        var failed = new List<Exception>();
        var bad = new Way { SwitchThrows = true };
        var good = new Way();
        var ways = new AlertWays(failed.Add, () => Noon);
        ways.Add(bad);
        ways.Add(good);

        ways.Raised(new AppSettings(), "Fixture Alpha", "attack", "critical", () => false);
        Assert.Empty(bad.Got);
        Assert.Single(good.Got);
        var reported = Assert.Single(failed);
        Assert.Contains(nameof(KeyNotFoundException), reported.Message);
        Assert.DoesNotContain("Fixture", reported.ToString());

        failed.Clear();
        Assert.True(ways.AnyOn(new AppSettings()));         // the way behind it is on
        Assert.Contains(nameof(KeyNotFoundException), Assert.Single(failed).Message);
        good.On = false;
        Assert.False(ways.AnyOn(new AppSettings()));        // and with that one off, none is
    }

    /// <summary>T3-M11: a notice carries two times. TimeUtc is when the ways were told, which is after the toast and
    /// the sound and so after the window's thread got to them; RaisedUtc is when the alert was raised, the time its
    /// history entry keeps. Where the raiser hands no time on, both are the tell time, and the notice equals one
    /// made without it.</summary>
    [Fact]
    public void ANoticeToldLate_CarriesWhenTheAlertWasRaised_AndWhenTheWaysWereTold()
    {
        var way = new Way();
        var ways = new AlertWays(utcNow: () => Noon.AddSeconds(11));
        ways.Add(way);

        ways.Raised(new AppSettings(), "Fixture Alpha", "attack", "critical", () => false, Noon);
        var late = Assert.Single(way.Got);
        Assert.Equal((Noon.AddSeconds(11), Noon), (late.TimeUtc, late.RaisedUtc));

        ways.Raised(new AppSettings(), "Fixture Alpha", "attack", "critical", () => false);
        Assert.Equal((Noon.AddSeconds(11), Noon.AddSeconds(11)), (way.Got[1].TimeUtc, way.Got[1].RaisedUtc));
        Assert.Equal(new AlertNotice(Noon.AddSeconds(11), "Fixture Alpha", "attack", "critical", false), way.Got[1]);
        Assert.NotEqual(late, way.Got[1]);
    }

    /// <summary>RA-m4: an alert is never younger than its tell time. A raise time ahead of the tell time (the PC's
    /// clock stepped back between the two, or a caller handed a local time) is held to the tell time; an earlier one
    /// stays, whatever it is.</summary>
    [Fact]
    public void ARaiseTimeAheadOfTheTellTime_IsHeldToTheTellTime()
    {
        var way = new Way();
        var ways = new AlertWays(utcNow: () => Noon);
        ways.Add(way);
        var s = new AppSettings();
        ways.Raised(s, "Fixture Alpha", "attack", "critical", () => false, Noon.AddSeconds(9));     // the clock stepped back
        ways.Raised(s, "Fixture Alpha", "attack", "critical", () => false, DateTime.SpecifyKind(Noon.AddHours(2), DateTimeKind.Local));
        ways.Raised(s, "Fixture Alpha", "attack", "critical", () => false, Noon.AddSeconds(-3));    // the usual case: raised before told
        ways.Raised(s, "Fixture Alpha", "attack", "critical", () => false, default(DateTime));      // a time nobody set
        Assert.Equal(new[] { Noon, Noon, Noon.AddSeconds(-3) }, way.Got.Take(3).Select(n => n.RaisedUtc));
        Assert.All(way.Got, n => Assert.True(n.RaisedUtc <= n.TimeUtc));
        Assert.All(way.Got, n => Assert.Equal(Noon, n.TimeUtc));
    }

    /// <summary>"From which severity": 0 critical only, 1 critical and warning, 2 every severity. A number outside
    /// that is held to it, and a severity nobody knows is told by none of the new ways.</summary>
    [Theory]
    [InlineData(0, "critical", true)]
    [InlineData(0, "warning", false)]
    [InlineData(0, "info", false)]
    [InlineData(1, "critical", true)]
    [InlineData(1, "WARNING", true)]
    [InlineData(1, "info", false)]
    [InlineData(2, "info", true)]
    [InlineData(2, "no such severity", false)]
    [InlineData(2, null, false)]
    [InlineData(9, "info", true)]
    [InlineData(-3, "warning", false)]
    [InlineData(3, "no such severity", false)]      // a number above the range is held to "every severity", which
    [InlineData(9, null, false)]                    // is still not a severity nobody knows
    [InlineData(-3, "critical", true)]              // and one below it to "critical only", which critical still passes
    public void AWayReaches_FromTheSeverityThePlayerChose(int from, string? severity, bool reaches) =>
        Assert.Equal(reaches, AlertWays.Reaches(from, severity));

    // ── the dispatcher ───────────────────────────────────────────────────────

    private static List<string> Dispatched(out AlertOutcome outcome, string[]? active = null, bool muted = false, bool snoozed = false, bool hub = true)
    {
        var calls = new List<string>();
        var targets = new AlertTargets
        {
            ActiveCharacters = () => active ?? new[] { "Fixture Alpha" },
            IsMuted = _ => muted,
            IsSnoozed = (_, _) => snoozed,
            Flash = (who, severity, type) => calls.Add("flash"),
            Badge = (who, severity, type) => calls.Add("badge"),
            Unseen = (who, type, severity) => calls.Add("unseen"),
            Toast = (who, type, severity, _) => calls.Add("toast"),
            Sound = (who, type, severity) => calls.Add("sound"),
            Ways = (who, type, severity, raised) => calls.Add($"ways {who} {type} {severity}"),
        };
        outcome = AlertDispatcher.Dispatch(new AppSettings { AlertHubEnabled = hub }, targets, "Fixture Alpha", "attack", "critical");
        return calls;
    }

    [Fact]
    public void TheFurtherWays_AreToldLast_OfAnAlertThatWasShown()
    {
        var calls = Dispatched(out var outcome);
        Assert.Equal(AlertOutcome.Shown, outcome);
        Assert.Equal(new[] { "flash", "unseen", "badge", "toast", "sound", "ways Fixture Alpha attack critical" }, calls);
    }

    /// <summary>T1-m1: "an alert that was shown" is not only the outcome Shown. With the hub off, which is what a
    /// player has who never switched it on, there is no toast and the outcome is NoToast, and the ways are told all
    /// the same.</summary>
    [Fact]
    public void AnAlertWithoutAToast_ReachesTheFurtherWaysAllTheSame()
    {
        var calls = Dispatched(out var outcome, hub: false);
        Assert.Equal(AlertOutcome.NoToast, outcome);
        Assert.Equal(new[] { "flash", "unseen", "badge", "sound", "ways Fixture Alpha attack critical" }, calls);
    }

    /// <summary>T3-M11: the dispatcher hands the time an alert was raised on to the ways as it got it, and none
    /// where it got none ("Left behind" is raised and told on the window's thread in one go).</summary>
    [Fact]
    public void TheDispatcher_HandsTheTimeAnAlertWasRaised_OnToTheWays()
    {
        var got = new List<DateTime?>();
        var targets = new AlertTargets { ActiveCharacters = () => new[] { "Fixture Alpha" }, Ways = (_, _, _, raised) => got.Add(raised) };
        AlertDispatcher.Dispatch(new AppSettings(), targets, "Fixture Alpha", "attack", "critical", Noon);
        AlertDispatcher.Dispatch(new AppSettings(), targets, "Fixture Alpha", "attack", "critical");
        Assert.Equal(new DateTime?[] { Noon, null }, got);
    }

    /// <summary>Review Focus 1: an alert the player silenced reaches no new way, because the one call comes after
    /// every gate.</summary>
    [Theory]
    [InlineData("no client", AlertOutcome.NoWindow)]
    [InlineData("muted", AlertOutcome.Muted)]
    [InlineData("snoozed", AlertOutcome.Snoozed)]
    public void AnAlertThatWasNotShown_ReachesNoFurtherWay(string why, AlertOutcome expected)
    {
        var calls = Dispatched(out var outcome, active: why == "no client" ? new[] { "Fixture Bravo Two" } : null,
            muted: why == "muted", snoozed: why == "snoozed");
        Assert.Equal(expected, outcome);
        Assert.Empty(calls);
    }

    /// <summary>App hands every alert that got past the gates to its ways, with the question "is that client in
    /// front" as the badge asks it. Read, because App can't run in a test: the whole call, all three lines of it, so
    /// that nothing can stand before the question or behind it (a "!" before it would turn every answer round, and
    /// no other test would notice). T5-m2: the question is asked a moment after the alert was noted as unseen or
    /// seen, and the player may have switched away in between; an alert the attention table does not hold was seen
    /// as it arrived, so for the ways it counts as "in front" (no look would ever take its notification away).
    /// T3-M11: and with the time the alert was raised, which is the one the handler takes before the dispatch for
    /// the history entry.</summary>
    [Fact]
    public void App_HandsEveryShownAlertToItsWays()
    {
        var app = File.ReadAllText(RepoPaths.File("App.xaml.cs")).Replace("\r\n", "\n");
        Assert.Contains("private readonly AlertWays _alertWays = new(LogError);", app);
        Assert.Contains(
            "                Ways = (charName, alertType, severity, raisedUtc) => _alertWays.Raised(_settings.Settings, charName, alertType, severity,\n" +
            "                    () => ThumbnailManager.InFront(_thumbnailManager.GetHwndForCharacter(charName), EveMultiPreview.Interop.User32.GetForegroundWindow())\n" +
            "                        || !_thumbnailManager.Attention.Has(charName), raisedUtc,\n" +
            "                        clientGone: alertType == ClientWatch.ClosedEvent && ClientExits.IsClosing(_closingCharacter, charName)),\n", app);
        Assert.Contains(
            "                var raised = DateTime.UtcNow;\n" +
            "                var outcome = AlertDispatcher.Dispatch(_settings.Settings, alertTargets, charName, alertType, severity, raised, out bool soundHeld);\n", app);
    }

    // ── the pump ─────────────────────────────────────────────────────────────

    // T1-m5: every wait of a pump test is bounded (Waits.Within, Waits.Bound in TestHelpers.cs). A passing test never
    // waits for a time; only a pump that lost its idle signal, or ran its work inside Wake, meets the bound, and then
    // its test goes red there instead of hanging the whole run.

    /// <summary>T1-m4: the work never runs inside Wake, whatever thread wakes the pump (the log reader's is a pool
    /// thread, so "another thread" would promise too much). The work here waits for Wake to come back: inside Wake
    /// that could never happen, and its wait would run out.</summary>
    [Fact]
    public async Task ThePump_NeverRunsItsWorkInsideWake_AndOnlyWhenWoken()
    {
        using var wakeCameBack = new ManualResetEventSlim();
        int runs = 0;
        bool insideWake = false;
        var pump = new WorkPump(() =>
        {
            if (!wakeCameBack.Wait(Bound)) insideWake = true;
            runs++;
            return Task.CompletedTask;
        });
        await Within(pump.Idle);                // idle from the start, and nothing has run
        Assert.Equal(0, runs);
        pump.Wake();
        wakeCameBack.Set();
        await Within(pump.Idle);
        Assert.Equal(1, runs);
        Assert.False(insideWake, "the work ran inside Wake");
    }

    /// <summary>One piece of work at a time. A wake that comes while the work runs is not lost and starts no second
    /// run beside the first: the work runs once more when it has finished, however many wakes came.</summary>
    [Fact]
    public async Task AWakeWhileTheWorkRuns_RunsItOnceMore_NeverTwoAtOnce()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int runs = 0, atOnce = 0, most = 0;
        var pump = new WorkPump(async () =>
        {
            most = Math.Max(most, Interlocked.Increment(ref atOnce));
            if (Interlocked.Increment(ref runs) == 1)
            {
                started.SetResult();
                await gate.Task;
            }
            Interlocked.Decrement(ref atOnce);
        });
        pump.Wake();
        await Within(started.Task);             // the first run is inside the work now
        pump.Wake();
        pump.Wake();
        pump.Wake();
        Assert.Equal(1, Volatile.Read(ref runs));
        gate.SetResult();
        await Within(pump.Idle);
        Assert.Equal(2, runs);
        Assert.Equal(1, most);
    }

    /// <summary>What the work throws is reported by its type alone, as a way's failure is (T1-m2): the work speaks a
    /// character's name and shows it in a notification, so its exceptions can hold one.</summary>
    [Fact]
    public async Task WhatTheWorkThrows_IsReported_AndThePumpRunsAgain()
    {
        var failed = new List<Exception>();
        int runs = 0;
        var pump = new WorkPump(() => ++runs == 1 ? throw new KeyNotFoundException("no voice for Fixture Alpha") : Task.CompletedTask, failed.Add);
        pump.Wake();
        await Within(pump.Idle);
        var reported = Assert.Single(failed);
        Assert.Contains(nameof(KeyNotFoundException), reported.Message);
        Assert.DoesNotContain("Fixture", reported.ToString());
        pump.Wake();
        await Within(pump.Idle);
        Assert.Equal(2, runs);
        Assert.Single(failed);
    }

    /// <summary>RA-m2, for the pump: the report names the type at the root of what was thrown and its error code,
    /// and carries the stack of the original. No message.</summary>
    [Fact]
    public async Task WhatTheWorkThrew_IsReportedWithTheTypeAtItsRoot_ItsErrorCode_AndWhereItWasThrown()
    {
        var failed = new List<Exception>();
        var pump = new WorkPump(() => throw new InvalidCastException("no voice for Fixture Alpha",
            new COMException("the device of Fixture Alpha is gone", unchecked((int)0x8007001F))), failed.Add);
        pump.Wake();
        await Within(pump.Idle);
        var reported = Assert.Single(failed);
        Assert.Contains(nameof(InvalidCastException), reported.Message);
        Assert.Contains(nameof(COMException), reported.Message);
        Assert.Contains("0x8007001F", reported.Message);
        Assert.Contains(nameof(WhatTheWorkThrew_IsReportedWithTheTypeAtItsRoot_ItsErrorCode_AndWhereItWasThrown), reported.StackTrace);
        Assert.DoesNotContain("Fixture", reported.ToString());
    }

    /// <summary>A reporter that throws does not stop the pump. Without the pump's own try around the report the run
    /// would end there, still counted as running: never idle again, and no later wake would start anything.</summary>
    [Fact]
    public async Task AReporterThatThrows_DoesNotStopThePump()
    {
        int runs = 0;
        var pump = new WorkPump(() => ++runs == 1 ? throw new InvalidOperationException("the device failed") : Task.CompletedTask,
            _ => throw new InvalidOperationException("the reporter fails too"));
        pump.Wake();
        await Within(pump.Idle);
        pump.Wake();
        await Within(pump.Idle);
        Assert.Equal(2, runs);
    }

    [Fact]
    public async Task AfterStop_NothingIsStarted()
    {
        int runs = 0;
        var pump = new WorkPump(() => { runs++; return Task.CompletedTask; });
        pump.Stop();
        pump.Wake();
        await Within(pump.Idle);
        Assert.Equal(0, runs);
    }

    /// <summary>Stopped while the work runs: the run under way finishes by itself, and a wake that was waiting for
    /// it to finish starts nothing more. Neither does a wake that comes afterwards.</summary>
    [Fact]
    public async Task StoppedWhileTheWorkRuns_AWakeThatWaited_StartsNothingMore()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int runs = 0;
        var pump = new WorkPump(async () =>
        {
            if (Interlocked.Increment(ref runs) == 1)
            {
                started.SetResult();
                await gate.Task;
            }
        });
        pump.Wake();
        await Within(started.Task);             // the first run is inside the work now
        pump.Wake();                            // this wake waits for that run to end
        pump.Stop();
        gate.SetResult();
        await Within(pump.Idle);
        Assert.Equal(1, Volatile.Read(ref runs));
        pump.Wake();
        await Within(pump.Idle);
        Assert.Equal(1, Volatile.Read(ref runs));
    }
}
