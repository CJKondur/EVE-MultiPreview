using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>P90 (Plan 26): Stop used to wait for a task that was already complete, so on exit the reader could still
/// be in a listener while the ways, the history and the thumbnails were disposed under it. Stop now joins the reader's
/// thread for up to two seconds: long enough for a listener that is finishing, short enough that a stuck one cannot
/// hold the exit. The reader runs on the temp folders of a <see cref="GoldenLog"/> (EVE's real logs are never read) and
/// sits in a listener the test holds with an event, so nothing here sleeps; every wait has a bound and the held listener is let go in
/// <c>finally</c>.</summary>
public class ReaderStopTests
{
    private static readonly string Hit = LogFixtures.English.First(l => l.Shape == "combat.hit.in.player").Line;

    private static readonly TimeSpan Generous = TimeSpan.FromSeconds(20);

    /// <summary>Stop on a thread of its own, so the test can ask whether it has returned (Join with a bound).</summary>
    private static Thread StopOnAThread(LogMonitorService monitor)
    {
        var thread = new Thread(monitor.Stop) { IsBackground = true, Name = "StopUnderTest" };
        thread.Start();
        return thread;
    }

    /// <summary>A started reader whose listener (the alert) sits until <see cref="Release"/> is set.</summary>
    private sealed class StuckReader : IDisposable
    {
        public readonly GoldenLog Golden = new();
        public readonly ManualResetEventSlim Entered = new(false);
        public readonly ManualResetEventSlim Release = new(false);
        /// <summary>The listener came back: set after it was let go.</summary>
        public volatile bool Left;

        public StuckReader()
        {
            Golden.Monitor.AlertTriggered += (_, _, _) =>
            {
                Entered.Set();
                Release.Wait(TimeSpan.FromSeconds(30));
                Left = true;
            };
            Golden.Monitor.Start("", Golden.ChatFolder, Golden.GameFolder);
            Raise(Golden);
        }

        public void Dispose()
        {
            Release.Set();
            Golden.Dispose();
        }
    }

    /// <summary>Appends one alerting line to the game log the golden log made; the started reader finds it.</summary>
    private static void Raise(GoldenLog golden)
    {
        var log = Directory.GetFiles(golden.GameFolder, "*.txt").Single();
        File.AppendAllText(log, Hit + "\r\n", new UTF8Encoding(false));
    }

    /// <summary>A reader that is in a listener when Stop is called: Stop does not return before the reader has left
    /// it. Guard: Stop used to return at once (its task was always complete).</summary>
    [Fact]
    public void Stop_WaitsForTheReaderToLeaveItsListener_BeforeItReturns()
    {
        using var reader = new StuckReader();
        Assert.True(reader.Entered.Wait(Generous), "the reader reached the listener");
        var stop = StopOnAThread(reader.Golden.Monitor);
        try
        {
            Assert.False(stop.Join(TimeSpan.FromMilliseconds(500)), "Stop returned while the reader was still in a listener");
        }
        finally { reader.Release.Set(); }
        Assert.True(stop.Join(Generous), "Stop returned once the reader left");
        Assert.True(reader.Left, "the reader had left its listener when Stop returned");
    }

    /// <summary>A reader that never leaves: Stop gives up after its bound (two seconds), so an exit is held for that long
    /// at most. Guards both ways: a Stop that does not wait at all returns far under the bound; one that waits for good
    /// never returns.</summary>
    [Fact]
    public void Stop_GivesUpAfterItsBound_WhenTheReaderIsStuck()
    {
        using var reader = new StuckReader();
        Assert.True(reader.Entered.Wait(Generous), "the reader reached the listener");
        var clock = Stopwatch.StartNew();
        var stop = StopOnAThread(reader.Golden.Monitor);
        try
        {
            Assert.True(stop.Join(TimeSpan.FromSeconds(15)), "Stop hung on a stuck reader");
            clock.Stop();
            Assert.False(reader.Left, "the listener was still held");
            Assert.True(clock.Elapsed >= TimeSpan.FromSeconds(1.5), $"Stop returned after {clock.Elapsed}: it did not wait for the reader");
        }
        finally { reader.Release.Set(); }
    }

    /// <summary>The thread's lambda must not read <c>_cts</c> itself: a Stop right after Start clears <c>_cts</c> before the
    /// thread would run, and <c>_cts!.Token</c> then throws on a null. Start takes the token first and the loop gets that
    /// copy; and the thread waits for the whole async loop, which is what lets Stop's join cover pool-thread listeners.
    /// A race no timing here can show reliably, so the text is pinned.</summary>
    [Fact]
    public void Start_TakesTheTokenBeforeTheThreadRuns_AndTheThreadWaitsForTheWholeLoop()
    {
        var src = SourceText.Code("Services", "LogMonitorService.cs");
        Assert.Contains("var token = _cts.Token;", src);
        Assert.Contains("MonitorLoop(token).Wait()", src);
    }

    /// <summary>A monitor that was never started, or is stopped twice, returns at once, and one that was stopped can be
    /// started again and reads again.</summary>
    [Fact]
    public void Stop_WithoutAStart_AndTwice_Returns_AndTheMonitorStartsAgain()
    {
        using var golden = new GoldenLog();
        var raised = new SemaphoreSlim(0);
        golden.Monitor.AlertTriggered += (_, _, _) => raised.Release();
        golden.Monitor.Stop();                                           // never started
        golden.Monitor.Start("", golden.ChatFolder, golden.GameFolder);
        golden.Monitor.Stop();
        golden.Monitor.Stop();                                           // twice
        golden.Monitor.Start("", golden.ChatFolder, golden.GameFolder);  // and again
        Raise(golden);
        Assert.True(raised.Wait(Generous), "the restarted reader reads the new line");
    }
}
