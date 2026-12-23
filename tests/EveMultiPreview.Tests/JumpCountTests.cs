using System.Collections.Concurrent;
using System.IO;
using System.Reflection;
using System.Windows.Controls;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P10 (Plan 23, Task 3): a jump count per character, per session, on the thumbnail text as {jumps}. The pure
/// counter driven by synthetic call sequences (what the log monitor's SystemChanged would give it), the manager that hands the
/// number to each thumbnail, the forget path and the wiring in App. The token itself is in TextTemplateTests.</summary>
public class JumpCountTests
{
    private const string A = "Fixture Alpha", B = "Fixture Bravo";

    // ── The counter ─────────────────────────────────────────────

    [Fact]
    public void TheFirstSighting_IsWhereTheCharacterIs_NotAJump()
    {
        var jumps = new JumpCounter();
        Assert.False(jumps.Moved(A, "Jita"));
        Assert.Equal(0, jumps.CountOf(A));
        Assert.Equal(0, jumps.CountOf(B));                       // never seen: nothing, not an error
    }

    [Fact]
    public void AnotherSystem_IsAJump_AndTheSameSystemAgain_IsNot()
    {
        var jumps = new JumpCounter();
        jumps.Moved(A, "Jita");
        Assert.True(jumps.Moved(A, "Perimeter"));
        Assert.Equal(1, jumps.CountOf(A));
        Assert.False(jumps.Moved(A, "Perimeter"));               // the log monitor may say it twice (a second log file)
        Assert.False(jumps.Moved(A, "PERIMETER"));               // letter case is not another system
        Assert.Equal(1, jumps.CountOf(A));
        Assert.True(jumps.Moved(A, "Jita"));                     // back to where it was is a jump too
        Assert.True(jumps.Moved(A, "Perimeter"));
        Assert.Equal(3, jumps.CountOf(A));
    }

    [Fact]
    public void AnEmptyPreviousSystem_DoesNotCount_AndNeitherDoesAMoveToNothing()
    {
        var jumps = new JumpCounter();
        Assert.False(jumps.Moved(A, ""));                        // nothing known
        Assert.False(jumps.Moved(A, "Jita"));                    // from nothing: that is where it is
        Assert.Equal(0, jumps.CountOf(A));
        Assert.True(jumps.Moved(A, "Perimeter"));
        Assert.Equal(1, jumps.CountOf(A));

        Assert.False(jumps.Moved(A, null));                      // to nothing: not a jump
        Assert.False(jumps.Moved(A, "  "));
        Assert.False(jumps.Moved(A, "Jita"));                    // and from nothing again: where it is
        Assert.Equal(1, jumps.CountOf(A));
        Assert.True(jumps.Moved(A, "Perimeter"));
        Assert.Equal(2, jumps.CountOf(A));
    }

    [Fact]
    public void ACharacterWithNoName_IsNotCounted()
    {
        var jumps = new JumpCounter();
        foreach (var nobody in new string?[] { null, "", "   " })
        {
            Assert.False(jumps.Moved(nobody, "Jita"));
            Assert.False(jumps.Moved(nobody, "Perimeter"));
            Assert.Equal(0, jumps.CountOf(nobody));
        }
    }

    [Fact]
    public void CharactersAreCountedApart_ByNameIgnoringCase()
    {
        var jumps = new JumpCounter();
        jumps.Moved(A, "Jita");
        jumps.Moved(B, "Jita");
        Assert.True(jumps.Moved(A, "Perimeter"));
        Assert.True(jumps.Moved(A, "Jita"));
        Assert.True(jumps.Moved(B, "Amarr"));
        Assert.Equal((2, 1), (jumps.CountOf(A), jumps.CountOf(B)));

        Assert.False(jumps.Moved(A.ToUpperInvariant(), "Jita"));  // the same character under another spelling: same place
        Assert.True(jumps.Moved(A.ToLowerInvariant(), "Amarr"));
        Assert.Equal(3, jumps.CountOf(A));
        Assert.Equal(3, jumps.CountOf(A.ToUpperInvariant()));
    }

    [Fact]
    public void Forget_DropsTheCountAndThePlace_SoTheNextSightingIsAFirstOne()
    {
        var jumps = new JumpCounter();
        jumps.Moved(A, "Jita"); jumps.Moved(A, "Perimeter");
        jumps.Moved(B, "Jita"); jumps.Moved(B, "Perimeter");
        jumps.Forget(A.ToUpperInvariant());                      // names match ignoring case
        Assert.Equal((0, 1), (jumps.CountOf(A), jumps.CountOf(B)));
        Assert.False(jumps.Moved(A, "Amarr"));                   // not "Perimeter to Amarr": the place went with the count
        Assert.Equal(0, jumps.CountOf(A));
        Assert.True(jumps.Moved(A, "Jita"));
        Assert.Equal(1, jumps.CountOf(A));

        jumps.Forget("Fixture Nobody");                          // unknown, null, blank: nothing happens
        jumps.Forget(null);
        jumps.Forget("");
        Assert.Equal((1, 1), (jumps.CountOf(A), jumps.CountOf(B)));
    }

    [Fact]
    public void TheLogThread_AndTheWindowThread_MayUseItAtOnce()
    {
        var jumps = new JumpCounter();
        var names = Enumerable.Range(0, 4).Select(i => "Fixture " + i).ToArray();
        bool done = false;
        var reader = new Thread(() => { while (!Volatile.Read(ref done)) foreach (var n in names) _ = jumps.CountOf(n); });
        reader.Start();
        Parallel.ForEach(names, new ParallelOptions { MaxDegreeOfParallelism = 4 }, n =>
        {
            for (int i = 0; i < 1000; i++) jumps.Moved(n, i % 2 == 0 ? "Jita" : "Perimeter");
        });
        Volatile.Write(ref done, true);
        reader.Join();
        Assert.All(names, n => Assert.Equal(999, jumps.CountOf(n)));   // 1000 sightings: the first is not a jump
    }

    /// <summary>The run above cannot tell a missing lock from a held one (a race on a dictionary may just not happen in
    /// it). So: hold the counter's own gate and ask from another thread. The call must wait for it; without the lock it
    /// finishes at once. The test waits for "blocked" or "done", never for a time.</summary>
    [Theory]
    [InlineData("Moved")]
    [InlineData("CountOf")]
    [InlineData("Forget")]
    public void EveryUseOfThePlaces_WaitsForTheGate(string use)
    {
        var jumps = new JumpCounter();
        jumps.Moved(A, "Jita");
        var gate = typeof(JumpCounter).GetField("_gate", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(jumps)!;
        Thread? asking = null;
        Task call;
        Monitor.Enter(gate);
        try
        {
            call = Task.Factory.StartNew(() =>
            {
                asking = Thread.CurrentThread;
                switch (use)
                {
                    case "Moved": jumps.Moved(A, "Perimeter"); break;
                    case "CountOf": jumps.CountOf(A); break;
                    default: jumps.Forget(A); break;
                }
            }, TaskCreationOptions.LongRunning);
            var until = DateTime.UtcNow.AddSeconds(30);
            while (!call.IsCompleted && !(asking != null && asking.ThreadState.HasFlag(System.Threading.ThreadState.WaitSleepJoin)) && DateTime.UtcNow < until)
                Thread.Yield();
            Assert.False(call.IsCompleted, $"{use} finished while the gate was held: it takes no lock");
            Assert.True(asking != null && asking.ThreadState.HasFlag(System.Threading.ThreadState.WaitSleepJoin), $"{use} neither waited nor finished");
        }
        finally { Monitor.Exit(gate); }
        Assert.True(((IAsyncResult)call).AsyncWaitHandle.WaitOne(TimeSpan.FromSeconds(30)));   // and it goes on once the gate is free
    }

    [Fact]
    public void TheCounter_TakesItsGateInEveryMethodThatUsesThePlaces()
    {
        var code = SourceText.Code("Services", "JumpCounter.cs");
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(code, @"lock \(_gate\)").Count);   // Moved, CountOf, Forget
        foreach (var method in new[] { "public bool Moved(", "public int CountOf(", "public void Forget(" })
        {
            int at = code.IndexOf(method, StringComparison.Ordinal);
            Assert.True(at > 0, method);
            int next = code.IndexOf("    public ", at + 1, StringComparison.Ordinal);
            Assert.Contains("lock (_gate)", next < 0 ? code[at..] : code[at..next]);
        }
    }

    // ── From the monitor: where the character was, and the backfill ──

    [Fact]
    public void AFirstSighting_WithWhereTheMonitorKnewIt_IsAJumpFromThere()
    {
        var jumps = new JumpCounter();
        Assert.True(jumps.Moved(A, "Perimeter", from: "Jita"));       // a late login: Jita was set silently, then it moved
        Assert.Equal(1, jumps.CountOf(A));
        Assert.True(jumps.Moved(A, "Amarr", from: "Perimeter"));
        Assert.Equal(2, jumps.CountOf(A));

        Assert.False(jumps.Moved(B, "Jita", from: ""));               // nothing known before: where it is
        Assert.False(jumps.Moved("Fixture Charlie", "Jita", from: "jita"));   // "from" and the system are one (case aside): no jump
        Assert.False(jumps.Moved("Fixture Delta", "Jita", from: "  "));
        Assert.Equal(0, jumps.CountOf(B));
        Assert.Equal(0, jumps.CountOf("Fixture Charlie"));
    }

    [Fact]
    public void WhereTheMonitorKnewIt_IsOnlyForACharacterTheCounterKnowsNothingOf()
    {
        var jumps = new JumpCounter();
        jumps.Moved(A, "Jita");
        Assert.False(jumps.Moved(A, "Jita", from: "Amarr"));          // the counter's own place stands: Jita to Jita
        Assert.Equal(0, jumps.CountOf(A));
    }

    [Fact]
    public void ABackfill_OnlySetsWhereTheCharacterIs_AndCountsNothing()
    {
        var jumps = new JumpCounter();
        Assert.False(jumps.Moved(A, "Jita", from: "", backfill: true));     // start-up
        Assert.True(jumps.Moved(A, "Perimeter", from: "Jita"));
        Assert.Equal(1, jumps.CountOf(A));

        Assert.False(jumps.Moved(A, "Amarr", from: "", backfill: true));    // a changed log folder says another system: no jump
        Assert.Equal(1, jumps.CountOf(A));                                  // the count stays
        Assert.True(jumps.Moved(A, "Jita", from: "Amarr"));                 // and the place is the one the backfill set
        Assert.Equal(2, jumps.CountOf(A));
        Assert.False(jumps.Moved(B, "Jita", from: "Amarr", backfill: true));   // a backfill ignores "from" for a new character, too
        Assert.False(jumps.Moved(B, "Perimeter", from: "", backfill: true));
        Assert.Equal(0, jumps.CountOf(B));
    }

    [Fact]
    public void AfterForgetting_TheNextMoveIsCountedFromWhereTheMonitorKnewIt()
    {
        var jumps = new JumpCounter();
        jumps.Moved(A, "Jita"); jumps.Moved(A, "Perimeter");
        jumps.Forget(A);
        Assert.True(jumps.Moved(A, "Amarr", from: "Perimeter"));
        Assert.Equal(1, jumps.CountOf(A));
    }

    // ── The real monitor, fed as App feeds it ───────────────────

    private static string Stamp => $"[ {LogFixtures.Timestamp} ] ";

    private static void Wire(GoldenLog golden, JumpCounter jumps, List<(string Who, string From, string To, bool Backfill)> seen) =>
        golden.Monitor.SystemMoved += (who, from, to, backfill) =>
        {
            seen.Add((who, from, to, backfill));
            jumps.Moved(who, to, from, backfill);          // as App.xaml.cs hands it on
        };

    /// <summary>Another character's Local log, begun after the monitor's first pass, as a client begins one at login.</summary>
    private static string LateLocal(GoldenLog golden, string character, string system)
    {
        var path = Path.Combine(golden.ChatFolder, "Local_20260101_000100_9900000002.txt");
        File.WriteAllText(path,
            "\r\n\r\n\r\n\r\n" +
            "        ---------------------------------------------------------------\r\n\r\n" +
            "          Channel ID:      local\r\n" +
            "          Channel Name:    Local\r\n" +
            $"          Listener:        {character}\r\n" +
            "          Session started: 2026.01.01 00:01:00\r\n" +
            "        ---------------------------------------------------------------\r\n\r\n" +
            "\uFEFF" + Stamp + "EVE System > Channel changed to Local : " + system + "\r\n", System.Text.Encoding.Unicode);
        return path;
    }

    /// <summary>The bug of the review: a character that logs in after MultiPreview started has its system set silently when
    /// its Local log is first read, so its first live move was its first event and was taken for a first sighting.</summary>
    [Fact]
    public void ACharacterThatLogsInLate_HasItsFirstLiveJumpCounted()
    {
        const string late = "Fixture Bravo Two";
        using var golden = new GoldenLog(chatBefore: Stamp + "EVE System > Channel changed to Local : Jita");
        var jumps = new JumpCounter();
        var seen = new List<(string Who, string From, string To, bool Backfill)>();
        Wire(golden, jumps, seen);

        var path = LateLocal(golden, late, "Jita");
        golden.Poll();                                                     // found, read the first time: told as where it is (#138), not as a jump
        Assert.Equal(new[] { (late, "", "Jita", true) }, seen);
        Assert.Equal(0, jumps.CountOf(late));
        seen.Clear();

        File.AppendAllText(path, "\uFEFF" + Stamp + "EVE System > Channel changed to Local : Perimeter\r\n",
            new System.Text.UnicodeEncoding(bigEndian: false, byteOrderMark: false));
        golden.Poll();
        Assert.Equal(new[] { (late, "Jita", "Perimeter", false) }, seen);
        Assert.Equal(1, jumps.CountOf(late));                              // Jita to Perimeter

        golden.Chat(Stamp + "EVE System > Channel changed to Local : Amarr");   // the log's own character, known since start-up
        Assert.Equal(1, jumps.CountOf(late));
        Assert.Equal(1, jumps.CountOf(GoldenLog.Listener));                // Jita to Amarr: known since start-up, only the wiring came later
    }

    /// <summary>A flush of what the monitor knows (a changed log folder) is marked as one, so the counter does not take a
    /// system found in the new folder for a jump.</summary>
    [Fact]
    public void TheFlushAfterAChangeOfFolder_IsMarkedABackfill_AndCountsNothing()
    {
        using var golden = new GoldenLog(chatBefore: Stamp + "EVE System > Channel changed to Local : Jita");
        using var other = new GoldenLog(chatBefore: Stamp + "EVE System > Channel changed to Local : Amarr");
        var jumps = new JumpCounter();
        var seen = new List<(string Who, string From, string To, bool Backfill)>();
        Wire(golden, jumps, seen);
        golden.Chat(Stamp + "EVE System > Channel changed to Local : Perimeter");
        Assert.Equal(new[] { (GoldenLog.Listener, "Jita", "Perimeter", false) }, seen);
        Assert.Equal(1, jumps.CountOf(GoldenLog.Listener));                // Jita to Perimeter
        seen.Clear();

        golden.Monitor.Reconfigure(other.ChatFolder, other.GameFolder, chatEnabled: true, gameEnabled: true);
        golden.Poll();
        Assert.NotEmpty(seen);
        Assert.All(seen, e => Assert.True(e.Backfill && e.From == ""));
        Assert.Equal(1, jumps.CountOf(GoldenLog.Listener));                // the flush counted nothing: still the one jump
    }

    [Fact]
    public void TheCounter_IsPure_NoLogNoFileNoPersistence()
    {
        var code = SourceText.Code("Services", "JumpCounter.cs");
        foreach (var banned in new[] { "Debug.", "Console.", "ErrorLog", "LogError", "File.", "Directory.", "Process.", "Settings", "DateTime", "json" })
            Assert.DoesNotContain(banned, code);                 // per session: it is never written, and no name is logged
    }

    // ── The manager hands the number to each thumbnail ──────────

    private static T Field<T>(object owner, string name) =>
        (T)owner.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(owner)!;

    private static ThumbnailWindow Thumb(IntPtr hwnd, string who)
    {
        var thumb = new ThumbnailWindow();
        thumb.Initialize(hwnd, who, 200, 120, -20000, -20000);
        thumb.SetTextTemplate("{name} · {jumps}");
        return thumb;
    }

    private static string Text(ThumbnailWindow thumb) =>
        ((TextBlock)Field<TextOverlayWindow>(thumb, "_textOverlay").FindName("NameOverlay")).Text;

    [Fact]
    public void EveryTick_EachCharactersThumbnailGetsItsCount_AndALoginScreenGetsNone() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service);
        using var a = Thumb((IntPtr)1001, A);
        using var b = Thumb((IntPtr)1002, B);
        using var login = Thumb((IntPtr)1003, "EVE");
        try
        {
            var mains = Field<ConcurrentDictionary<IntPtr, ThumbnailWindow>>(manager, "_thumbnails");
            mains[(IntPtr)1001] = a; mains[(IntPtr)1002] = b; mains[(IntPtr)1003] = login;
            Assert.Equal((A, B, "EVE"), (Text(a), Text(b), Text(login)));        // nothing sent yet

            manager.Jumps.Moved(A, "Jita"); manager.Jumps.Moved(A, "Perimeter"); manager.Jumps.Moved(A, "Jita");
            manager.Jumps.Moved(B, "Jita");
            typeof(ThumbnailManager).GetMethod("UpdateJumpCounts", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(manager, null);
            Assert.Equal((A + " · 2", B + " · 0", "EVE"), (Text(a), Text(b), Text(login)));   // a count of none is shown as 0; no character, no count

            manager.Jumps.Moved(B, "Amarr");
            typeof(ThumbnailManager).GetMethod("UpdateJumpCounts", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(manager, null);
            Assert.Equal((A + " · 2", B + " · 1"), (Text(a), Text(b)));          // the next tick moves it on
        }
        finally { t.Service.Dispose(); }
    });

    /// <summary>A thumbnail that goes back to the login screen after a logout keeps no number of the character that left.</summary>
    [Fact]
    public void ALogoutBackToTheLoginScreen_DropsTheCountAndTheWeek_FromTheText() => Sta.Run(() =>
    {
        using var a = Thumb((IntPtr)1001, A);
        a.SetTextTemplate("{name} · {jumps} · {week}");
        a.SetJumps(5);
        a.SetWeek("2 h 5 m");
        Assert.Equal(A + " · 5 · 2 h 5 m", Text(a));
        a.UpdateCharacterName("EVE");                           // the client is at the login screen again
        Assert.Equal("EVE", Text(a));
        a.UpdateCharacterName(B);                               // another character logs in: no stale numbers until its own tick
        Assert.Equal(B, Text(a));
        a.SetJumps(1);
        Assert.Equal(B + " · 1", Text(a));
    });

    [Fact]
    public void ForgetJumps_ClearsTheCount_AndTheNumberOnTheThumbnailAtOnce() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service);
        using var a = Thumb((IntPtr)1001, A);
        using var b = Thumb((IntPtr)1002, B);
        try
        {
            var mains = Field<ConcurrentDictionary<IntPtr, ThumbnailWindow>>(manager, "_thumbnails");
            mains[(IntPtr)1001] = a; mains[(IntPtr)1002] = b;
            foreach (var who in new[] { A, B }) { manager.Jumps.Moved(who, "Jita"); manager.Jumps.Moved(who, "Perimeter"); }
            typeof(ThumbnailManager).GetMethod("UpdateJumpCounts", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(manager, null);
            Assert.Equal((A + " · 1", B + " · 1"), (Text(a), Text(b)));

            manager.ForgetJumps(A);
            Assert.Equal((0, 1), (manager.Jumps.CountOf(A), manager.Jumps.CountOf(B)));
            Assert.Equal((A + " · 0", B + " · 1"), (Text(a), Text(b)));          // no waiting for the next tick
        }
        finally { t.Service.Dispose(); }
    });

    [Fact]
    public void ForgetThisCharacter_ForgetsTheJumpCount_OnlyWhenTheOwnerSaidYes() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service);
        try
        {
            var ctx = new SettingsContext(t.Service, t.Applier, new AppServices { Thumbnails = manager }, t.Host);
            foreach (var who in new[] { A, B }) { manager.Jumps.Moved(who, "Jita"); manager.Jumps.Moved(who, "Perimeter"); }

            t.Host.ConfirmAnswer = false;
            CharacterForget.ForgetInteractive(ctx, A);
            Assert.Equal((1, 1), (manager.Jumps.CountOf(A), manager.Jumps.CountOf(B)));   // asked first: a "no" forgets nothing

            t.Host.ConfirmAnswer = true;
            CharacterForget.ForgetInteractive(ctx, A);
            Assert.Equal((0, 1), (manager.Jumps.CountOf(A), manager.Jumps.CountOf(B)));
        }
        finally { t.Service.Dispose(); }
    });

    // ── The wiring ──────────────────────────────────────────────

    [Fact]
    public void App_FeedsTheCounterFromTheSameHandlerThatFeedsTheStragglerWatch_BeforeTheLabelIsPosted()
    {
        var app = File.ReadAllText(RepoPaths.File("App.xaml.cs")).Replace("\r\n", "\n");
        int changed = app.IndexOf("_logMonitor.SystemChanged += (charName, systemName) =>", StringComparison.Ordinal);
        var handler = app[changed..app.IndexOf("\n            };", changed, StringComparison.Ordinal)];
        int watch = handler.IndexOf("_stragglers.Moved(charName, systemName, DateTime.UtcNow);", StringComparison.Ordinal);
        int label = handler.IndexOf("_thumbnailManager.UpdateCharacterSystem(charName, systemName);", StringComparison.Ordinal);
        Assert.True(watch > 0 && watch < label, "the watch first, then the label that is posted to the window");
        Assert.DoesNotContain("Jumps.Moved(", handler);                 // the count has an event of its own: it needs where the character was
        // One feed, on SystemMoved (raised before SystemChanged, with the previous system and the backfill mark).
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(app, System.Text.RegularExpressions.Regex.Escape("Jumps.Moved(")));
        Assert.Contains("_logMonitor.SystemMoved += (charName, from, to, backfill) => _thumbnailManager.Jumps.Moved(charName, to, from, backfill);", app);
        var monitor = SourceText.Code("Services", "LogMonitorService.cs");
        int move = monitor.IndexOf("SystemMoved?.Invoke(character, existingSystem, systemName, false);", StringComparison.Ordinal);
        Assert.True(move > 0 && move < monitor.IndexOf("SystemChanged?.Invoke(character, systemName);", move, StringComparison.Ordinal), "the live move first, with the system it knew");
        Assert.Contains("SystemMoved?.Invoke(character, \"\", systemName, true);", monitor);        // the flush: a backfill
    }

    [Fact]
    public void TheSessionTimerTick_HandsTheCountsOn_TheForgetPathForgetsIt_AndNothingIsPersisted()
    {
        var manager = SourceText.Code("Services", "ThumbnailManager.cs");
        Assert.Contains("_sessionTimer.Tick += (_, _) => { using var op = StallWatch.Op(\"session timers\"); UpdateSessionTimers(); UpdateJumpCounts(); CheckUnderFireExpiry(); };", manager);
        int at = manager.IndexOf("private void UpdateJumpCounts()", StringComparison.Ordinal);
        var body = manager[at..manager.IndexOf("\n    }", at, StringComparison.Ordinal)];
        Assert.Contains("ThumbnailMenu.HasCharacter(thumb.CharacterName)", body);              // a login screen has no character
        Assert.Contains("thumb.SetJumps(Jumps.CountOf(thumb.CharacterName))", body);

        Assert.Contains("tm.ForgetJumps(name);", SourceText.Code("SettingsUi", "Pages", "Clients", "CharacterForget.cs"));
        Assert.Contains("public void SetJumps(int count) => _textOverlay?.SetJumps(count);", SourceText.Code("Views", "ThumbnailWindow.cs"));
        // Second thumbnails and crop windows draw only a name: they never get a count.
        Assert.DoesNotContain("SetJumps", SourceText.Code("Views", "CropWindow.xaml.cs"));
    }
}
