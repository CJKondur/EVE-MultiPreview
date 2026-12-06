using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P30 and P31: log reading and stats logging follow the settings without a restart. Everything works in
/// temp folders: the log monitor is driven one pass at a time (PollOnce, its thread is never started), and both log
/// folders are always given, so EVE's real Documents\EVE\logs is never read.</summary>
public class LiveLogSettingsTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private string Folder(string name)
    {
        var path = Path.Combine(_dir.Path, name);
        Directory.CreateDirectory(path);
        return path;
    }

    private static void Append(string file, string line) => File.AppendAllText(file, line + "\r\n", new UTF8Encoding(false));

    /// <summary>A game log for Logi, header only, as EVE starts one.</summary>
    private static string GameLog(string folder, string listener = "Logi")
    {
        var log = Path.Combine(folder, "20261009_120000_90000001.txt");
        Append(log, "------------------------------------------------------------");
        Append(log, "  Gamelog");
        Append(log, $"  Listener: {listener}");
        Append(log, "  Session Started: 2026.10.09 12:00:00");
        Append(log, "------------------------------------------------------------");
        return log;
    }

    /// <summary>A chat Local log for Logi, header only.</summary>
    private static string LocalLog(string folder)
    {
        var log = Path.Combine(folder, "Local_20261009_120000_90000001.txt");
        Append(log, "---------------------------------------------------------------");
        Append(log, "  Channel ID:      local");
        Append(log, "  Channel Name:    Local");
        Append(log, "  Listener:        Logi");
        Append(log, "  Session started: 2026.10.09 12:00:00");
        Append(log, "---------------------------------------------------------------");
        return log;
    }

    private static int TrackedCount(LogMonitorService monitor) =>
        ((System.Collections.ICollection)typeof(LogMonitorService)
            .GetField("_trackedFiles", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(monitor)!).Count;

    private static string Convo(string who) => $"[ 2026.10.09 12:00:01 ] (None) {who} is inviting you to a conversation.";

    /// <summary>Review Focus 3: no alert line is read twice or skipped when the log settings change while reading.</summary>
    [Fact]
    public void LogFolderChange_NeitherRepeatsNorSkipsALine()
    {
        var chat = Folder("Chatlogs");
        var game = Folder("Gamelogs");
        var log = GameLog(game);
        LocalLog(chat);
        using var monitor = new LogMonitorService();
        monitor.SetCooldown(0);                                     // every line may alert: repeats would show
        var alerts = new List<string>();
        monitor.AlertTriggered += (character, type, _) => alerts.Add($"{character} {type}");

        monitor.Reconfigure(chat, game, chatEnabled: true, gameEnabled: true);   // not started: applied at once
        monitor.PollOnce();                                         // first read: the header, then the end of the file
        Append(log, Convo("Alpha"));
        monitor.PollOnce();
        Assert.Equal(new[] { "Logi convo_request" }, alerts);
        Assert.Equal(2, TrackedCount(monitor));                     // the game log and the chat log

        // Chat logs off: the game folder stays, so its file keeps its place; the chat file is let go.
        monitor.Reconfigure(chat, game, chatEnabled: false, gameEnabled: true);
        Append(log, Convo("Bravo"));                                // written while the change waits for the next pass
        monitor.PollOnce();
        Assert.Equal(2, alerts.Count);                              // Bravo once; Alpha not again
        Assert.Equal(1, TrackedCount(monitor));

        // The same settings again change nothing.
        monitor.Reconfigure(chat, game, chatEnabled: false, gameEnabled: true);
        monitor.PollOnce();
        Assert.Equal(2, alerts.Count);

        // Game logs off, then on: a line written while off is not read, and reading starts again at the end.
        monitor.Reconfigure(chat, game, chatEnabled: false, gameEnabled: false);
        monitor.PollOnce();
        Append(log, Convo("Charlie"));
        monitor.PollOnce();
        Assert.Equal(2, alerts.Count);
        monitor.Reconfigure(chat, game, chatEnabled: false, gameEnabled: true);
        monitor.PollOnce();
        Assert.Equal(2, alerts.Count);                              // Charlie was written while reading was off
        Append(log, Convo("Delta"));
        monitor.PollOnce();
        Assert.Equal(3, alerts.Count);
    }

    /// <summary>A moved game folder: the old folder's file is let go, the new one is read from its end.</summary>
    [Fact]
    public void NewGameFolder_IsReadFromNowOn()
    {
        var chat = Folder("Chatlogs");
        var oldLog = GameLog(Folder("Old"), "Oldie");
        var newFolder = Folder("New");
        using var monitor = new LogMonitorService();
        monitor.SetCooldown(0);
        var alerts = new List<string>();
        monitor.AlertTriggered += (character, _, _) => alerts.Add(character);
        monitor.Reconfigure(chat, Path.GetDirectoryName(oldLog), true, true);
        monitor.PollOnce();

        var newLog = GameLog(newFolder, "Newbie");
        monitor.Reconfigure(chat, newFolder, true, true);
        monitor.PollOnce();                                         // first read of the new folder's file
        Append(oldLog, Convo("Alpha"));                             // the old folder isn't read any more
        Append(newLog, Convo("Bravo"));
        monitor.PollOnce();
        Assert.Equal(new[] { "Newbie" }, alerts);                   // the new folder's character, once; never the old one
    }

    /// <summary>The same folder typed another way (case, slashes, a trailing separator) is the same folder: every line is read
    /// exactly once, and nothing is dropped or re-read.</summary>
    [Theory]
    [InlineData("case")]
    [InlineData("slashes")]
    [InlineData("trailing")]
    public void SameFolderRetyped_ReadsEveryLineOnce(string how)
    {
        var chat = Folder("Chatlogs");
        var game = Folder("Gamelogs");
        var log = GameLog(game);
        using var monitor = new LogMonitorService();
        monitor.SetCooldown(0);
        int alerts = 0;
        monitor.AlertTriggered += (_, _, _) => alerts++;
        monitor.Reconfigure(chat, game, true, true);
        monitor.PollOnce();
        Append(log, Convo("Alpha"));
        monitor.PollOnce();
        Assert.Equal(1, alerts);

        var retyped = how switch
        {
            "case" => game.ToUpperInvariant(),
            "slashes" => game.Replace('\\', '/'),
            _ => game + Path.DirectorySeparatorChar,
        };
        Assert.True(Directory.Exists(retyped));
        monitor.Reconfigure(chat, retyped, true, true);
        Append(log, Convo("Bravo"));                                // written while the change waits
        monitor.PollOnce();
        Assert.Equal(2, alerts);
        Assert.Equal(1, TrackedCount(monitor));                     // one entry for the file, however the folder is spelled
        Append(log, Convo("Charlie"));
        monitor.PollOnce();
        Assert.Equal(3, alerts);
    }

    [Fact]
    public void ResolveFolders_IsWhatStartAlwaysRead()
    {
        var chat = Folder("Chatlogs");
        var missing = Path.Combine(_dir.Path, "nope");
        var base_ = Path.Combine(_dir.Path, "EVE", "logs");
        Assert.Equal((chat, Path.Combine(base_, "Gamelogs")), LogMonitorService.ResolveFolders(base_, chat, missing, true, true));
        Assert.Equal(("", Path.Combine(base_, "Gamelogs")), LogMonitorService.ResolveFolders(base_, chat, "", false, true));
        Assert.Equal((Path.Combine(base_, "Chatlogs"), ""), LogMonitorService.ResolveFolders(base_, null, null, true, false));
    }

    // ── Stats logging (IDEAS P31) ──

    private static string OldStatsFile(TempDir dir)
    {
        var file = dir.File("StatLog_Logi_2026-08-01.csv");
        File.WriteAllText(file, "Timestamp,Type,Amount\r\n");
        File.SetLastWriteTime(file, DateTime.Now.AddDays(-40));
        return file;
    }

    /// <summary>A keep time of 0 or less used to make "now" the cutoff, deleting every stats file at each start.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public void KeepTimeOfZeroOrLess_DeletesNothing(int days)
    {
        var file = OldStatsFile(_dir);
        new StatTrackerService().SetCsvLogging(true, _dir.Path, days);
        Assert.True(File.Exists(file));
    }

    [Fact]
    public void Logging_FollowsSettingsWithoutARestart()
    {
        var tracker = new StatTrackerService();
        tracker.SetCsvLogging(false, _dir.Path, 30);
        tracker.RecordDamage("Logi", 100, isIncoming: true);
        Assert.Empty(Directory.GetFiles(_dir.Path));
        tracker.SetCsvLogging(true, _dir.Path, 30);                 // what App now does after every settings change
        tracker.RecordDamage("Logi", 100, isIncoming: true);
        Assert.Single(Directory.GetFiles(_dir.Path, "StatLog_Logi_*.csv"));
    }

    /// <summary>The old settings window saves on every keystroke: editing 30 to 14 briefly applies 1. A live change must
    /// never delete a month of files, so cleanup runs at startup only.</summary>
    [Fact]
    public void LiveKeepTimeChange_NeverDeletesAnything()
    {
        var tracker = new StatTrackerService();
        tracker.SetCsvLogging(true, _dir.Path, 30);                 // startup: nothing old yet
        var file = OldStatsFile(_dir);
        tracker.SetCsvLogging(true, _dir.Path, 30);                 // another setting changed: nothing happens
        Assert.True(File.Exists(file));
        tracker.SetCsvLogging(true, _dir.Path, 1);                  // 30 -> 1 on the way to 14
        Assert.True(File.Exists(file));
        tracker.SetCsvLogging(false, _dir.Path, 1);
        tracker.SetCsvLogging(true, _dir.Path, 1);                  // logging off and on again
        Assert.True(File.Exists(file));
    }

    [Fact]
    public void Startup_DeletesFilesOlderThanTheKeepTime()
    {
        var file = OldStatsFile(_dir);
        new StatTrackerService().SetCsvLogging(true, _dir.Path, 30);
        Assert.False(File.Exists(file));
    }
}
