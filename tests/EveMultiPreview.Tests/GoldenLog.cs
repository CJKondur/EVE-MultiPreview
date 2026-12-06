using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>Drives the real log monitor with one log line at a time (IDEAS #24). It writes a game log and a Local
/// chat log into a temp folder the way an EVE client does (a UTF-8 game log; a UTF-16 chat log whose message lines
/// each start with U+FEFF; CRLF line ends), lets the monitor read them with PollOnce (its thread is never started),
/// and records every event the monitor raises as a short token. EVE's real log folders are never read.</summary>
public sealed class GoldenLog : IDisposable
{
    /// <summary>The character both logs belong to: the pool's listener.</summary>
    public static string Listener => LogFixtures.Listener;

    private readonly TempDir _dir = new();
    private readonly List<string> _events = new();
    private readonly string _gameLog;
    private readonly string _chatLog;

    /// <summary>The monitor under test, for a test that sets it up further before the first line.</summary>
    public LogMonitorService Monitor { get; } = new();

    /// <summary>The two folders the monitor reads (in the temp folder), for a test that writes a log of its own there.</summary>
    public string GameFolder => Path.GetDirectoryName(_gameLog)!;
    public string ChatFolder => Path.GetDirectoryName(_chatLog)!;

    /// <summary>Lets the monitor read once, and returns what it raised.</summary>
    public IReadOnlyList<string> Poll()
    {
        _events.Clear();
        Monitor.PollOnce();
        return _events.ToList();
    }

    /// <param name="pveMode">PvE mode: hits and tackle from NPCs raise no alert.</param>
    /// <param name="headerKey">The word before the character's name in both log headers ("Listener" in English).</param>
    /// <param name="colon">The colon after it (":" or the full-width "：").</param>
    /// <param name="gameBefore">Lines the game log already holds when the monitor first reads it.</param>
    /// <param name="chatBefore">Message lines the Local chat log already holds when the monitor first reads it.</param>
    public GoldenLog(bool pveMode = false, string headerKey = "Listener", string colon = ":", string[]? gameBefore = null, params string[] chatBefore)
    {
        var game = Directory.CreateDirectory(Path.Combine(_dir.Path, "Gamelogs")).FullName;
        var chat = Directory.CreateDirectory(Path.Combine(_dir.Path, "Chatlogs")).FullName;
        _gameLog = Path.Combine(game, "20260101_000000_9900000001.txt");
        _chatLog = Path.Combine(chat, "Local_20260101_000000_9900000001.txt");

        File.WriteAllText(_gameLog,
            "------------------------------------------------------------\r\n" +
            "  Gamelog\r\n" +
            $"  {headerKey}{colon} {Listener}\r\n" +
            "  Session Started: 2026.01.01 00:00:00\r\n" +
            "------------------------------------------------------------\r\n" +
            string.Concat((gameBefore ?? Array.Empty<string>()).Select(l => l + "\r\n")), new UTF8Encoding(false));
        // Encoding.Unicode writes the byte order mark a chat log starts with.
        File.WriteAllText(_chatLog,
            "\r\n\r\n\r\n\r\n" +
            "        ---------------------------------------------------------------\r\n\r\n" +
            "          Channel ID:      local\r\n" +
            "          Channel Name:    Local\r\n" +
            $"          {headerKey}{colon}        {Listener}\r\n" +
            "          Session started: 2026.01.01 00:00:00\r\n" +
            "        ---------------------------------------------------------------\r\n\r\n" +
            string.Concat(chatBefore.Select(ChatLine)), Encoding.Unicode);

        Monitor.SetCooldown(0);           // every line may alert: one line, one answer
        Monitor.PveMode = pveMode;
        Monitor.AlertTriggered += (who, type, severity) => Add(who, $"alert:{type}:{severity}");
        Monitor.SystemChanged += (who, system) => Add(who, $"system:{system}");
        Monitor.DamageReceived += d => Add(d.CharacterName, d.IsNpc ? "damage_in:npc" : "damage_in:player");
        Monitor.DamageDealt += d => Add(d.CharacterName, "damage_out");
        Monitor.RepairReceived += r => Add(r.CharacterName, $"repair_{(r.IsIncoming ? "in" : "out")}:{r.RepairType}");
        Monitor.MiningYield += m => Add(m.CharacterName, $"mining:{m.MineType}:{m.Amount}:{m.OreType}");
        Monitor.BountyReceived += b => Add(b.CharacterName, "bounty");

        Monitor.Reconfigure(chat, game, chatEnabled: true, gameEnabled: true);   // not started: applied at once
        Monitor.PollOnce();               // the first read takes the headers and goes to the end of both files
    }

    /// <summary>What the monitor raised while it first read the two logs (the system a chat log already named).</summary>
    public IReadOnlyList<string> AtStart => _events.ToList();

    /// <summary>An event for another character than the log's own shows as such, so a wrong name fails the test.</summary>
    private void Add(string who, string token) => _events.Add(who == Listener ? token : $"{token} for '{who}'");

    /// <summary>A chat message line as EVE writes it: U+FEFF first, CRLF last.</summary>
    private static string ChatLine(string line) => "\uFEFF" + line + "\r\n";

    /// <summary>Appends lines to the game log, lets the monitor read once, and returns what it raised.</summary>
    public IReadOnlyList<string> Game(params string[] lines) =>
        Append(_gameLog, string.Concat(lines.Select(l => l + "\r\n")), new UTF8Encoding(false));

    /// <summary>Appends message lines to the Local chat log, lets the monitor read once, and returns what it raised.</summary>
    public IReadOnlyList<string> Chat(params string[] lines) =>
        Append(_chatLog, string.Concat(lines.Select(ChatLine)), new UnicodeEncoding(bigEndian: false, byteOrderMark: false));

    /// <summary>Appends text to the game log exactly as given (no line break added), reads once, and returns what it raised.</summary>
    public IReadOnlyList<string> GameRaw(string text) =>
        Append(_gameLog, text, new UTF8Encoding(false));

    /// <summary>Appends text to the Local chat log exactly as given (no U+FEFF or line break added), reads once, and returns what it raised.</summary>
    public IReadOnlyList<string> ChatRaw(string text) =>
        Append(_chatLog, text, new UnicodeEncoding(bigEndian: false, byteOrderMark: false));

    /// <summary>Appends raw bytes to the Local chat log (to end a write in the middle of a UTF-16 character), reads once, and returns what it raised.</summary>
    public IReadOnlyList<string> ChatBytes(params byte[] bytes)
    {
        _events.Clear();
        using (var fs = new FileStream(_chatLog, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
            fs.Write(bytes, 0, bytes.Length);
        Monitor.PollOnce();
        return _events.ToList();
    }

    private IReadOnlyList<string> Append(string file, string text, Encoding encoding)
    {
        _events.Clear();
        File.AppendAllText(file, text, encoding);
        Monitor.PollOnce();
        return _events.ToList();
    }

    public void Dispose()
    {
        Monitor.Dispose();
        _dir.Dispose();
    }
}
