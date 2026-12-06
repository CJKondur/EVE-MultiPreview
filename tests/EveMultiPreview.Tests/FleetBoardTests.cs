using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using EveMultiPreview.Services;
using EveMultiPreview.Views;
using Button = System.Windows.Controls.Button;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #18 (Plan 23, Task 6): the fleet board. The rows are pure (known numbers, the default order, every sort, the
/// streamer mask, a clock that was set back), the gathering of the inputs and the snapshot of the characters run on fakes, the
/// window is shown off-screen, and the tray and App wiring is pinned. Every character is "Fixture ..."; no clock is the PC's; no
/// name reaches a log.</summary>
public class FleetBoardTests
{
    private const string A = "Fixture Alpha", B = "Fixture Bravo", C = "Fixture Charlie";
    private static readonly DateTime Now = new(2026, 10, 20, 12, 0, 0, DateTimeKind.Utc);

    private sealed class Invariant : IDisposable
    {
        private readonly CultureInfo _before = CultureInfo.CurrentCulture;
        public Invariant() => CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        public void Dispose() => CultureInfo.CurrentCulture = _before;
    }

    private sealed class Mode : IDisposable
    {
        public bool On;
        public Mode(bool on = false) { StreamerMask.Reset(); On = on; StreamerMask.Follow(() => On); }
        public void Dispose() => StreamerMask.Reset();
    }

    private static ProcessMonitorService.ProcessStats Stats(double cpu, long ram) => new(cpu, ram, 0);

    private static AlertHistoryEntry Alert(string who, double secondsAgo, AlertOutcome outcome = AlertOutcome.Shown) =>
        AlertHistory.Entry(Now.AddSeconds(-secondsAgo), who, "attack", "critical", "Jita", outcome);

    private static AlertHistoryEntry[] Al(params AlertHistoryEntry[] alerts) => alerts;

    private static FleetBoardInput Input(string name, string system = "Jita", double? inSystemMinutes = 20, double sessionSeconds = 3600,
        ProcessMonitorService.ProcessStats? stats = null, AlertHistoryEntry[]? alerts = null, bool approximate = false) =>
        new(name, system, inSystemMinutes is { } m ? Now.AddMinutes(-m) : null, Now.AddSeconds(-sessionSeconds), stats, alerts ?? Array.Empty<AlertHistoryEntry>(), approximate);

    private static IReadOnlyList<FleetBoardRow> Build(IReadOnlyList<FleetBoardInput> inputs, Func<string, string>? mask = null, Func<string, string>? maskSystem = null) =>
        FleetBoardRows.Build(inputs, Now, mask ?? (s => s), maskSystem);

    // ── the rows ─────────────────────────────────────────────

    [Fact]
    public void ARow_HasTheKnownNumbers_AgesCountsAndTimes()
    {
        using var _ = new Invariant();
        var row = Build(new[]
        {
            Input(A, "Jita", inSystemMinutes: 20, sessionSeconds: 2 * 3600 + 5 * 60 + 33, stats: Stats(12.34, 1234),
                alerts: Al(Alert(A, 45 * 60), Alert(A, 30), Alert(A, 5 * 60))),
        }).Single();

        Assert.Equal((A, "Jita"), (row.Name, row.System));
        Assert.Equal(3, row.Alerts);                                                  // every alert the history holds for it: since the app started
        Assert.Equal(TimeSpan.FromSeconds(30), row.LastAlertAge);                     // the newest of the three, whatever the order given
        Assert.Equal(AlertAge.Text(TimeSpan.FromSeconds(30)), row.LastAlertText);
        Assert.Equal(TimeSpan.FromSeconds(2 * 3600 + 5 * 60 + 33), row.Session);
        Assert.Equal("2:05:33", row.SessionText);
        Assert.Equal(Now.AddMinutes(-20), row.SinceUtc);
        Assert.Equal(AlertAge.Text(TimeSpan.FromMinutes(20)), row.SinceTip);          // the cell says the clock time, the tip says how long
        Assert.False(string.IsNullOrWhiteSpace(row.SinceText));
        Assert.Equal((12.34, 1234L), (row.Cpu, row.RamMB));                           // the stats are taken as the monitor measured them
        Assert.Equal("12.3%", row.CpuText);
        Assert.Equal("1,234 MB", row.RamText);
    }

    [Fact]
    public void EveryAlertInTheHistory_IsCounted_WhateverBecameOfIt()
    {
        // A muted or snoozed alert is an alert the character got (the history keeps it with its outcome); the board counts them all.
        var all = Al(Alert(A, 600), Alert(A, 5, AlertOutcome.Muted), Alert(A, 300, AlertOutcome.Snoozed), Alert(A, 200, AlertOutcome.NoToast), Alert(A, 100, AlertOutcome.NoWindow));
        var viaBuild = Build(new[] { Input(A, alerts: all) }).Single();
        Assert.Equal(5, viaBuild.Alerts);
        Assert.Equal(TimeSpan.FromSeconds(5), viaBuild.LastAlertAge);                  // the newest is a muted one, and it is the last alert

        var viaGather = FleetBoardRows.Gather(new[] { new CharacterSnapshot(A, Now.AddHours(-1), 0) }, all, _ => null, _ => null, _ => null);
        Assert.Equal(5, viaGather.Single().Alerts.Count);
        Assert.Equal(5, Build(viaGather).Single().Alerts);
    }

    [Fact]
    public void TheTimeOfTheStartUpSystem_IsMarkedApproximate_AndALiveJumpsTimeIsNot()
    {
        using var _ = new Invariant();
        var en = SurfaceHarness.Catalog("en");
        var live = Build(new[] { Input(A, inSystemMinutes: 20) }).Single();
        var estimate = Build(new[] { Input(A, inSystemMinutes: 20, approximate: true) }).Single();

        Assert.DoesNotContain(FleetBoardRows.ApproximateMark, live.SinceText);          // seen arriving: exact, as before
        Assert.Equal(AlertAge.Text(TimeSpan.FromMinutes(20)), live.SinceTip);
        Assert.Equal(FleetBoardRows.ApproximateMark + live.SinceText, estimate.SinceText);   // the same clock time, marked
        Assert.Equal(live.SinceUtc, estimate.SinceUtc);                                 // the data is kept: sorting and the age stay what they were
        Assert.Equal(string.Format(en["L.Fleet.Tip.SinceApprox"], AlertAge.Text(TimeSpan.FromMinutes(20))), estimate.SinceTip);
        Assert.NotEqual(live.SinceTip, estimate.SinceTip);
        var none = Build(new[] { Input(A, inSystemMinutes: null, approximate: true) }).Single();
        Assert.Equal((FleetBoardRows.Missing, ""), (none.SinceText, none.SinceTip));    // no time known: nothing to mark
    }

    [Fact]
    public void Gather_PassesOnWhichStartUpTimesAreEstimates_AndAsksNothingOfAnOlderCaller()
    {
        var chars = new[] { new CharacterSnapshot(A, Now.AddHours(-1), 0), new CharacterSnapshot(B, Now.AddHours(-1), 0) };
        var inputs = FleetBoardRows.Gather(chars, Array.Empty<AlertHistoryEntry>(), _ => "Jita", _ => Now.AddMinutes(-3), _ => null, name => name == A);
        Assert.Equal(new[] { true, false }, inputs.Select(i => i.SinceApproximate));
        var plain = FleetBoardRows.Gather(chars, Array.Empty<AlertHistoryEntry>(), _ => "Jita", _ => Now.AddMinutes(-3), _ => null);
        Assert.All(plain, i => Assert.False(i.SinceApproximate));
    }

    [Fact]
    public void TheLogMonitor_CallsTheStartUpTime_AnEstimate_UntilItSeesAJumpItself()
    {
        var stamp = $"[ {LogFixtures.Timestamp} ] ";
        var systems = LogFixtures.Pool["system"];
        using var golden = new GoldenLog(chatBefore: new[] { stamp + "EVE System > Channel changed to Local : " + systems[0] });
        var monitor = golden.Monitor;

        Assert.Equal(systems[0], monitor.GetCharacterSystem(GoldenLog.Listener));       // found in the Local log at start-up
        Assert.NotNull(monitor.GetSystemSinceUtc(GoldenLog.Listener));                  // with the log's last-write time
        Assert.True(monitor.IsSystemSinceApproximate(GoldenLog.Listener));
        Assert.False(monitor.IsSystemSinceApproximate("Fixture Nobody"));

        golden.Chat(stamp + "EVE System > Channel changed to Local : " + systems[1]);   // a jump read live
        Assert.Equal(systems[1], monitor.GetCharacterSystem(GoldenLog.Listener));
        Assert.False(monitor.IsSystemSinceApproximate(GoldenLog.Listener));              // the moment is the monitor's own now
    }

    [Fact]
    public void TwoWindowsUnderOneName_AreOneRow_TheNewerSession()
    {
        var older = Input(A, "Jita", sessionSeconds: 7200);
        var newer = Input("FIXTURE ALPHA", "Amarr", sessionSeconds: 60);                // the same character, in another letter case
        foreach (var inputs in new[] { new[] { older, newer, Input(B) }, new[] { newer, older, Input(B) } })
        {
            var rows = Build(inputs);
            Assert.Equal(2, rows.Count);
            Assert.Equal("Amarr", rows.Single(r => r.Name.Equals(A, StringComparison.OrdinalIgnoreCase)).System);   // whatever the order given
        }
    }

    [Fact]
    public void ASessionOverADay_CountsHoursPastTwentyFour()
    {
        var row = Build(new[] { Input(A, sessionSeconds: 26 * 3600 + 1) }).Single();
        Assert.Equal("26:00:01", row.SessionText);
    }

    [Fact]
    public void WhatIsNotKnown_ShowsADash_AndSortsAsMissing()
    {
        var dash = FleetBoardRows.Missing;
        var row = Build(new[] { Input(A, system: "", inSystemMinutes: null, stats: null) }).Single();   // no system, no process reading, no alerts
        Assert.Equal(dash, row.System);
        Assert.Equal(dash, row.SinceText);
        Assert.Equal("", row.SinceTip);
        Assert.Equal(dash, row.LastAlertText);
        Assert.Equal(dash, row.CpuText);
        Assert.Equal(dash, row.RamText);
        Assert.Equal(0, row.Alerts);                                                   // none is a count of nothing, not a dash
        Assert.Null(row.LastAlertAge);
        Assert.Null(row.Cpu);
        Assert.Null(row.RamMB);
        Assert.Null(row.SinceUtc);
        Assert.Equal("0:59:59", Build(new[] { Input(A, sessionSeconds: 3599) }).Single().SessionText);
    }

    [Fact]
    public void TheDefaultOrder_IsByTheNameAsShown_LetterCaseAside_NotByTheOrderGiven()
    {
        var rows = Build(new[] { Input(C), Input("fixture alpha 2"), Input(A), Input(B) });
        Assert.Equal(new[] { A, "fixture alpha 2", B, C }, rows.Select(r => r.Name));
    }

    [Fact]
    public void ABackwardsClock_CostsNothingAndNeverGoesNegative()
    {
        var row = Build(new[] { Input(A, inSystemMinutes: -5, sessionSeconds: -90, alerts: Al(Alert(A, -60))) }).Single();   // all three "in the future"
        Assert.Equal(TimeSpan.Zero, row.Session);
        Assert.Equal("0:00:00", row.SessionText);
        Assert.Equal(TimeSpan.Zero, row.LastAlertAge);
        Assert.Equal(AlertAge.Text(TimeSpan.Zero), row.LastAlertText);                 // "now"
        Assert.Equal(AlertAge.Text(TimeSpan.Zero), row.SinceTip);
    }

    [Fact]
    public void TheStreamerMask_IsAppliedToTheNamesAndTheSystems_AndTheRealOnesAppearNowhere()
    {
        using var mode = new Mode(on: true);
        var rows = FleetBoardRows.Build(
            new[] { Input(B, "Amarr", stats: Stats(1, 2), alerts: Al(Alert(B, 10))), Input(A, "Jita", stats: Stats(3, 4), alerts: Al(Alert(A, 20))) },
            Now, n => StreamerMask.Name(StreamerKind.Character, n), s => StreamerMask.Name(StreamerKind.System, s));
        Assert.Equal(new[] { "Client 1", "Client 2" }, rows.Select(r => r.Name).OrderBy(n => n));
        Assert.All(rows, r => Assert.Equal("", r.System));                             // a system is hidden in streamer mode
        var everything = string.Join("|", rows.Select(r => string.Join(",", r.Name, r.System, r.SinceText, r.SinceTip, r.SessionText, r.LastAlertText, r.CpuText, r.RamText)));
        Assert.DoesNotContain("Fixture", everything);
        Assert.DoesNotContain("Amarr", everything);
        Assert.DoesNotContain("Jita", everything);
    }

    [Fact]
    public void WithOneMask_ItCoversTheSystemToo_AndWithTwoEachDoesItsOwn()
    {
        var one = FleetBoardRows.Build(new[] { Input(A, "Jita") }, Now, s => s.ToUpperInvariant()).Single();
        Assert.Equal(("FIXTURE ALPHA", "JITA"), (one.Name, one.System));
        var two = FleetBoardRows.Build(new[] { Input(A, "Jita") }, Now, s => "n:" + s, s => "s:" + s).Single();
        Assert.Equal(("n:" + A, "s:Jita"), (two.Name, two.System));
        var unknown = FleetBoardRows.Build(new[] { Input(A, "") }, Now, s => "masked").Single();
        Assert.Equal(FleetBoardRows.Missing, unknown.System);                           // nothing known is not masked into a name
    }

    [Fact]
    public void TheDefaultOrder_FollowsTheMaskedNames()
    {
        using var mode = new Mode(on: true);
        StreamerMask.Name(StreamerKind.Character, C);                                  // seen first: Client 1
        StreamerMask.Name(StreamerKind.Character, B);                                  // then Client 2
        StreamerMask.Name(StreamerKind.Character, A);                                  // then Client 3
        var rows = FleetBoardRows.Build(new[] { Input(A), Input(B), Input(C) }, Now, n => StreamerMask.Name(StreamerKind.Character, n));
        Assert.Equal(new[] { "Client 1", "Client 2", "Client 3" }, rows.Select(r => r.Name));   // the order on screen, not the real names'
    }

    // ── the sort ─────────────────────────────────────────────

    private static IReadOnlyList<FleetBoardRow> Fleet() => Build(new[]
    {
        // name, system, minutes in system, session seconds, stats, alerts
        Input(A, "Jita", 10, 7200, Stats(5, 900), Al(Alert(A, 600), Alert(A, 900))),                 // 2 alerts, newest 10 min
        Input(B, "Amarr", 30, 3600, Stats(50, 400), Al(Alert(B, 30))),                                // 1 alert, newest 30 s
        Input(C, "", null, 600, null),                                                            // nothing known, no alerts
    });

    private static string Order(IEnumerable<FleetBoardRow> rows) => string.Join(" ", rows.Select(r => r.Name.Split(' ')[1][0]));

    [Theory]
    [InlineData(FleetBoardColumn.Name, false, "A B C")]
    [InlineData(FleetBoardColumn.Name, true, "C B A")]
    [InlineData(FleetBoardColumn.System, false, "B A C")]          // Amarr, Jita, then the unknown
    [InlineData(FleetBoardColumn.System, true, "A B C")]           // the unknown is last both ways
    [InlineData(FleetBoardColumn.Since, false, "B A C")]           // the longest in the system (the oldest) first
    [InlineData(FleetBoardColumn.Since, true, "A B C")]
    [InlineData(FleetBoardColumn.Session, false, "C B A")]
    [InlineData(FleetBoardColumn.Session, true, "A B C")]
    [InlineData(FleetBoardColumn.LastAlert, false, "B A C")]       // the most recent alert (the youngest age) first, none last
    [InlineData(FleetBoardColumn.LastAlert, true, "A B C")]
    [InlineData(FleetBoardColumn.Alerts, false, "C B A")]
    [InlineData(FleetBoardColumn.Alerts, true, "A B C")]
    [InlineData(FleetBoardColumn.Cpu, false, "A B C")]
    [InlineData(FleetBoardColumn.Cpu, true, "B A C")]
    [InlineData(FleetBoardColumn.Ram, false, "B A C")]
    [InlineData(FleetBoardColumn.Ram, true, "A B C")]
    public void EveryColumn_SortsByItsNumber_NotByItsText_WithTheMissingAlwaysLast(FleetBoardColumn column, bool descending, string expected)
    {
        var sorted = FleetBoardRows.Sort(Fleet(), column, descending);
        Assert.Equal(expected, Order(sorted));
    }

    [Fact]
    public void ASortWithTies_FallsBackToTheNameAndKeepsEveryRow()
    {
        var rows = Build(new[] { Input(C, stats: Stats(7, 10)), Input(A, stats: Stats(7, 10)), Input(B, stats: Stats(7, 10)) });
        Assert.Equal("A B C", Order(FleetBoardRows.Sort(rows, FleetBoardColumn.Cpu, descending: false)));
        Assert.Equal("A B C", Order(FleetBoardRows.Sort(rows, FleetBoardColumn.Cpu, descending: true)));   // a tie does not flip with the direction
        Assert.Equal(3, FleetBoardRows.Sort(rows, FleetBoardColumn.Ram, true).Count);
        Assert.Empty(FleetBoardRows.Sort(Array.Empty<FleetBoardRow>(), FleetBoardColumn.Cpu, true));
    }

    [Fact]
    public void ANumberSort_IsNotTheTextSort()
    {
        // As text "1,000" sorts before "999"; as numbers it does not. The sort reads the numbers.
        var rows = Build(new[] { Input(A, stats: Stats(10, 999)), Input(B, stats: Stats(9, 1000)) });
        Assert.Equal("A B", Order(FleetBoardRows.Sort(rows, FleetBoardColumn.Ram, descending: false)));
        Assert.Equal("B A", Order(FleetBoardRows.Sort(rows, FleetBoardColumn.Cpu, descending: false)));
    }

    // ── gathering the inputs ─────────────────────────────────

    [Fact]
    public void Gather_JoinsTheCharactersWithTheirSystemTimeProcessAndOwnAlertsOnly()
    {
        var chars = new[] { new CharacterSnapshot(A, Now.AddHours(-1), 4242), new CharacterSnapshot(B, Now.AddHours(-2), 0) };
        var stats = new List<int>();
        var inputs = FleetBoardRows.Gather(chars,
            new[] { Alert(A, 5), Alert("FIXTURE ALPHA", 6), Alert(B, 7), Alert("Fixture Elsewhere", 8) },
            name => name == A ? "Jita" : null,
            name => name == A ? Now.AddMinutes(-3) : null,
            pid => { stats.Add(pid); return Stats(1, 2); });

        Assert.Equal(2, inputs.Count);
        Assert.Equal((A, "Jita", Now.AddMinutes(-3), Now.AddHours(-1)), (inputs[0].Name, inputs[0].System, inputs[0].SystemSinceUtc, inputs[0].SessionStart));
        Assert.Equal(2, inputs[0].Alerts.Count);                                        // its own, in any letter case: not B's, not a stranger's
        Assert.Single(inputs[1].Alerts);
        Assert.Equal("", inputs[1].System);                                             // no system known: empty
        Assert.Null(inputs[1].SystemSinceUtc);
        Assert.NotNull(inputs[0].Stats);
        Assert.Null(inputs[1].Stats);                                                   // no process: the monitor is not even asked
        Assert.Equal(new[] { 4242 }, stats);
    }

    // ── the snapshot of the characters ───────────────────────

    [Fact]
    public void SnapshotCharacters_ListsTheLoggedInCharacters_WithTheirSessionStartAndProcess() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        using var form = new System.Windows.Forms.Form();                              // a real window of this process: its owner is this process
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service);
        var before = DateTime.UtcNow;
        using var a = Thumb(form.Handle, A);
        using var b = Thumb((IntPtr)1002, B);
        using var login = Thumb((IntPtr)1003, "EVE");                                  // a login screen is nobody
        using var blank = Thumb((IntPtr)1004, " ");
        var after = DateTime.UtcNow;
        try
        {
            var mains = (ConcurrentDictionary<IntPtr, ThumbnailWindow>)typeof(ThumbnailManager)
                .GetField("_thumbnails", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(manager)!;
            mains[form.Handle] = a; mains[(IntPtr)1002] = b; mains[(IntPtr)1003] = login; mains[(IntPtr)1004] = blank;

            var snapshot = manager.SnapshotCharacters();

            Assert.Equal(new[] { A, B }, snapshot.Select(s => s.Name).OrderBy(n => n));
            var first = snapshot.Single(s => s.Name == A);
            Assert.Equal(Environment.ProcessId, first.ProcessId);                       // the process that owns the client's window
            Assert.InRange(first.SessionStartUtc, before, after);
            Assert.Equal(DateTimeKind.Utc, first.SessionStartUtc.Kind);
            Assert.Equal(0, snapshot.Single(s => s.Name == B).ProcessId);               // no such window: no process, not a wrong one
            mains.TryRemove((IntPtr)1002, out _);
            Assert.Equal(2, snapshot.Count);                                            // a copy: a thumbnail closing later does not change it
        }
        finally { t.Service.Dispose(); }
    });

    private static ThumbnailWindow Thumb(IntPtr hwnd, string who)
    {
        var thumb = new ThumbnailWindow();
        thumb.Initialize(hwnd, who, 200, 120, -20000, -20000);
        return thumb;
    }

    // ── the window ───────────────────────────────────────────

    private static FleetBoardWindow Open(SurfaceHarness h, Func<IReadOnlyList<FleetBoardInput>> inputs) =>
        h.Show(new FleetBoardWindow(new FleetBoardActions { Inputs = inputs, NowUtc = () => Now }));

    [Fact]
    public void TheWindow_ShowsOneRowPerCharacter_InTheDefaultOrder_AndFollowsTheInputsAtEachRefresh() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        using var _ = new Invariant();
        var inputs = new List<FleetBoardInput> { Input(B, "Amarr", stats: Stats(50, 400), alerts: Al(Alert(B, 30))), Input(A, "Jita", stats: Stats(5, 900)) };
        var w = Open(h, () => inputs);

        Assert.Equal(new[] { A, B }, w.Rows.Select(r => r.Name));
        Assert.Equal("", w.EmptyText);                                                  // rows: no hint
        Assert.Equal(new[] { "Jita", "Amarr" }, w.Rows.Select(r => r.System));
        Assert.Equal(new[] { 0, 1 }, w.Rows.Select(r => r.Alerts));

        inputs.Add(Input(C, "Dodixie"));                                                // a client opens
        inputs.RemoveAt(0);                                                             // and one closes
        w.Refresh();
        Assert.Equal(new[] { A, C }, w.Rows.Select(r => r.Name));

        inputs.Clear();
        w.Refresh();
        Assert.Empty(w.Rows);
        Assert.Equal(SurfaceHarness.Catalog("en")["L.Fleet.Empty"], w.EmptyText);
        w.Close();
    });

    [Fact]
    public void ClickingAHeader_SortsByThatColumn_ASecondClickReverses_AndTheSortSurvivesARefresh() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var inputs = new List<FleetBoardInput>
        {
            Input(A, "Jita", stats: Stats(5, 900)), Input(B, "Amarr", stats: Stats(50, 400)), Input(C, "Dodixie", stats: Stats(20, 100)),
        };
        var w = Open(h, () => inputs);
        Assert.Equal((FleetBoardColumn.Name, false), (w.SortColumn, w.Descending));

        w.SortBy(FleetBoardColumn.Cpu);                                                 // a click on the CPU header
        Assert.Equal((FleetBoardColumn.Cpu, false), (w.SortColumn, w.Descending));
        Assert.Equal("A C B", Order(w.Rows));
        w.SortBy(FleetBoardColumn.Cpu);                                                 // the same header again
        Assert.True(w.Descending);
        Assert.Equal("B C A", Order(w.Rows));
        w.Refresh();                                                                    // the next second: the order stays
        Assert.Equal("B C A", Order(w.Rows));
        inputs[0] = Input(A, "Jita", stats: Stats(99, 900));                            // a number moves: the row moves with it
        w.Refresh();
        Assert.Equal("A B C", Order(w.Rows));
        w.SortBy(FleetBoardColumn.Ram);                                                 // another header starts at ascending
        Assert.Equal((FleetBoardColumn.Ram, false), (w.SortColumn, w.Descending));
        Assert.Equal("C B A", Order(w.Rows));
        w.Close();
    });

    [Fact]
    public void ARealClickOnAHeader_ReachesTheSameSort_AndMarksTheColumnWithItsArrow() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var en = SurfaceHarness.Catalog("en");
        var inputs = new[] { Input(A, stats: Stats(5, 900)), Input(B, stats: Stats(50, 400)), Input(C, stats: Stats(20, 100)) };
        var w = Open(h, () => inputs);
        w.UpdateLayout();
        void Click(FleetBoardColumn column)
        {
            var cell = SurfaceHarness.Descendants(w).OfType<System.Windows.Controls.Primitives.DataGridColumnHeader>()
                .Single(c => c.Content is System.Windows.Controls.TextBlock { Tag: FleetBoardColumn own } && own == column);   // by column: the sorted header's text has an arrow
            typeof(System.Windows.Controls.Primitives.ButtonBase).GetMethod("OnClick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .Invoke(cell, null);                                                    // what a click on the header does, without a mouse
        }

        Click(FleetBoardColumn.Cpu);
        Assert.Equal((FleetBoardColumn.Cpu, false), (w.SortColumn, w.Descending));
        Assert.Equal("A C B", Order(w.Rows));
        Click(FleetBoardColumn.Cpu);
        Assert.Equal((FleetBoardColumn.Cpu, true), (w.SortColumn, w.Descending));
        Assert.Equal("B C A", Order(w.Rows));
        var headers = SurfaceHarness.Descendants(w).OfType<System.Windows.Controls.Primitives.DataGridColumnHeader>().ToList();
        Assert.Equal(System.ComponentModel.ListSortDirection.Descending, headers.Single(c => c.Column?.Header is System.Windows.Controls.TextBlock { Tag: FleetBoardColumn.Cpu }).SortDirection);
        Assert.Single(headers, c => c.SortDirection != null);                          // only the sorted column has an arrow
        w.Close();
    });

    private static System.Collections.IList Lines(FleetBoardWindow w) =>
        (System.Collections.IList)typeof(FleetBoardWindow).GetField("_rows", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(w)!;

    [Fact]
    public void ARefresh_UpdatesTheLinesInPlace_ItDoesNotMakeNewOnes() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        using var _ = new Invariant();
        var now = Now;
        var inputs = new List<FleetBoardInput>
        {
            Input(A, "Jita", sessionSeconds: 100, stats: Stats(5, 900)), Input(B, "Amarr", sessionSeconds: 100, stats: Stats(50, 400)), Input(C, "Dodixie", sessionSeconds: 100, stats: Stats(20, 100)),
        };
        var w = h.Show(new FleetBoardWindow(new FleetBoardActions { Inputs = () => inputs, NowUtc = () => now }));
        var before = Lines(w).Cast<object>().ToList();
        var changed = new List<string>();
        foreach (System.ComponentModel.INotifyPropertyChanged line in before) line.PropertyChanged += (_, e) => changed.Add(e.PropertyName ?? "");

        now = now.AddSeconds(5);                                                        // the next tick: every session is five seconds longer
        w.Refresh();
        Assert.Equal(before, Lines(w).Cast<object>().ToList(), ReferenceComparer);       // the same lines, so an open tooltip and the cells stay
        Assert.Equal(3, changed.Count);                                                 // each told its cells to read again
        Assert.Equal(new[] { "0:01:45", "0:01:45", "0:01:45" }, w.Rows.Select(r => r.SessionText));

        w.Refresh();                                                                    // nothing changed: nobody is told
        Assert.Equal(3, changed.Count);

        w.SortBy(FleetBoardColumn.Cpu);                                                 // the order changes: the same lines move
        Assert.Equal("A C B", Order(w.Rows));
        Assert.Equal(before.Count, Lines(w).Count);
        Assert.All(before, line => Assert.Contains(line, Lines(w).Cast<object>(), ReferenceComparer));
        inputs.Add(Input("Fixture Delta", "Hek"));                                      // a client opens: the others keep their lines
        w.Refresh();
        Assert.Equal(4, Lines(w).Count);
        Assert.All(before, line => Assert.Contains(line, Lines(w).Cast<object>(), ReferenceComparer));
        inputs.RemoveAt(0);                                                             // and one closes: only its line goes
        w.Refresh();
        Assert.Equal(3, Lines(w).Count);
        Assert.Equal(2, before.Count(line => Lines(w).Cast<object>().Contains(line, ReferenceComparer)));
        w.Close();
    });

    private static readonly IEqualityComparer<object> ReferenceComparer = new RefEq();
    private sealed class RefEq : IEqualityComparer<object>
    {
        public new bool Equals(object? a, object? b) => ReferenceEquals(a, b);
        public int GetHashCode(object o) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o);
    }

    [Fact]
    public void TheTimer_StopsWhileTheWindowIsMinimisedOrHidden_AndRefreshesAtOnceOnComingBack() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        int asked = 0;
        var w = Open(h, () => { asked++; return Array.Empty<FleetBoardInput>(); });
        Assert.True(w.TimerRunning);

        w.WindowState = WindowState.Minimized;
        Assert.False(w.TimerRunning);                                                   // nobody sees it: no reading every second
        int whileMinimised = asked;
        w.WindowState = WindowState.Normal;
        Assert.True(w.TimerRunning);
        Assert.True(asked > whileMinimised);                                            // and what is shown on restoring is not a second old

        w.Hide();
        Assert.False(w.TimerRunning);
        int whileHidden = asked;
        w.Show();
        Assert.True(w.TimerRunning);
        Assert.True(asked > whileHidden);

        w.Close();
        Assert.False(w.TimerRunning);
        w.WindowState = WindowState.Normal;                                              // nothing starts a closed window's timer again
        Assert.False(w.TimerRunning);
    });

    [Fact]
    public void TheSortedHeader_CarriesItsArrowInItsText_AndTheOthersDoNot() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var en = SurfaceHarness.Catalog("en");
        var w = Open(h, () => new[] { Input(A), Input(B) });
        string[] names = { "L.Fleet.Col.Name", "L.Fleet.Col.System", "L.Fleet.Col.Since", "L.Fleet.Col.Session", "L.Fleet.Col.LastAlert", "L.Fleet.Col.Alerts", "L.Fleet.Col.Cpu", "L.Fleet.Col.Ram" };
        string Plain(int i) => en[names[i]];

        Assert.Equal(Plain(0) + " ▲", w.HeaderTexts[0]);                           // sorted by name, ascending, from the start
        Assert.Equal(names.Skip(1).Select(k => en[k]), w.HeaderTexts.Skip(1));
        w.SortBy(FleetBoardColumn.Cpu);
        Assert.Equal(Plain(6) + " ▲", w.HeaderTexts[6]);
        Assert.Equal(Plain(0), w.HeaderTexts[0]);                                       // the old one lost its arrow
        w.SortBy(FleetBoardColumn.Cpu);
        Assert.Equal(Plain(6) + " ▼", w.HeaderTexts[6]);
        Assert.Single(w.HeaderTexts, t => t.Contains('▲') || t.Contains('▼'));
        w.Close();
    });

    [Fact]
    public void TheTimer_RunsOnlyWhileTheWindowIsOpen() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var w = Open(h, () => Array.Empty<FleetBoardInput>());
        Assert.True(w.TimerRunning);
        Assert.Equal(1, FleetBoardWindow.RefreshSeconds);
        w.Close();
        Assert.False(w.TimerRunning);
    });

    [Fact]
    public void ARefreshWhileClosed_AsksForNothing() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        int asked = 0;
        var w = Open(h, () => { asked++; return Array.Empty<FleetBoardInput>(); });
        int whileOpen = asked;
        w.Close();
        w.Refresh();
        w.RefreshStreamerMask();
        Assert.Equal(whileOpen, asked);
    });

    [Fact]
    public void ABrokenSource_DoesNotBreakTheTick_AndTheLastRowsStay() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        bool fail = false;
        var told = new List<string>();
        var w = h.Show(new FleetBoardWindow(new FleetBoardActions
        {
            Inputs = () => fail ? throw new InvalidOperationException("broke on " + A) : new[] { Input(A) },
            NowUtc = () => Now,
            Failed = told.Add,
        }));
        Assert.Single(w.Rows);
        fail = true;
        w.Refresh();                                                                    // the tick of a timer must not throw
        Assert.Single(w.Rows);
        Assert.Equal(new[] { nameof(InvalidOperationException) }, told);                 // the type only: the message names a character
        w.Close();
    });

    [Fact]
    public void StreamerMode_ShowsClientNumbers_AndNoSystem_AtOnce_AndTheRealNamesNowhere() => Sta.Run(() =>
    {
        using var mode = new Mode();
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var w = Open(h, () => new[] { Input(A, "Jita"), Input(B, "Amarr") });
        Assert.Equal(new[] { A, B }, w.Rows.Select(r => r.Name));
        Assert.Equal(new[] { "Jita", "Amarr" }, w.Rows.Select(r => r.System));

        mode.On = true;
        w.RefreshStreamerMask();                                                        // the flip applies now, not at the next second
        w.UpdateLayout();
        Assert.All(w.Rows, r => Assert.StartsWith("Client ", r.Name));
        Assert.All(w.Rows, r => Assert.Equal("", r.System));
        var drawn = SurfaceHarness.Texts(w).Select(t => t.Text).ToList();
        Assert.DoesNotContain(drawn, t => t.Contains("Fixture", StringComparison.Ordinal) || t.Contains("Jita", StringComparison.Ordinal) || t.Contains("Amarr", StringComparison.Ordinal));
        Assert.Contains(drawn, t => t.StartsWith("Client ", StringComparison.Ordinal));

        mode.On = false;
        w.RefreshStreamerMask();
        Assert.Equal(new[] { A, B }, w.Rows.Select(r => r.Name));
        w.Close();
    });

    [Fact]
    public void TheWindowsWords_AreTheCatalogs_AndTheHonestNotesAreThere() => Sta.Run(() =>
    {
        var en = SurfaceHarness.Catalog("en");
        using var h = new SurfaceHarness(en);
        var w = Open(h, () => new[] { Input(A) });
        w.UpdateLayout();
        var drawn = SurfaceHarness.Texts(w).Select(t => t.Text.TrimEnd('▲', '▼', ' ')).ToList();   // the sorted header carries an arrow after its name
        foreach (var key in new[] { "L.Fleet.Col.Name", "L.Fleet.Col.System", "L.Fleet.Col.Since", "L.Fleet.Col.Session", "L.Fleet.Col.LastAlert",
                     "L.Fleet.Col.Alerts", "L.Fleet.Col.Cpu", "L.Fleet.Col.Ram", "L.Fleet.Note" })
            Assert.Contains(en[key], drawn);
        Assert.Equal(en["L.Fleet.Title"], w.Title);
        Assert.Empty(SurfaceHarness.RawKeys(w));
        Assert.Contains(SurfaceHarness.Descendants(w).OfType<Button>(), b => Equals(b.Content, en["L.Fleet.Close"]));

        // Honesty of the numbers (Plan 23, Review Focus 5): alerts "since start", no "undocked" anywhere, the time is "in system".
        var all = string.Join(" ", en.Where(kv => kv.Key.StartsWith("L.Fleet.", StringComparison.Ordinal)).Select(kv => kv.Value));
        Assert.Contains("since MultiPreview started", en["L.Fleet.Tip.Alerts"]);
        Assert.Contains("since MultiPreview started", en["L.Fleet.Note"]);
        Assert.Contains("system", en["L.Fleet.Col.Since"], StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("undocked since", all, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("undocked since", en["L.Fleet.Col.Since"], StringComparison.OrdinalIgnoreCase);
        w.Close();
    });

    // ── what the code must not do ────────────────────────────

    [Fact]
    public void TheBoardCode_NeverLogs_AndReadsNothingFromDisk()
    {
        foreach (var file in new[] { "FleetBoardRows.cs", "FleetBoardWindow.cs" })
        {
            var code = SourceText.Code("Views", file);
            Assert.DoesNotContain("Debug.WriteLine", code);
            Assert.DoesNotContain("Trace.", code);
            Assert.DoesNotContain("LogError", code);
            Assert.DoesNotContain("File.", code);
            Assert.DoesNotContain("Process.Start", code);
            Assert.DoesNotContain("Process.Get", code);                                // the process readings come from the monitor, not from here
        }
        // The window tells only the type of a failed tick; App's record of it holds no exception text either.
        var window = SourceText.Code("Views", "FleetBoardWindow.cs");
        Assert.DoesNotContain("ErrorLog", window);
        Assert.Contains("_do.Failed(ex.GetType().Name);", window);
        Assert.DoesNotContain("ex.Message", window);
        Assert.Contains("Failed = type => ErrorLog.Shared.Record(new InvalidOperationException(\"the fleet board refresh failed: \" + type), \"FleetBoard\", DateTime.Now),", SourceText.Code("App.xaml.cs"));
    }

    [Fact]
    public void TheTimer_IsStartedOnceInTheWindow_AndStoppedWhenItCloses()
    {
        var code = SourceText.Code("Views", "FleetBoardWindow.cs");
        Assert.Equal(1, code.Split("new DispatcherTimer").Length - 1);                  // one timer, here and nowhere else
        Assert.Equal(2, code.Split("_timer.Start();").Length - 1);                      // at the start, and again on coming back (SyncTimer)
        var sync = code[code.IndexOf("private void SyncTimer()", StringComparison.Ordinal)..];
        Assert.Contains("bool seen = IsVisible && WindowState != WindowState.Minimized;", sync);
        Assert.True(sync.IndexOf("_timer.Start();", StringComparison.Ordinal) > sync.IndexOf("if (!seen) _timer.Stop();", StringComparison.Ordinal));
        Assert.Contains("Closed += (_, _) => { _closed = true; _timer.Stop(); };", code);
        Assert.Contains("if (_closed) return;", code);
    }

    [Fact]
    public void TheMonitorGetter_ReadsTheConcurrentTimestamps_AndTheSamplerIsLeftAlone()
    {
        var monitor = SourceText.Code("Services", "LogMonitorService.cs");
        Assert.Contains("public DateTime? GetSystemSinceUtc(string characterName)", monitor);
        Assert.Contains("_systemTimestamps.TryGetValue(characterName, out var since) ? since : null;", monitor);
        Assert.Contains("private readonly ConcurrentDictionary<string, DateTime> _systemTimestamps", monitor);   // thread-safe by type
        // The process monitor samples every three seconds whatever ShowProcessStats says, so the board needs no switch.
        var sampler = SourceText.Code("Services", "ProcessMonitorService.cs");
        Assert.DoesNotContain("ShowProcessStats", sampler);
        Assert.Contains("Process.GetProcessesByName(\"exefile\")", sampler);
    }

    // ── the tray and App ─────────────────────────────────────

    [Fact]
    public void TheTrayMenu_HasTheFleetBoard_RightAfterSessionReports_AndItOpensTheWindow() => Sta.Run(() =>
    {
        int opened = 0, reports = 0;
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        using var tray = new TrayMenu(new TrayMenuActions { OpenFleetBoard = () => opened++, OpenStatReport = () => reports++ });
        var item = tray.Find(TrayCommands.FleetBoard);
        Assert.Equal(SurfaceHarness.Catalog("en")["L.Tray.FleetBoard"], item.Text);
        Assert.Equal(tray.Strip.Items.IndexOf(tray.Find(TrayCommands.StatReport)) + 1, tray.Strip.Items.IndexOf(item));
        Assert.Equal("tray.fleetBoard", item.Name);
        item.PerformClick();
        Assert.Equal((1, 0), (opened, reports));                                         // its own action, not the reports'
    });

    [Fact]
    public void App_OpensOneFleetBoard_FromTheTray_GathersFromTheRealSources_AndRedrawsItWhenStreamerModeFlips()
    {
        var app = SourceText.Code("App.xaml.cs");
        Assert.Contains("OpenFleetBoard = () => Application.Current?.Dispatcher.BeginInvoke(new Action(OpenFleetBoard)),", app);
        Assert.Equal(1, app.Split("new FleetBoardWindow(").Length - 1);
        Assert.Contains("_fleetBoardWindow.Closed += (_, _) => _fleetBoardWindow = null;", app);
        int open = app.IndexOf("private void OpenFleetBoard()", StringComparison.Ordinal);
        Assert.True(open > 0);
        var body = app[open..app.IndexOf("private void ToggleHotkeySheet()", open, StringComparison.Ordinal)];
        Assert.True(body.IndexOf("_fleetBoardWindow != null", StringComparison.Ordinal) < body.IndexOf("new FleetBoardWindow(", StringComparison.Ordinal),
            "an open window is brought forward before a second is made");
        Assert.Contains("_fleetBoardWindow.Activate();", body);
        // The five sources, each the one the rest of the app reads.
        Assert.Contains("_thumbnailManager!.SnapshotCharacters()", body);
        Assert.Contains("_alertHistory?.Recent()", body);
        Assert.Contains("_logMonitor?.GetCharacterSystem(name)", body);
        Assert.Contains("_logMonitor?.GetSystemSinceUtc(name)", body);
        Assert.Contains("_processMonitor?.GetStats(pid)", body);
        Assert.Equal(2, app.Split("_fleetBoardWindow?.RefreshStreamerMask();").Length - 1);    // the tray toggle and the settings pass
        int flip = app.IndexOf("if (StreamerMask.IsOn != _streamerMaskDrawn)", StringComparison.Ordinal);
        Assert.Contains("_fleetBoardWindow?.RefreshStreamerMask();", app[flip..app.IndexOf('}', flip)]);
    }

    [Fact]
    public void TheSnapshotAndTheGetter_AreOnTheRightThreads_AsTheirSourcesSay()
    {
        var manager = SourceText.Code("Services", "ThumbnailManager.cs");
        int at = manager.IndexOf("public IReadOnlyList<CharacterSnapshot> SnapshotCharacters()", StringComparison.Ordinal);
        Assert.True(at > 0);
        var body = manager[at..manager.IndexOf("\n    }\n", at, StringComparison.Ordinal)];
        Assert.Contains("ThumbnailMenu.HasCharacter(thumb.CharacterName)", body);
        Assert.Contains("thumb.SessionStartUtc", body);
        Assert.Contains("thumb.GetProcessId()", body);
        Assert.Contains("public DateTime SessionStartUtc => _sessionStart;", SourceText.Code("Views", "ThumbnailWindow.cs"));
    }

    // ── strings and help ─────────────────────────────────────

    [Fact]
    public void TheStrings_AreInNineLanguages_AndTheHelpOfTheStatsSettingSaysWhereTheBoardIs()
    {
        var keys = new[]
        {
            "L.Tray.FleetBoard", "L.Fleet.Title", "L.Fleet.Col.Name", "L.Fleet.Col.System", "L.Fleet.Col.Since", "L.Fleet.Col.Session",
            "L.Fleet.Col.LastAlert", "L.Fleet.Col.Alerts", "L.Fleet.Col.Cpu", "L.Fleet.Col.Ram", "L.Fleet.Tip.Since", "L.Fleet.Tip.SinceApprox", "L.Fleet.Tip.Alerts",
            "L.Fleet.Tip.Stats", "L.Fleet.Empty", "L.Fleet.Note", "L.Fleet.Close",
        };
        NewKeys.InNineLanguages(keys);
        foreach (var language in new[] { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" })
        {
            var strings = TestStrings.Load(language);
            // The help of the setting that shows each client's CPU and RAM points at the tray item, by that language's own name for it.
            Assert.Contains(strings["L.Tray.FleetBoard"], strings["L.Help.thumbs.text.stats.Body"]);
            Assert.Equal(strings["L.Tray.FleetBoard"], strings["L.Fleet.Title"]);
        }
    }
}
