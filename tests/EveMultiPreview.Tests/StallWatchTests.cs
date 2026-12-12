using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>The stall recorder (Logs/debug_stalls.log): it writes a line when the UI thread, the process, the input hooks or
/// an EVE client stop keeping up, says what was running, and writes nothing while all is well. Driven by hand here: a fake
/// clock, the UI thread's queue run when the test says, no threads.</summary>
[Collection("StallWatch")]   // Op and HookLag are static
public class StallWatchTests
{
    private long _clock;
    private readonly List<string> _lines = new();
    private readonly Queue<Action> _ui = new();

    private StallWatch Watch(Func<IReadOnlyList<StallWatch.ClientRef>>? clients = null, Func<IntPtr, bool>? hung = null)
    {
        var w = new StallWatch(a => _ui.Enqueue(a), _lines.Add, () => "clients 3", clients, hung, () => _clock);
        w.Start("test", threads: false);
        _lines.Clear();   // the session header
        return w;
    }

    private void RunUi() { while (_ui.Count > 0) _ui.Dequeue()(); }

    [Fact]
    public void AQuickAnswer_WritesNothing()
    {
        using var w = Watch();
        for (_clock = 0; _clock <= 2000; _clock += 100) { w.Tick(_clock); RunUi(); }
        Assert.Empty(_lines);
    }

    [Fact]
    public void ABlockedUiThread_IsWritten_WithWhatWasRunning()
    {
        using var w = Watch();
        w.Tick(_clock = 0);                       // ping sent
        using (StallWatch.Op("alert flash"))
            for (_clock = 100; _clock <= 600; _clock += 100) w.Tick(_clock);   // block seen at 300: the marker is taken then
        _clock = 650; RunUi();                     // the UI thread answers at last
        w.Tick(_clock = 700);
        var line = Assert.Single(_lines);
        Assert.Contains("UI thread blocked 650 ms while: alert flash", line);
        Assert.Contains("clients 3", line);
    }

    [Fact]
    public void ABlockWithNoMarker_SaysSo()
    {
        using var w = Watch();
        for (_clock = 0; _clock <= 400; _clock += 100) w.Tick(_clock);
        _clock = 450; RunUi();
        w.Tick(_clock = 500);
        Assert.Contains("nothing marked", Assert.Single(_lines));
    }

    [Fact]
    public void ABlockThatGoesOn_IsWrittenOnceWhileItLasts()
    {
        using var w = Watch();
        w.Tick(_clock = 0);
        for (_clock = 100; _clock <= 12_000; _clock += 100) w.Tick(_clock);
        Assert.Contains("STILL blocked", Assert.Single(_lines));
    }

    [Fact]
    public void TheWatchdogWakingLate_IsWritten()
    {
        using var w = Watch();
        w.Tick(_clock = 0); RunUi();
        w.Tick(_clock = 900); RunUi();             // 800 ms after the last tick + its 100 ms sleep
        Assert.Contains("woke 800 ms late", Assert.Single(_lines));
    }

    [Fact]
    public void AHookGettingInputLate_IsWritten_AndAnOnTimeOneIsNot()
    {
        using var w = Watch();
        StallWatch.HookLag(unchecked((uint)Environment.TickCount), mouse: false);   // on time
        w.Tick(_clock = 0); RunUi();
        Assert.Empty(_lines);
        StallWatch.HookLag(unchecked((uint)Environment.TickCount - 700), mouse: false);
        StallWatch.HookLag(unchecked((uint)Environment.TickCount - 400), mouse: true);
        w.Tick(_clock = 100); RunUi();
        Assert.Contains(_lines, l => l.Contains("keyboard hook got a keystroke") && l.Contains("ms late"));
        Assert.Contains(_lines, l => l.Contains("mouse hook got a mouse event"));
    }

    [Fact]
    public void AClientThatStopsAnswering_IsWrittenOnce_AndAgainWhenItAnswers()
    {
        bool hung = true;
        using var w = Watch(() => new[] { new StallWatch.ClientRef("Alpha", (IntPtr)7) }, _ => hung);
        w.Tick(_clock = 0); RunUi();               // the UI thread hands over the clients
        w.ProbeClients(_clock = 1000);
        w.ProbeClients(_clock = 2000);
        hung = false;
        w.ProbeClients(_clock = 3000);
        Assert.Equal(2, _lines.Count);
        Assert.Contains("client 'Alpha' is not responding", _lines[0]);
        Assert.Contains("client 'Alpha' responding again (hung for about 2000 ms", _lines[1]);
    }

    [Fact]
    public void AFloodOfLines_IsCappedPerMinute_AndTheRestCounted()
    {
        using var w = Watch();
        for (int i = 0; i < StallWatch.MaxLinesPerMinute + 10; i++) w.Tick(_clock += 400);   // every tick late (and one long UI block)
        Assert.Equal(StallWatch.MaxLinesPerMinute - 1, _lines.Count);   // the session header was the minute's first
        w.Tick(_clock = 60_000 * 5);
        Assert.Contains(_lines, l => l.Contains("11 more lines in the last minute were left out"));
    }

    [Fact]
    public void AnOpMarker_OffTheUiThread_DoesNothing()
    {
        using var w = Watch();
        // A plain thread, joined: the rest of the test must stay on this (the UI) thread, which an await would not promise.
        var worker = new Thread(() => { using (StallWatch.Op("worker")) { } });
        worker.Start();
        worker.Join();
        w.Tick(_clock = 0);
        using (StallWatch.Op("outer"))
        {
            using (StallWatch.Op("inner")) { }
            w.Tick(_clock = 300);                 // the outer marker is back once the inner ends
        }
        _clock = 400; RunUi();
        w.Tick(_clock = 500);
        Assert.Contains("while: outer", Assert.Single(_lines));
    }

    [Fact]
    public void WithRealThreads_ABlockOfTheUiThreadIsCaught()
    {
        // A real "UI thread" (its own queue loop) and the real watchdog thread on the real clock.
        var queue = new System.Collections.Concurrent.BlockingCollection<Action>();
        var lines = new System.Collections.Concurrent.ConcurrentQueue<string>();
        StallWatch? w = null;
        var ui = new Thread(() =>
        {
            w = new StallWatch(queue.Add, lines.Enqueue);
            w.Start("real threads");
            foreach (var a in queue.GetConsumingEnumerable()) a();
        }) { IsBackground = true };
        ui.Start();
        SpinWait.SpinUntil(() => w != null, 2000);
        Thread.Sleep(400);                                     // a few quick answers first
        queue.Add(() => { using (StallWatch.Op("test block")) Thread.Sleep(800); });
        Assert.True(SpinWait.SpinUntil(() => lines.Any(l => l.Contains("UI thread blocked")), 5000), string.Join("\n", lines));
        var line = lines.First(l => l.Contains("UI thread blocked"));
        Assert.Contains("while: test block", line);
        Assert.Contains("MultiPreview CPU", line);
        w!.Dispose();
        queue.CompleteAdding();
    }

    [Fact]
    public void TheHeader_NamesTheSettingsThatCostTheMost()
    {
        var s = new AppSettings();
        s.ManageAffinity = true;
        Assert.Contains("keep thumbnails above clients off", StallWatch.SettingsSummary(s));
        Assert.Contains("manage CPU affinity on", StallWatch.WindowsSettingsSummary(s));
        Assert.Contains("StallWatch.WindowsSettingsSummary(", SourceText.Code("App.xaml.cs"));
        Assert.DoesNotContain("WindowsSettingsSummary", SourceText.Code("Linux", "Program.cs"));
    }

    [Fact]
    public void TheLogs_GoInBugReports()
    {
        var names = BugReportSources.LogFileNames(new[] { StallWatch.LogName, StallWatch.OldLogName, "other.txt" });
        Assert.Equal(new[] { StallWatch.LogName, StallWatch.OldLogName }.OrderBy(n => n, StringComparer.Ordinal), names);
    }

    [Fact]
    public void BothAppsRunIt_AndTheHooksReportTheirLag()
    {
        var app = SourceText.Code("App.xaml.cs");
        Assert.Contains("StartStallWatch();", app);
        Assert.Contains("hung: ClientProbe.IsHung", app);
        Assert.Contains("_stallWatch?.Dispose();", app);
        var linux = SourceText.Code("Linux", "Program.cs");
        Assert.Contains("StartStallWatch();", linux);
        Assert.Contains("_stallWatch?.Dispose();", linux);
        Assert.Contains("StallWatch.cs", SourceText.Code("Linux", "SharedSources.props"));
        var hooks = SourceText.Code("Services", "HotkeyService.cs");
        Assert.Contains("StallWatch.HookLag(kb.time, mouse: false)", hooks);
        Assert.Contains("mouse: true)", hooks);
    }
}
