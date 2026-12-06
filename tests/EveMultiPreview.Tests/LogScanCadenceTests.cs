using System.IO;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>#122 (hostilerx): with 16 clients, frame rate dropped to zero whenever game-log lines flooded in, and only
/// while Read game logs was on; MultiPreview's CPU spiked with each drop. Any new line puts the reader on 50 ms polls,
/// and the folders were listed every 20th poll: every second in a fight, where one listing of a Gamelogs folder holding
/// tens of thousands of old logs costs 75-300 ms of a processor. The listing now runs on a clock, whatever the poll
/// speed, and a game log being created asks for one at once.</summary>
public class LogScanCadenceTests
{
    private static readonly string Code = SourceText.Code("Services", "LogMonitorService.cs");

    private static string Between(string from, string to)
    {
        int start = Code.IndexOf(from, StringComparison.Ordinal);
        Assert.True(start >= 0, from + " not found");
        return Code[start..Code.IndexOf(to, start, StringComparison.Ordinal)];
    }

    [Fact]
    public void The_folders_are_listed_every_five_seconds_however_fast_the_reader_polls()
    {
        Assert.Equal(5000, LogMonitorService.ScanEveryMs);
        var loop = Between("private async Task MonitorLoop(", "private void StartFileWatchers()");
        Assert.Contains("if (scanNow >= _nextScanAt)", loop);
        Assert.Contains("_nextScanAt = scanNow + ScanEveryMs;", loop);
        Assert.DoesNotContain("_pollInterval", loop[..loop.IndexOf("ScanForNewFiles();", StringComparison.Ordinal)]);   // not tied to the poll speed
    }

    [Fact]
    public void A_created_game_log_asks_for_a_scan_and_only_notes_it_on_the_watchers_thread()
    {
        Assert.Contains("TryCreateWatcher(_gameLogPath, new[] { \"*.txt\" }, OnGameLogCreated)", Code);
        var handler = Between("private void OnGameLogCreated(", "private void OnChatLogCreated(");
        int ask = handler.IndexOf("_scanRequested = true;", StringComparison.Ordinal);
        Assert.True(ask > 0 && handler.IndexOf("WakeReader();", StringComparison.Ordinal) > ask, "ask first, then wake");
        Assert.DoesNotContain("ScanForNewFiles", handler);
        Assert.Contains("if (_scanRequested) { _scanRequested = false; _nextScanAt = 0; }", Code);
    }

    [Fact]
    public void A_new_game_log_is_still_found_by_the_next_poll()
    {
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "mp-cadence-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            var game = Directory.CreateDirectory(Path.Combine(root, "Gamelogs")).FullName;
            var chat = Directory.CreateDirectory(Path.Combine(root, "Chatlogs")).FullName;
            var monitor = new LogMonitorService();
            monitor.Reconfigure(chat, game, chatEnabled: true, gameEnabled: true);
            monitor.PollOnce();
            File.WriteAllText(Path.Combine(game, "20261122_093000_1001.txt"),
                "------------------------------------------------------------\n  Gamelog\n  Listener: Pilot One\n  Session Started: 2026.11.22 09:30:00\n------------------------------------------------------------\n[ 2026.11.22 09:30:05 ] (None) Jumping from Jita to Perimeter\n");
            monitor.PollOnce();
            Assert.Equal("Perimeter", monitor.GetCharacterSystem("Pilot One"));
            monitor.Dispose();
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }
}
