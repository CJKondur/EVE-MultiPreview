using System.Collections.Generic;
using System.IO;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

public class SettingsServiceSaveTests : IDisposable
{
    private readonly TempDir _dir = new();
    private string ConfigPath => _dir.File("EVE MultiPreview.json");

    public SettingsServiceSaveTests() => LegacyConfigGuard.ThrowIfPresent();
    public void Dispose() => _dir.Dispose();

    [Fact]
    public void Save_ReportsSaved()
    {
        var svc = new SettingsService(ConfigPath);
        svc.Load();
        var seen = new List<SaveStatus>();
        svc.SaveCompleted += seen.Add;
        svc.Save();
        Assert.Equal(new[] { SaveStatus.Saved }, seen);
    }

    [Fact]
    public void Save_ReportsWriteFailed_WhenTheFileCannotBeReplaced()
    {
        var svc = new SettingsService(ConfigPath);
        svc.Load();
        File.Delete(ConfigPath);
        Directory.CreateDirectory(ConfigPath);   // a folder where the file must go: the move fails
        var seen = new List<SaveStatus>();
        svc.SaveCompleted += seen.Add;
        svc.Save();
        Assert.Equal(new[] { SaveStatus.WriteFailed }, seen);
    }

    [Fact]
    public void Save_ReportsBlocked_AfterTheFileFailedToLoad()
    {
        File.WriteAllText(ConfigPath, "{ \"global_Settings\": ");   // truncated: Load fails, Save must not overwrite it
        var svc = new SettingsService(ConfigPath);
        svc.Load();
        var seen = new List<SaveStatus>();
        svc.SaveCompleted += seen.Add;
        svc.Save();
        Assert.Equal(new[] { SaveStatus.BlockedAfterLoadError }, seen);
        Assert.Equal("{ \"global_Settings\": ", File.ReadAllText(ConfigPath));
    }

    // ── P96: a change made just before exit is saved ───────────────

    [Fact]
    public void ADelayedSave_StillPending_IsWrittenOnDispose()
    {
        var svc = new SettingsService(ConfigPath);
        svc.Load();
        svc.Settings.ShowSessionTimer = true;
        svc.SaveDelayed();
        svc.Dispose();   // the 200 ms timer has not fired
        Assert.True(SettingsService.ParseJson(File.ReadAllText(ConfigPath)).ShowSessionTimer);
    }

    [Fact]
    public void DisposeWithNothingPending_WritesNothing()
    {
        var svc = new SettingsService(ConfigPath);
        svc.Load();
        svc.Save();
        var seen = new List<SaveStatus>();
        svc.SaveCompleted += seen.Add;
        var old = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(ConfigPath, old);
        svc.Dispose();
        Assert.Empty(seen);
        Assert.Equal(old, File.GetLastWriteTimeUtc(ConfigPath));
    }

    [Fact]
    public void DisposeTwice_WritesOnce()
    {
        var svc = new SettingsService(ConfigPath);
        svc.Load();
        svc.Settings.ShowSessionTimer = true;
        svc.SaveDelayed();
        var seen = new List<SaveStatus>();
        svc.SaveCompleted += seen.Add;
        svc.Dispose();
        svc.Dispose();
        Assert.Equal(new[] { SaveStatus.Saved }, seen);
    }

    [Fact]
    public void ASaveThatFails_DoesNotThrowOutOfDispose()
    {
        var svc = new SettingsService(ConfigPath);
        svc.Load();
        File.Delete(ConfigPath);
        Directory.CreateDirectory(ConfigPath);   // a folder where the file must go: the move fails
        var seen = new List<SaveStatus>();
        svc.SaveCompleted += seen.Add;
        svc.SaveCompleted += _ => throw new InvalidOperationException("a subscriber that dies at exit");
        svc.SaveDelayed();
        var thrown = Record.Exception(svc.Dispose);
        Assert.Null(thrown);
        Assert.Equal(new[] { SaveStatus.WriteFailed }, seen);   // the save was tried
    }

    [Fact]
    public void AfterASave_NothingIsPending()
    {
        var svc = new SettingsService(ConfigPath);
        svc.Load();
        svc.Settings.ShowSessionTimer = true;
        svc.SaveDelayed();
        svc.Save();
        var seen = new List<SaveStatus>();
        svc.SaveCompleted += seen.Add;
        svc.Dispose();
        Assert.Empty(seen);
    }

    [Fact]
    public void ASettingsFileThatFailedToLoad_IsNeverOverwrittenAtExit()
    {
        const string broken = "{ \"global_Settings\": ";   // truncated: Load fails
        File.WriteAllText(ConfigPath, broken);
        var before = File.ReadAllBytes(ConfigPath);
        var svc = new SettingsService(ConfigPath);
        svc.Load();
        svc.Settings.ShowSessionTimer = true;
        var seen = new List<SaveStatus>();
        svc.SaveCompleted += seen.Add;
        svc.SaveDelayed();
        svc.Dispose();
        Assert.Equal(new[] { SaveStatus.BlockedAfterLoadError }, seen);
        Assert.Equal(before, File.ReadAllBytes(ConfigPath));
    }

    [Fact]
    public void Dispose_WaitsForASaveInFlight()
    {
        // A timer tick inside Save() has already cleared the pending flag, so only the lock shows it is running.
        // Hold the save lock the way that tick does, then check Dispose blocks on it. No sleeps: the thread's
        // state is polled until it is blocked (WaitSleepJoin) or finished (Unstarted/Stopped = it did not wait).
        var svc = new SettingsService(ConfigPath);
        svc.Load();
        var saveLock = typeof(SettingsService).GetField("_saveLock",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(svc)!;
        System.Threading.Thread? worker = null;
        System.Threading.Monitor.Enter(saveLock);
        try
        {
            worker = new System.Threading.Thread(svc.Dispose) { IsBackground = true };
            worker.Start();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while ((worker.ThreadState & (System.Threading.ThreadState.WaitSleepJoin | System.Threading.ThreadState.Stopped)) == 0
                   && clock.Elapsed < TimeSpan.FromSeconds(30))
                System.Threading.Thread.Yield();
            Assert.Equal(System.Threading.ThreadState.WaitSleepJoin, worker.ThreadState & System.Threading.ThreadState.WaitSleepJoin);
        }
        finally { System.Threading.Monitor.Exit(saveLock); }
        Assert.True(worker!.Join(TimeSpan.FromSeconds(30)));
    }

    // ── P96: Windows ends the session (Flush) ───────────────────────

    [Fact]
    public void Flush_WritesAChangeThatIsStillPending_OnceAndKeepsTheServiceUsable()
    {
        var svc = new SettingsService(ConfigPath);
        svc.Load();
        svc.Settings.ShowSessionTimer = true;
        svc.SaveDelayed();                                   // the 200 ms timer has not fired
        var seen = new List<SaveStatus>();
        svc.SaveCompleted += seen.Add;
        svc.Flush();
        Assert.Equal(new[] { SaveStatus.Saved }, seen);
        Assert.True(SettingsService.ParseJson(File.ReadAllText(ConfigPath)).ShowSessionTimer);

        svc.Flush();                                         // nothing is waiting any more
        Assert.Equal(new[] { SaveStatus.Saved }, seen);

        // A session that was cancelled goes on: a later change is still saved, by the timer or by Dispose.
        svc.Settings.ShowSessionTimer = false;
        svc.SaveDelayed();
        svc.Dispose();
        Assert.Equal(new[] { SaveStatus.Saved, SaveStatus.Saved }, seen);
        Assert.False(SettingsService.ParseJson(File.ReadAllText(ConfigPath)).ShowSessionTimer);
    }

    [Fact]
    public void Flush_WithNothingPending_WritesNothing()
    {
        var svc = new SettingsService(ConfigPath);
        svc.Load();
        svc.Save();
        var seen = new List<SaveStatus>();
        svc.SaveCompleted += seen.Add;
        var old = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(ConfigPath, old);
        svc.Flush();
        Assert.Empty(seen);
        Assert.Equal(old, File.GetLastWriteTimeUtc(ConfigPath));
    }

    [Fact]
    public void Flush_NeverOverwritesASettingsFileThatFailedToLoad()
    {
        const string broken = "{ \"global_Settings\": ";   // truncated: Load fails
        File.WriteAllText(ConfigPath, broken);
        var before = File.ReadAllBytes(ConfigPath);
        var svc = new SettingsService(ConfigPath);
        svc.Load();
        svc.Settings.ShowSessionTimer = true;
        var seen = new List<SaveStatus>();
        svc.SaveCompleted += seen.Add;
        svc.SaveDelayed();
        svc.Flush();
        Assert.Equal(new[] { SaveStatus.BlockedAfterLoadError }, seen);
        Assert.Equal(before, File.ReadAllBytes(ConfigPath));
    }

    [Fact]
    public void Flush_DoesNotThrow_WhenTheSaveFailsOrASubscriberDies()
    {
        var svc = new SettingsService(ConfigPath);
        svc.Load();
        File.Delete(ConfigPath);
        Directory.CreateDirectory(ConfigPath);               // a folder where the file must go: the move fails
        var seen = new List<SaveStatus>();
        svc.SaveCompleted += seen.Add;
        svc.SaveCompleted += _ => throw new InvalidOperationException("a subscriber that dies while Windows ends the session");
        svc.SaveDelayed();
        Assert.Null(Record.Exception(svc.Flush));            // it runs in an event handler of the session's end
        Assert.Equal(new[] { SaveStatus.WriteFailed }, seen);
    }

    [Fact]
    public void ThePendingFlag_IsCheckedAndClearedInsideTheSaveLock_AndTimerAndDisposeShareThatPath()
    {
        // Pin (source text): a flag read or cleared outside _saveLock lets a tick slip past Dispose (change lost
        // at exit) or write twice. SaveCore is the one path; the timer tick and Dispose both go through it.
        string src = File.ReadAllText(RepoPaths.File("Services", "SettingsService.cs"));
        int core = src.IndexOf("private void SaveCore(bool onlyIfPending)", StringComparison.Ordinal);
        Assert.True(core >= 0);
        int lockAt = src.IndexOf("lock (_saveLock)", core, StringComparison.Ordinal);
        int check = src.IndexOf("if (onlyIfPending && !_savePending) return;", core, StringComparison.Ordinal);
        int clear = src.IndexOf("_savePending = false;", core, StringComparison.Ordinal);
        Assert.True(lockAt > core && check > lockAt && clear > check);
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Matches(src, @"_savePending = false;").Count);   // cleared nowhere else
        Assert.DoesNotContain("if (_savePending)", src);
        Assert.Contains("Elapsed += (_, _) => SaveCore(onlyIfPending: true);", src);
        int dispose = src.IndexOf("public void Dispose()", StringComparison.Ordinal);
        Assert.True(src.IndexOf("SaveCore(onlyIfPending: true)", dispose, StringComparison.Ordinal) > dispose);
    }
}
