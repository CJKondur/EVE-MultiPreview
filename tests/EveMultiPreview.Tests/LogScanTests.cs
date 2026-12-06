using System.Collections.Generic;
using System.IO;
using System.Linq;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>Which log files a scan takes on (LogMonitorService.RecentGameLogs and NewestLocalLogs). The scan used to ask
/// Windows about every file in the folder, every time; it now reads the times from one listing of the folder. What it
/// picks must be what it always picked. Every file is in a temp folder; EVE's real logs are never read.</summary>
public class LogScanTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 10, 9, 14, 0, 0);

    private readonly TempDir _t = new();
    public void Dispose() => _t.Dispose();

    /// <summary>A file last written (and, unless given, created) at a known time.</summary>
    private string Put(string name, DateTime written, DateTime? created = null)
    {
        var path = _t.File(name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "log");
        File.SetCreationTime(path, created ?? written);
        File.SetLastWriteTime(path, written);
        return path;
    }

    /// <summary>The expression ScanForNewFiles used for game logs before the change, word for word.</summary>
    private static List<string> GameLogsAsBefore(string folder, DateTime now)
    {
        var cutoff = now - TimeSpan.FromMinutes(30);
        return Directory.GetFiles(folder, "*.txt")
            .Select(f => new { Path = f, MTime = File.GetLastWriteTime(f) })
            .Where(x => x.MTime >= cutoff)
            .OrderByDescending(x => x.MTime)
            .Take(50)
            .Select(x => Path.GetFullPath(x.Path))
            .ToList();
    }

    /// <summary>The rule for Local chat logs, written out on its own (P51): the twelve newest, plus every other one
    /// written in the last 30 minutes, at most 50, newest first. (Before P51 it was just the twelve newest.)</summary>
    private static List<string> LocalLogsAsBefore(string folder, DateTime now)
    {
        var cutoff = now - TimeSpan.FromMinutes(30);
        var newest = Directory.GetFiles(folder, "Local_*.txt")
            .Select(f => new { Path = Path.GetFullPath(f), MTime = File.GetLastWriteTime(f) })
            .OrderByDescending(x => x.MTime)
            .ToList();
        return newest.Where((x, i) => i < 12 || x.MTime >= cutoff).Take(50).Select(x => x.Path).ToList();
    }

    [Fact]
    public void GameLogs_AreTheOnesWrittenInTheLastHalfHour_NewestFirst()
    {
        var five = Put("20261009_135500_1.txt", Now.AddMinutes(-5));
        var edge = Put("20261009_133000_2.txt", Now.AddMinutes(-30));                 // exactly half an hour: still in
        var two = Put("Local_20261009_135800_3.txt", Now.AddMinutes(-2));             // any *.txt in the game folder, as before
        Put("20261009_132959_4.txt", Now.AddMinutes(-30).AddSeconds(-1));             // a second too old
        Put("20260101_120000_5.txt", new DateTime(2026, 1, 1, 12, 0, 0));
        Put("20261009_135900_6.log", Now.AddMinutes(-1));                             // not a .txt
        Put("20261009_135900_7.txt.bak", Now.AddMinutes(-1));
        Put(Path.Combine("older", "20261009_135900_8.txt"), Now.AddMinutes(-1));      // not in the folder itself

        Assert.Equal(new[] { two, five, edge }, LogMonitorService.RecentGameLogs(_t.Path, Now));
        Assert.Empty(LogMonitorService.RecentGameLogs(_t.Path, Now.AddHours(2)));     // "now" is what it is given
    }

    [Fact]
    public void GameLogs_AreCappedAtFifty()
    {
        var files = Enumerable.Range(0, 60).Select(i => Put($"20261009_13{i:00}00_{i}.txt", Now.AddSeconds(-i))).ToList();

        var taken = LogMonitorService.RecentGameLogs(_t.Path, Now);

        Assert.Equal(LogMonitorService.GameLogsTaken, taken.Count);
        Assert.Equal(files.Take(50), taken);                                          // the fifty newest, newest first
    }

    [Fact]
    public void LocalLogs_AreTheTwelveNewest_HoweverOld()
    {
        // Fifteen Local logs a day apart, the oldest two weeks back: age is no limit for these, only the count.
        var locals = Enumerable.Range(0, 15).Select(i => Put($"Local_202609{30 - i:00}_120000_{i}.txt", Now.AddDays(-i))).ToList();
        Put("Corp_20261009_120000_1.txt", Now);                                       // another channel
        Put("Local.txt", Now);                                                        // no underscore: not a Local log
        Put("Local_20261009_120000_9.log", Now);
        var lower = Put("local_20261009_130000_2.txt", Now.AddMinutes(-1));           // Windows matches names without case

        var taken = LogMonitorService.NewestLocalLogs(_t.Path, Now);

        Assert.Equal(LogMonitorService.LocalLogsTaken, taken.Count);
        Assert.Equal(new[] { locals[0], lower }.Concat(locals.Skip(1).Take(10)), taken);
    }

    /// <summary>P51: more than twelve characters logged in lately; each one's Local log is read, not only the twelve newest.</summary>
    [Fact]
    public void LocalLogs_WrittenInTheLastThirtyMinutes_AreAllTaken()
    {
        var locals = Enumerable.Range(0, 15).Select(i => Put($"Local_20261009_1300{i:00}_{i}.txt", Now.AddMinutes(-i))).ToList();

        Assert.Equal(locals, LogMonitorService.NewestLocalLogs(_t.Path, Now));          // all 15, newest first
    }

    /// <summary>The floor stays: past the twelfth, a log older than the window is left out.</summary>
    [Fact]
    public void LocalLogs_OlderThanThirtyMinutes_BeyondTheTwelfth_AreLeftOut()
    {
        var recent = Enumerable.Range(1, 12).Select(i => Put($"Local_20261009_1300{i:00}_{i}.txt", Now.AddMinutes(-i))).ToList();
        Put("Local_20261009_123000_13.txt", Now.AddMinutes(-31));

        Assert.Equal(recent, LogMonitorService.NewestLocalLogs(_t.Path, Now));
    }

    /// <summary>The window's edge is in (>=), as it is for game logs.</summary>
    [Fact]
    public void ALocalLogExactlyThirtyMinutesOld_IsTaken()
    {
        var recent = Enumerable.Range(1, 12).Select(i => Put($"Local_20261009_1300{i:00}_{i}.txt", Now.AddMinutes(-i))).ToList();
        var edge = Put("Local_20261009_133000_13.txt", Now.AddMinutes(-30));
        Put("Local_20261009_132959_14.txt", Now.AddMinutes(-30).AddSeconds(-1));        // a second too old

        Assert.Equal(recent.Append(edge), LogMonitorService.NewestLocalLogs(_t.Path, Now));
    }

    [Fact]
    public void TheNumberTaken_IsCappedAtFifty()
    {
        var locals = Enumerable.Range(0, 60).Select(i => Put($"Local_20261009_{i:000000}_{i}.txt", Now.AddSeconds(-i))).ToList();

        var taken = LogMonitorService.NewestLocalLogs(_t.Path, Now);

        Assert.Equal(LogMonitorService.GameLogsTaken, taken.Count);
        Assert.Equal(locals.Take(50), taken);
    }

    /// <summary>The same folder through the old expressions and the new functions: the same files in the same order,
    /// spelled the same way, also for a folder path with a trailing separator or a "." in it.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("\\")]
    [InlineData("\\.\\")]
    public void TheScan_PicksWhatItAlwaysPicked(string folderSuffix)
    {
        var random = new Random(20261009);
        for (int i = 0; i < 140; i++)                                                 // many sessions, on both sides of the half-hour edge
            Put($"20261009_{i:000000}_{i}.txt", DateTime.Now.AddSeconds(-random.Next(0, 3000)));
        for (int i = 0; i < 40; i++)                                                  // old logs, long closed
            Put($"2025{1 + i % 12:00}01_120000_{i}.txt", new DateTime(2025, 1 + i % 12, 1 + i % 28, 12, 0, 0));
        for (int i = 0; i < 20; i++)
            Put($"Local_20261009_{i:000000}_{i}.txt", DateTime.Now.AddMinutes(-random.Next(0, 5000)));
        for (int i = 0; i < 14; i++)                                                  // more than twelve characters logged in lately (P51)
            Put($"Local_20261010_{i:000000}_{i}.txt", DateTime.Now.AddMinutes(-random.Next(0, 25)));
        Put("notes.md", DateTime.Now);
        var folder = _t.Path + folderSuffix;
        var now = DateTime.Now;

        var game = LogMonitorService.RecentGameLogs(folder, now);
        var local = LogMonitorService.NewestLocalLogs(folder, now);

        Assert.Equal(GameLogsAsBefore(folder, now), game);
        Assert.Equal(LocalLogsAsBefore(folder, now), local);
        Assert.Equal(50, game.Count);
        Assert.True(local.Count >= 14);                                               // the window lets more than twelve through
        Assert.All(game.Concat(local), path => Assert.Equal(Path.GetFullPath(path), path));
        Assert.All(game.Concat(local), path => Assert.StartsWith(_t.Path + Path.DirectorySeparatorChar, path));
    }

    /// <summary>EVE keeps a session's log open and appends to it, and Windows only updates a file's line in the folder
    /// listing when a handle on it closes: the listing can show a running client's log as last written an hour ago.
    /// Such a log is still found, as it was when every file was asked itself. (Without that, a client that was already
    /// running when MultiPreview started would get no alerts.)</summary>
    [Fact]
    public void ALogAClientStillHasOpen_IsFound_ThoughTheFolderListsItAsOld()
    {
        var log = Put("20261009_120000_90000001.txt", DateTime.Now.AddHours(-1));     // the session began an hour ago
        var local = Put("Local_20261009_120000_90000001.txt", DateTime.Now.AddHours(-1));
        for (int i = 0; i < 12; i++)                                                  // twelve Local logs of sessions that ended since
            Put($"Local_20261009_12{i:00}00_{i}.txt", DateTime.Now.AddMinutes(-50 + i));
        using var client = new FileStream(log, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        using var chat = new FileStream(local, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        client.Write("a line\r\n"u8);
        client.Flush();                                                               // written, and the handle stays open
        chat.Write("a line\r\n"u8);
        chat.Flush();
        var now = DateTime.Now;

        // The new functions first: asking the files (as the old expressions do) would itself refresh the listing.
        var game = LogMonitorService.RecentGameLogs(_t.Path, now);
        var locals = LogMonitorService.NewestLocalLogs(_t.Path, now);

        Assert.Contains(log, game);
        Assert.Equal(local, locals[0]);                                               // the newest of all, not pushed out by the twelve
        Assert.Equal(GameLogsAsBefore(_t.Path, now), game);
        Assert.Equal(LocalLogsAsBefore(_t.Path, now), locals);
    }

    /// <summary>Only a log with a sign of life in the last 7 days is asked itself; the thousands of older ones are taken
    /// as the folder lists them, which is what makes the scan cheap. A session can't be older than that: EVE's daily
    /// downtime ends every one.</summary>
    [Fact]
    public void OnlyALogThatMayStillBeOpen_IsAskedItself()
    {
        Assert.Equal(TimeSpan.FromDays(7), LogMonitorService.OpenLogLookback);
        var longAgo = Now.AddDays(-400);
        Assert.False(LogMonitorService.MayStillBeOpen(created: longAgo, listedAsWritten: longAgo.AddHours(3), Now));   // an old, closed session
        Assert.False(LogMonitorService.MayStillBeOpen(Now.AddDays(-7).AddSeconds(-1), Now.AddDays(-7).AddSeconds(-1), Now));
        Assert.True(LogMonitorService.MayStillBeOpen(created: Now.AddHours(-3), listedAsWritten: Now.AddHours(-3), Now));   // today's session, listed as it began
        Assert.True(LogMonitorService.MayStillBeOpen(created: longAgo, listedAsWritten: Now.AddDays(-2), Now));       // an old file something wrote to lately
        Assert.True(LogMonitorService.MayStillBeOpen(Now.AddDays(-7), longAgo, Now));                                  // the edge is in
    }

    /// <summary>A log that is old on both counts keeps the time the folder lists, and stays out, as it always did.</summary>
    /// <summary>P51: the scan used to run the owner check (a regex) on every Local log of the folder, about 24,000 of
    /// them, though the list is newest first and the walk can stop at the first stale log past the twelve. What it
    /// takes is pinned by the tests above (the same lists as before); this pins the early stop itself, which no result
    /// shows. The owner filter must stay in front of the rank, as the rank counts only logs that are a Local's.</summary>
    [Fact]
    public void TheLocalLogWalk_StopsAtTheFirstStaleLogPastTheTwelve_AfterTheOwnerFilter()
    {
        var code = SourceText.Code("Services", "LogMonitorService.cs");
        int at = code.IndexOf("public static IReadOnlyList<string> NewestLocalLogs(", StringComparison.Ordinal);
        Assert.True(at > 0);
        var body = code[at..code.IndexOf("ToList();", at, StringComparison.Ordinal)];
        int owner = body.IndexOf("ChannelLogOwner(", StringComparison.Ordinal);
        int stop = body.IndexOf(".TakeWhile(", StringComparison.Ordinal);
        Assert.True(owner > 0 && stop > owner, "the owner filter, then the early stop");
        Assert.DoesNotContain("rank < LocalLogsTaken", body[..stop]);
        Assert.Contains("rank < LocalLogsTaken", body[stop..]);
    }

    [Fact]
    public void OldLogs_AreTakenAsListed()
    {
        var old = Now.AddDays(-30);
        Put("20260909_120000_1.txt", old.AddHours(2), created: old);
        Put("Local_20260909_120000_1.txt", old.AddHours(2), created: old);
        var today = Put("Local_20261009_120000_2.txt", Now.AddMinutes(-90));

        Assert.Empty(LogMonitorService.RecentGameLogs(_t.Path, Now));
        Assert.Equal(new[] { today, _t.File("Local_20260909_120000_1.txt") }, LogMonitorService.NewestLocalLogs(_t.Path, Now));
    }
}
