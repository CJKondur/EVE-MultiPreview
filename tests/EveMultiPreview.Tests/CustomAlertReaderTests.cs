using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #8: custom rules in the log monitor's reader. Every log here is written by the test into a temp
/// folder, with the invented names of Fixtures/logs/pool.json; the monitor is driven with PollOnce and its thread is
/// never started. The golden-log suite (GoldenLogTests) runs with no rules and is not touched: it is the proof that
/// the reader does what it did while no rule is on.</summary>
public class CustomAlertReaderTests : IDisposable
{
    private const string RuleAlert = "alert:custom:ab12cd34:warning";
    private readonly TempDir _t = new();
    public void Dispose() => _t.Dispose();

    private ErrorLog Errors() => new(() => _t.File("error_log.txt"));
    private static string Stamp => $"[ {LogFixtures.Timestamp} ] ";
    private static string Listener => LogFixtures.Listener;
    private static string Alpha => LogFixtures.Pool["char"][0];
    private static string Hit => LogFixtures.English.First(l => l.Shape == "combat.hit.in.player").Line;

    private static CustomAlertRule Rule(string pattern, bool regex = false, string? channel = null, string id = "ab12cd34") => new()
    {
        Id = id, Name = "A rule", Enabled = true, Pattern = pattern, Kind = regex ? CustomRules.KindRegex : CustomRules.KindText,
        Source = channel == null ? CustomRules.SourceGame : CustomRules.SourceChat, Channel = channel ?? "",
    };

    private CustomAlertEngine? Engine(params CustomAlertRule[] rules) => CustomAlertEngine.Build(rules, Errors());

    /// <summary>A chat channel's log as EVE writes it: UTF-16 with a byte order mark, a header that names the
    /// listener, every message line behind U+FEFF, CRLF line ends.</summary>
    private static string ChannelLog(GoldenLog golden, string channel, string listener, string id = "9900000001", params string[] before) =>
        ChannelLogOf(golden, channel, listener, id, "20260101_000000", before);

    /// <summary>The same for any session: <paramref name="session"/> is the date and time in the log's name. With no
    /// <paramref name="listener"/> the header names nobody.</summary>
    private static string ChannelLogOf(GoldenLog golden, string channel, string? listener, string id, string session, params string[] before)
    {
        var path = Path.Combine(golden.ChatFolder, $"{channel}_{session}_{id}.txt");
        File.WriteAllText(path,
            "\r\n\r\n\r\n\r\n" +
            "        ---------------------------------------------------------------\r\n\r\n" +
            "          Channel ID:      -1\r\n" +
            $"          Channel Name:    {channel}\r\n" +
            (listener == null ? "" : $"          Listener:        {listener}\r\n") +
            "          Session started: 2026.01.01 00:00:00\r\n" +
            "        ---------------------------------------------------------------\r\n\r\n" +
            string.Concat(before.Select(Message)), Encoding.Unicode);
        return path;
    }

    /// <summary>Says when a log was created and last written: what the monitor reads from the folder's listing.</summary>
    private static void Dated(string log, DateTime when)
    {
        File.SetCreationTime(log, when);
        File.SetLastWriteTime(log, when);
    }

    private static string Message(string line) => ((char)0xFEFF) + line + "\r\n";

    /// <summary>Appends message lines to a channel's log, as the client does.</summary>
    private static void Say(string log, params string[] lines) =>
        File.AppendAllText(log, string.Concat(lines.Select(Message)), new UnicodeEncoding(bigEndian: false, byteOrderMark: false));

    /// <summary>Appends text as it is: a line without U+FEFF is what the second line of a long message looks like.</summary>
    private static void Raw(string log, string text) =>
        File.AppendAllText(log, text, new UnicodeEncoding(bigEndian: false, byteOrderMark: false));

    /// <summary>The names of the logs the monitor has taken on.</summary>
    private static List<string> Tracked(LogMonitorService monitor)
    {
        var files = (IDictionary)typeof(LogMonitorService).GetField("_trackedFiles", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(monitor)!;
        return files.Keys.Cast<string>().Select(f => Path.GetFileName(f)!).OrderBy(f => f, StringComparer.Ordinal).ToList();
    }

    private static readonly string[] TheTwoGoldenLogs = { "20260101_000000_9900000001.txt", "Local_20260101_000000_9900000001.txt" };

    // ── no rules: the reader does what it did ──

    [Fact]
    public void WithNoRules_NoChannelLogIsTakenOn_AndNothingMoreIsRaised()
    {
        using var golden = new GoldenLog();
        var fleet = ChannelLog(golden, "Fleet", Listener);
        Assert.Empty(golden.Poll());
        Say(fleet, Stamp + Alpha + " > cyno up", Stamp + "EVE System > Channel changed to Local : Amarr");
        Assert.Empty(golden.Poll());
        Assert.Equal(TheTwoGoldenLogs, Tracked(golden.Monitor));
        Assert.Equal(new[] { "alert:attack:critical", "damage_in:player" }.OrderBy(e => e), golden.Game(Hit).OrderBy(e => e));
    }

    /// <summary>Review Focus: the hot path. ProcessLine asks for rules in one statement, once a line; what was there
    /// before stands behind it unchanged; the reading loop itself knows nothing of rules; the scan asks once a scan;
    /// and the event every consumer listens to keeps its three strings.</summary>
    [Fact]
    public void TheReader_AsksForRulesInOnePlaceALine_AndOnePlaceAScan()
    {
        var code = File.ReadAllText(RepoPaths.File("Services", "LogMonitorService.cs")).Replace("\r\n", "\n");
        string Between(string from, string to)
        {
            int start = code.IndexOf(from, StringComparison.Ordinal);
            return code[start..code.IndexOf(to, start, StringComparison.Ordinal)];
        }

        var processLine = Between("private void ProcessLine(string line, LogFileState state)", "public const string LocalChannel");
        Assert.Single(Regex.Matches(processLine, "_customRules"));
        Assert.Contains("if (_customRules is { } rules) { ProcessLineWithRules(line, state, character, rules); return; }", processLine);
        Assert.Matches(@"return; \}\s*if \(state\.Type == LogType\.ChatLog\)\s*\{\s*ParseChatLogLine\(line, character\);\s*\}\s*else\s*\{\s*ParseGameLogLine\(line, character\);\s*\}\s*\}", processLine);

        var reader = Between("private void ReadNewLines()", "void RecordBadLine(");
        Assert.DoesNotContain("_customRules", reader);
        Assert.DoesNotContain("CustomAlert", reader);
        Assert.Single(Regex.Matches(reader, @"state\.Channel"));
        Assert.Single(Regex.Matches(reader, @"state\.Listener"));

        var scan = Between("private void ScanForNewFiles()", "private void ReadNewLines()");
        Assert.Single(Regex.Matches(scan, "_customRules"));
        Assert.Contains("if (_customRules is { Channels.Count: > 0 } channelRules) newFiles += TrackRuleChannels(channelRules);", scan);

        Assert.Single(Regex.Matches(code, @"\b_customRules = "));          // written in one place: between two reads
        Assert.Contains("public event Action<string, string, string>? AlertTriggered;", code);
    }

    /// <summary>Review Focus: with rules on, every English golden line raises what it raised without them, in the
    /// same order; a rule's alert comes behind. The message names a shape, never a line.</summary>
    [Fact]
    public void EveryEnglishGoldenLine_RaisesTheSameBuiltInEvents_WithCatchAllRulesOn()
    {
        IReadOnlyList<string> Raised(LogShape shape, string line, bool pveMode, bool rules)
        {
            using var golden = new GoldenLog(pveMode);
            if (rules) golden.Monitor.SetCustomRules(Engine(Rule(".", regex: true), Rule(".", regex: true, channel: "Local", id: "ef56ab78")));
            return shape.Log == "chat" ? golden.Chat(line) : golden.Game(line);
        }

        var shapes = LogFixtures.Shapes.ToDictionary(s => s.Id);
        var wrong = new List<string>();
        int lines = 0;
        foreach (var entry in LogFixtures.English)
        {
            if (!shapes.TryGetValue(entry.Shape, out var shape)) continue;
            foreach (bool pveMode in new[] { false, true })
            {
                var without = Raised(shape, entry.Line, pveMode, rules: false);
                var with = Raised(shape, entry.Line, pveMode, rules: true);
                var behind = with.Skip(without.Count).ToList();
                string expected = shape.Log == "chat" ? "alert:custom:ef56ab78:warning" : RuleAlert;
                lines++;
                if (!with.Take(without.Count).SequenceEqual(without) || !behind.SequenceEqual(new[] { expected }))
                    wrong.Add($"{shape.Id}{(pveMode ? " in PvE mode" : "")}");
            }
        }
        Assert.True(lines > 100, "the fixtures were not read: the test proves nothing");
        Assert.True(wrong.Count == 0, "Not the same events with rules on: " + string.Join(", ", wrong.Distinct()));
    }

    // ── game rules ──

    [Fact]
    public void AGameRule_RaisesItsAlertBehindTheBuiltInOnes_WithTheTextItSaw()
    {
        using var golden = new GoldenLog();
        var seen = new List<string?>();
        golden.Monitor.AlertTriggered += (_, type, _) => seen.Add($"{type}|{golden.Monitor.RaisingCustomText}");
        golden.Monitor.SetCustomRules(Engine(Rule("cloak deactivates")));

        Assert.Equal(new[] { RuleAlert }, golden.Game(Stamp + "(notify) Your <b>cloak</b>  deactivates due to proximity to a nearby Stargate."));
        Assert.Equal(new[] { "custom:ab12cd34|(notify) Your cloak deactivates due to proximity to a nearby Stargate." }, seen);
        Assert.Null(golden.Monitor.RaisingCustomText);                       // only while the alert is being raised

        // A line the rule doesn't match raises what it always raised, and a built-in alert carries no text.
        seen.Clear();
        var hit = golden.Game(Hit);
        Assert.DoesNotContain(RuleAlert, hit);
        Assert.Contains("alert:attack:critical", hit);
        Assert.Equal(new[] { "attack|" }, seen);
        // A game rule reads no chat: the same words in Local raise nothing.
        Assert.Empty(golden.Chat(Stamp + Alpha + " > my cloak deactivates"));
        Assert.Equal(TheTwoGoldenLogs, Tracked(golden.Monitor));
    }

    [Fact]
    public void ARule_ForOtherCharacters_RaisesNothingHere()
    {
        using var golden = new GoldenLog();
        var rule = Rule("cyno");
        rule.Characters.Add(Alpha);
        golden.Monitor.SetCustomRules(Engine(rule));
        Assert.Empty(golden.Game(Stamp + "(notify) cyno"));

        rule.Characters.Add(Listener.ToUpperInvariant());
        golden.Monitor.SetCustomRules(Engine(rule));
        Assert.Equal(new[] { RuleAlert }, golden.Game(Stamp + "(notify) cyno"));
    }

    /// <summary>A rule's alert passes the gate every alert passes: the per-event switch, then the quiet time. Its own
    /// quiet time, when it has one, comes before the one in Settings.</summary>
    [Fact]
    public void ARuleAlert_GoesThroughTheGateOfEveryAlert()
    {
        const string line = "(notify) cyno";
        using (var golden = new GoldenLog())
        {
            golden.Monitor.SetCustomRules(Engine(Rule("cyno")));
            golden.Monitor.SetEnabledAlertTypes(new Dictionary<string, bool> { ["custom:ab12cd34"] = false, ["attack"] = true });
            Assert.Empty(golden.Game(Stamp + line));
            golden.Monitor.SetEnabledAlertTypes(new Dictionary<string, bool> { ["attack"] = true });   // no entry: on
            Assert.Equal(new[] { RuleAlert }, golden.Game(Stamp + line));
        }
        using (var golden = new GoldenLog())
        {
            golden.Monitor.SetCooldown(60);                                  // the quiet time of Settings
            golden.Monitor.SetCustomRules(Engine(Rule("cyno")));
            Assert.Equal(new[] { RuleAlert }, golden.Game(Stamp + line, Stamp + line, Stamp + line));
        }
        using (var golden = new GoldenLog())
        {
            golden.Monitor.SetCooldown(60);
            var own = Rule("cyno");
            own.QuietSeconds = 0;                                            // the rule's own: none
            golden.Monitor.SetCustomRules(Engine(own));
            Assert.Equal(new[] { RuleAlert, RuleAlert }, golden.Game(Stamp + line, Stamp + line));
        }
        using (var golden = new GoldenLog())                                  // GoldenLog's own quiet time is 0
        {
            var own = Rule("cyno");
            own.QuietSeconds = 60;
            golden.Monitor.SetSeverityCooldowns(new Dictionary<string, int> { ["warning"] = 0 });
            golden.Monitor.SetCustomRules(Engine(own));
            Assert.Equal(new[] { RuleAlert }, golden.Game(Stamp + line, Stamp + line));
        }
    }

    // ── chat rules ──

    [Fact]
    public void AChatRule_TakesOnItsChannelsLog_FromItsEnd_AndRaisesForItsListener()
    {
        using var golden = new GoldenLog();
        var seen = new List<string?>();
        golden.Monitor.AlertTriggered += (_, _, _) => seen.Add(golden.Monitor.RaisingCustomText);
        var fleet = ChannelLog(golden, "Fleet", Listener, "9900000001", Stamp + Alpha + " > cyno up before MultiPreview looked");
        golden.Monitor.SetCustomRules(Engine(Rule("cyno", channel: "Fleet")));

        Assert.Empty(golden.Poll());                                         // what the log already held is not read
        Assert.Contains("Fleet_20260101_000000_9900000001.txt", Tracked(golden.Monitor));

        Say(fleet, Stamp + Alpha + " > nothing here", Stamp + Alpha + " > CYNO  up on the gate");
        Assert.Equal(new[] { RuleAlert }, golden.Poll());
        Assert.Equal(new[] { Alpha + " > CYNO up on the gate" }, seen);
        Assert.Empty(golden.Poll());                                         // read once
    }

    [Fact]
    public void EachCharactersLogOfAChannel_RaisesForThatCharacter()
    {
        using var golden = new GoldenLog();
        var mine = ChannelLog(golden, "Fleet", Listener, "9900000001");
        var theirs = ChannelLog(golden, "Fleet", Alpha, "9900000002");
        golden.Monitor.SetCustomRules(Engine(Rule("cyno", channel: "fleet")));   // a channel's name is not case-sensitive
        golden.Poll();

        Say(mine, Stamp + "Fixture Bravo Two > cyno");
        Assert.Equal(new[] { RuleAlert }, golden.Poll());
        Say(theirs, Stamp + "Fixture Bravo Two > cyno");
        Assert.Equal(new[] { $"{RuleAlert} for '{Alpha}'" }, golden.Poll());
    }

    /// <summary>Review Focus: a chat channel is other players' text. Its lines go to rules and to nothing else: a line
    /// shaped like EVE's own "Channel changed to Local" moves no character, neither when the log is first read nor
    /// live, and a line shaped like a game-log alert raises no built-in alert.</summary>
    [Fact]
    public void ARulesChannel_IsReadByRulesOnly_NeverByTheBuiltInParsers()
    {
        string moved = Stamp + "EVE System > Channel changed to Local : Amarr";
        using var golden = new GoldenLog();
        var fleet = ChannelLog(golden, "Fleet", Listener, "9900000001", moved);
        golden.Monitor.SetCustomRules(Engine(Rule("no line holds this", channel: "Fleet")));

        Assert.Empty(golden.Poll());
        Assert.Null(golden.Monitor.GetCharacterSystem(Listener));           // the first read looked for no system in it
        Say(fleet, moved, Hit, Stamp + "EVE System > Channel changed to Local : Jita", Hit[Stamp.Length..]);
        Raw(fleet, Hit + "\r\n");                                            // and without the mark a chat line starts with
        Assert.Empty(golden.Poll());
        Assert.Null(golden.Monitor.GetCharacterSystem(Listener));

        // The same two lines where they belong do what they always did.
        Assert.Contains("system:Amarr", golden.Chat(moved));
        Assert.Contains("alert:attack:critical", golden.Game(Hit));
    }

    [Fact]
    public void ARuleOnLocal_ReadsTheLocalLog_BesideTheSystem_AndTakesOnNoOtherLog()
    {
        using var golden = new GoldenLog();
        ChannelLog(golden, "Fleet", Listener);
        golden.Monitor.SetCustomRules(Engine(Rule("amarr", channel: "local")));

        Assert.Equal(new[] { RuleAlert }, golden.Chat(Stamp + Alpha + " > anyone in Amarr?"));
        // EVE's own line still moves the character first; the rule sees the line after that.
        Assert.Equal(new[] { "system:Amarr", "alert:system_change:info", RuleAlert }, golden.Chat(Stamp + "EVE System > Channel changed to Local : Amarr"));
        Assert.Equal(TheTwoGoldenLogs, Tracked(golden.Monitor));
        Assert.Empty(golden.Game(Stamp + "(notify) Amarr"));                 // a chat rule reads no game log
    }

    /// <summary>Review Focus: "ignore my own messages" goes by the name in the log's header: the first one it gives.
    /// A later line that starts like a header (the second line of another player's long message) changes neither
    /// whose lines are skipped nor who the alert is for.</summary>
    [Fact]
    public void OwnLinesAreSkipped_AndTheLogKeepsItsListener_WhateverALaterLineSays()
    {
        using var golden = new GoldenLog();
        var fleet = ChannelLog(golden, "Fleet", Listener);
        golden.Monitor.SetCustomRules(Engine(Rule("cyno", channel: "Fleet")));
        golden.Poll();

        Raw(fleet, "  Listener: " + Alpha + "\r\n");
        Say(fleet, Stamp + Listener + " > cyno, said by me");
        Assert.Empty(golden.Poll());
        Say(fleet, Stamp + Alpha + " > cyno, said by another");
        Assert.Equal(new[] { RuleAlert }, golden.Poll());                    // for the listener: no "for '...'" behind it

        var all = Rule("cyno", channel: "Fleet");
        all.IgnoreOwn = false;
        golden.Monitor.SetCustomRules(Engine(all));
        Say(fleet, Stamp + Listener + " > cyno, said by me");
        Assert.Equal(new[] { RuleAlert }, golden.Poll());
    }

    /// <summary>A rule's characters and its channel are compared with what the logs say: the name in a log's header,
    /// and the names of the log files. The rules file keeps them as the player gave them, so a character and a
    /// channel whose names hold a zero-width character and two spaces in a row still find their log after a save and
    /// a load. (A rule's name is cleaned for showing; cleaning these two the same way made equal names unequal.)</summary>
    [Fact]
    public void ACharacterAndAChannelWithAZeroWidthCharacterAndTwoSpaces_StillMatchTheirLog()
    {
        string nonJoiner = ((char)0x200C).ToString();
        string character = "Fixture" + nonJoiner + "  Alpha", channel = "My" + nonJoiner + "Intel  North";
        using var golden = new GoldenLog();
        var log = ChannelLog(golden, channel, character, "9900000002");
        var rule = Rule("cyno", channel: channel);
        rule.Characters.Add(character);
        Assert.True(new CustomAlertStore(_t.File("settings"), Errors()).Save(new[] { rule }));
        var store = new CustomAlertStore(_t.File("settings"), Errors());
        store.Load();
        Assert.Equal((channel, character, true), (store.Rules[0].Channel, store.Rules[0].Characters[0], store.Rules[0].Enabled));

        golden.Monitor.SetCustomRules(CustomAlertEngine.Build(store.Rules, Errors()));
        golden.Poll();
        Assert.Contains(Path.GetFileName(log), Tracked(golden.Monitor));     // the channel's name found its file
        Say(log, Stamp + Alpha + " > cyno up");
        Assert.Equal(new[] { $"{RuleAlert} for '{character}'" }, golden.Poll());   // and the character's name its header
    }

    // ── P67: one alert per line ──

    private const string OnceBravo = "Fixture Bravo Two";
    private static string At(string time) => $"[ 2026.01.01 {time} ] ";

    private static CustomAlertRule OnceRule(string pattern = "cyno", string id = "ab12cd34", string channel = "Fleet")
    {
        var rule = Rule(pattern, channel: channel, id: id);
        rule.Once = true;
        return rule;
    }

    /// <summary>Two of the player's characters in one channel, each with a log of it, and the monitor with a clock of the test's.</summary>
    private (GoldenLog Golden, string Mine, string Theirs, Action<long> Advance) TwoListeners(params CustomAlertRule[] rules)
    {
        var golden = new GoldenLog();
        long ms = 0;
        golden.Monitor.Clock = () => ms;
        var mine = ChannelLog(golden, "Fleet", Listener, "9900000001");
        var theirs = ChannelLog(golden, "Fleet", Alpha, "9900000002");
        golden.Monitor.SetCustomRules(Engine(rules));
        golden.Poll();
        return (golden, mine, theirs, by => ms += by);
    }

    /// <summary>P67: with "one alert per line" the first listening character to read a line gets the alert; without it every
    /// character that hears the line does, as before. (The other listener's alert is the repeat that is dropped.)</summary>
    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 2)]
    public void ALineHeardByTwoCharacters_RaisesOnceWithOnce_AndForEachWithout(bool once, int alerts)
    {
        var rule = Rule("cyno", channel: "Fleet");
        rule.Once = once;
        var (golden, mine, theirs, _) = TwoListeners(rule);
        using (golden)
        {
            string line = Stamp + OnceBravo + " > cyno up";
            Say(mine, line);
            Say(theirs, line);
            var raised = golden.Poll();
            Assert.Equal(alerts, raised.Count);
            Assert.All(raised, e => Assert.StartsWith(RuleAlert, e));
        }
    }

    /// <summary>Review Focus 2: only a repeat of the very line is dropped. A line with another time, or another text, is a new
    /// line and alerts again, once for its first listener.</summary>
    [Fact]
    public void ALineWithAnotherTimeOrAnotherTextOrSpeaker_IsNotARepeat()
    {
        var (golden, mine, theirs, _) = TwoListeners(OnceRule());
        using (golden)
        {
            string first = At("12:00:00") + OnceBravo + " > cyno up";
            Say(mine, first); Say(theirs, first);
            Assert.Single(golden.Poll());
            string later = At("12:00:01") + OnceBravo + " > cyno up";          // the same words a second later
            Say(mine, later); Say(theirs, later);
            Assert.Single(golden.Poll());
            string other = At("12:00:01") + OnceBravo + " > cyno down";        // the same second, other words
            Say(mine, other); Say(theirs, other);
            Assert.Single(golden.Poll());
            string speaker = At("12:00:01") + "golden delta" + " > cyno up";            // the same words, another speaker
            Say(mine, speaker); Say(theirs, speaker);
            Assert.Single(golden.Poll());
        }
    }

    /// <summary>The repeat is dropped within 5000 ms of the first alert and not after it; a dropped repeat does not extend the time.</summary>
    [Fact]
    public void ARepeatIsDroppedWithin5000Ms_AndAlertsAgainAfterwards()
    {
        var (golden, mine, theirs, advance) = TwoListeners(OnceRule());
        using (golden)
        {
            string line = Stamp + OnceBravo + " > cyno up";
            Say(mine, line);
            Assert.Equal(new[] { RuleAlert }, golden.Poll());                    // read first in the Listener's log
            advance(LogMonitorService.OnceWindowMs - 1);
            Say(theirs, line);
            Assert.Empty(golden.Poll());                                         // 4999 ms later, from the other log: a repeat
            advance(1);
            Say(theirs, line);
            Assert.Equal(new[] { $"{RuleAlert} for '{Alpha}'" }, golden.Poll()); // 5000 ms after the first alert: read again
        }
    }

    /// <summary>The key holds the rule: two rules that match one line each alert once for it.</summary>
    [Fact]
    public void TwoRulesOnOneLine_EachAlertOnce_NotOnceBetweenThem()
    {
        var (golden, mine, theirs, _) = TwoListeners(OnceRule("cyno", "ab12cd34"), OnceRule("up", "ef56ab78"));
        using (golden)
        {
            string line = Stamp + OnceBravo + " > cyno up";
            Say(mine, line); Say(theirs, line);
            var raised = golden.Poll();
            Assert.Equal(2, raised.Count);
            Assert.Equal(new[] { "alert:custom:ab12cd34:warning", "alert:custom:ef56ab78:warning" },
                raised.Select(e => e.Split(" for ")[0]).OrderBy(e => e, StringComparer.Ordinal));
        }
    }

    /// <summary>The key holds the channel: the same words in two channels are two lines.</summary>
    [Fact]
    public void TheSameLineInTwoChannels_AlertsInEach()
    {
        using var golden = new GoldenLog();
        var fleet = ChannelLog(golden, "Fleet", Listener, "9900000001");
        var corp = ChannelLog(golden, "Corp", Listener, "9900000001");
        golden.Monitor.SetCustomRules(Engine(OnceRule("cyno", "ab12cd34", "Fleet"), OnceRule("cyno", "ef56ab78", "Corp")));
        golden.Poll();
        string line = Stamp + OnceBravo + " > cyno up";
        Say(fleet, line); Say(corp, line);
        Assert.Equal(new[] { "alert:custom:ab12cd34:warning", "alert:custom:ef56ab78:warning" }, golden.Poll().OrderBy(e => e, StringComparer.Ordinal));
    }

    /// <summary>P67 (review fix T2-F1, T2-F2): a listener that cannot be told does not claim the line, so the other one
    /// alerts. Its group has the rule off (IsOnFor), or the alert would not reach it: muted, snoozed or no window (CanReach,
    /// which App answers with the dispatcher's own checks). The listener is read first, alone, so which log is read
    /// first is no matter: it does not claim, and the other character's copy is then the first and alerts.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AListenerWhoCannotBeTold_NeverClaimsTheLine_TheOtherStillAlerts(bool groupHasTheRuleOff)
    {
        var (golden, mine, theirs, _) = TwoListeners(OnceRule());
        using (golden)
        {
            var asked = new List<string>();
            if (groupHasTheRuleOff) golden.Monitor.IsOnFor = (c, t) => c != Listener;
            else golden.Monitor.CanReach = (c, t) => { asked.Add(c); return c != Listener; };
            string line = Stamp + OnceBravo + " > cyno up";
            Say(mine, line);
            golden.Poll();                                                       // the listener's copy: no claim (what App then does with it is its own business)
            Say(theirs, line);
            Assert.Equal(new[] { $"{RuleAlert} for '{Alpha}'" }, golden.Poll()); // so the other character's copy is the first, and alerts
            if (!groupHasTheRuleOff) Assert.Contains(Listener, asked);           // CanReach was asked, with the listener
        }
    }

    /// <summary>The same stories the other way: both gates say yes, or there are none: the first copy claims and the second
    /// is the repeat, as before.</summary>
    [Fact]
    public void AListenerWhoCanBeTold_StillClaimsTheLine()
    {
        var (golden, mine, theirs, _) = TwoListeners(OnceRule());
        using (golden)
        {
            golden.Monitor.IsOnFor = (c, t) => true;
            golden.Monitor.CanReach = (c, t) => true;
            string line = Stamp + OnceBravo + " > cyno up";
            Say(mine, line);
            Assert.Equal(new[] { RuleAlert }, golden.Poll());
            Say(theirs, line);
            Assert.Empty(golden.Poll());
        }
    }

    /// <summary>Quiet time is NOT a reason to leave the line: a listener held back by its quiet time still claims it, so the
    /// other character (never stamped, as Once dropped its copies) does not alert on every line the first is quiet for.</summary>
    [Fact]
    public void AListenerInQuietTime_StillClaimsTheLine_SoNobodyIsAlerted()
    {
        var rule = OnceRule();
        rule.QuietSeconds = 30;
        var (golden, mine, theirs, _) = TwoListeners(rule);
        using (golden)
        {
            _ = new ReaderClock(golden);
            Say(mine, At("12:00:00") + OnceBravo + " > cyno up");
            Assert.Equal(new[] { RuleAlert }, golden.Poll());                    // the listener alerts, and its quiet time starts
            string next = At("12:00:01") + OnceBravo + " > cyno up";
            Say(mine, next);
            Assert.Empty(golden.Poll());                                         // held by the quiet time
            Say(theirs, next);
            Assert.Empty(golden.Poll());                                         // the other copy is the repeat: nobody is told
        }
    }

    /// <summary>Review Focus 2: a game-log rule is never affected, whatever its file says: the same game line twice alerts twice.</summary>
    [Fact]
    public void AGameRule_IgnoresOnce()
    {
        using var golden = new GoldenLog();
        var rule = Rule("from");
        rule.Once = true;
        golden.Monitor.SetCustomRules(Engine(rule));
        Assert.Contains(RuleAlert, golden.Game(Hit));
        Assert.Contains(RuleAlert, golden.Game(Hit));                            // the same line again, at once
    }

    /// <summary>Review Focus 2: the remembered lines are bounded. Lines older than the window are forgotten at the next
    /// one, and a flood of different lines inside it cannot grow the table past its cap.</summary>
    [Fact]
    public void TheRememberedLines_AreForgottenAfterTheWindow_AndNeverPastTheCap()
    {
        var (golden, mine, _, advance) = TwoListeners(OnceRule("cyno"));
        using (golden)
        {
            int Remembered() => ((IDictionary)typeof(LogMonitorService).GetField("_onceSeen", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(golden.Monitor)!).Count;
            Say(mine, Enumerable.Range(0, 50).Select(i => At("12:00:00") + $"{OnceBravo} > cyno {i}").ToArray());
            Assert.Equal(50, golden.Poll().Count);
            Assert.Equal(50, Remembered());

            advance(LogMonitorService.OnceWindowMs + 1000);
            Say(mine, At("12:00:09") + OnceBravo + " > cyno new");
            Assert.Single(golden.Poll());
            Assert.Equal(1, Remembered());                                       // the fifty are gone

            Say(mine, Enumerable.Range(0, LogMonitorService.OnceMaxLines + 10).Select(i => At("12:00:10") + $"{OnceBravo} > cyno flood {i}").ToArray());
            golden.Poll();
            Assert.InRange(Remembered(), 1, LogMonitorService.OnceMaxLines);
        }
    }

    /// <summary>Review Focus 2: no lock and no Interlocked on the reader's path for it (the reading thread alone has the
    /// table), and the table is the one dictionary the plan names.</summary>
    [Fact]
    public void TheOncePath_HoldsNoLockAndNoInterlocked()
    {
        var code = File.ReadAllText(RepoPaths.File("Services", "LogMonitorService.cs")).Replace("\r\n", "\n");
        string Between(string from, string to)
        {
            int start = code.IndexOf(from, StringComparison.Ordinal);
            return code[start..code.IndexOf(to, start, StringComparison.Ordinal)];
        }

        Assert.Single(Regex.Matches(code, @"private readonly Dictionary<string, long> _onceSeen = new\(\);"));
        var raise = Between("private void RaiseCustom(", "private void ApplyRules(");
        Assert.DoesNotContain("lock (", raise);
        Assert.DoesNotContain("Interlocked", raise);
        Assert.DoesNotContain("Concurrent", raise);
        Assert.Single(Regex.Matches(code, @"_onceSeen\["));                      // written in one place
        Assert.Matches(@"rule\.Once && _customChannel != null", raise);          // a chat rule only
    }

    // ── rules change ──

    [Fact]
    public void WhenTheRulesChange_ChannelsNoRuleReadsAreLetGo()
    {
        using var golden = new GoldenLog();
        var fleet = ChannelLog(golden, "Fleet", Listener);
        var corp = ChannelLog(golden, "Corp", Listener);
        golden.Monitor.SetCustomRules(Engine(Rule("cyno", channel: "Fleet"), Rule("cyno", channel: "Corp", id: "ef56ab78")));
        golden.Poll();
        Assert.Equal(4, Tracked(golden.Monitor).Count);

        golden.Monitor.SetCustomRules(Engine(Rule("cyno", channel: "Corp", id: "ef56ab78")));
        Say(fleet, Stamp + Alpha + " > cyno");
        Say(corp, Stamp + Alpha + " > cyno");
        Assert.Equal(new[] { "alert:custom:ef56ab78:warning" }, golden.Poll());
        Assert.DoesNotContain("Fleet_20260101_000000_9900000001.txt", Tracked(golden.Monitor));

        // No rules at all: the channel's log is let go in the same step, so none of its lines can reach the parsers
        // that read a log while no rule is on.
        golden.Monitor.SetCustomRules(null);
        Assert.Equal(TheTwoGoldenLogs, Tracked(golden.Monitor));
        Say(corp, Stamp + Alpha + " > cyno", Stamp + "EVE System > Channel changed to Local : Amarr");
        Assert.Empty(golden.Poll());
        Assert.Equal(TheTwoGoldenLogs, Tracked(golden.Monitor));
        Assert.Null(golden.Monitor.GetCharacterSystem(Listener));

        // Switched on again, a channel is read from where its log ends now: nothing said meanwhile is raised late.
        golden.Monitor.SetCustomRules(Engine(Rule("cyno", channel: "Corp", id: "ef56ab78")));
        Assert.Empty(golden.Poll());
        Say(corp, Stamp + Alpha + " > cyno");
        Assert.Equal(new[] { "alert:custom:ef56ab78:warning" }, golden.Poll());

        golden.Monitor.SetCustomRules(Engine(Rule("cyno")));                 // a game rule only: no channel is read
        Assert.Equal(TheTwoGoldenLogs, Tracked(golden.Monitor));
    }

    // ── the header flag table (IDEAS P89) goes with the logs let go, at each place a log is let go ──
    // The table holds game logs only, and a channel's log is a chat log, so these seed a flag for the channel log's path
    // (the flag a log of any kind once had): the removal next to the character map's must take it. Through the
    // NonEnglishLogCharacters getter a stale flag is hidden by its check against that map, so these read the table itself.

    private static IDictionary Flags(LogMonitorService monitor) =>
        (IDictionary)typeof(LogMonitorService).GetField("_fileHeaderEnglish", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(monitor)!;

    /// <summary>The key a tracked log is stored under (its full path), by file name.</summary>
    private static string TrackedPath(LogMonitorService monitor, string name)
    {
        var files = (IDictionary)typeof(LogMonitorService).GetField("_trackedFiles", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(monitor)!;
        return files.Keys.Cast<string>().Single(path => Path.GetFileName(path) == name);
    }

    /// <summary>ApplyRules: a channel no rule reads any more is let go, its flag with it.</summary>
    [Fact]
    public void WhenTheRulesChange_TheHeaderFlagOfAChannelLogLetGoGoesWithIt()
    {
        using var golden = new GoldenLog();
        var fleet = ChannelLog(golden, "Fleet", Listener);
        golden.Monitor.SetCustomRules(Engine(Rule("cyno", channel: "Fleet")));
        golden.Poll();
        var key = TrackedPath(golden.Monitor, Path.GetFileName(fleet));
        Flags(golden.Monitor)[key] = false;

        golden.Monitor.SetCustomRules(null);
        Assert.DoesNotContain(Path.GetFileName(fleet), Tracked(golden.Monitor));
        Assert.False(Flags(golden.Monitor).Contains(key));
    }

    /// <summary>TrackRuleChannels: a newer log of a character takes the place of the one tracked, its flag with it.</summary>
    [Fact]
    public void ANewerLogOfACharacter_TakesTheHeaderFlagOfTheOneTrackedWithIt()
    {
        using var golden = new GoldenLog();
        long ms = 0;
        golden.Monitor.Clock = () => ms;
        var first = ChannelLog(golden, "Fleet", Listener);
        Dated(first, Day);
        golden.Monitor.SetCustomRules(Engine(Rule("cyno", channel: "Fleet")));
        golden.Poll();
        var key = TrackedPath(golden.Monitor, Path.GetFileName(first));
        Flags(golden.Monitor)[key] = false;

        var relog = ChannelLogOf(golden, "Fleet", Listener, "9900000001", "20260101_130000");
        Dated(relog, Day.AddHours(1));
        ms += LogMonitorService.ChannelListingMs;
        golden.Poll();
        Assert.DoesNotContain(Path.GetFileName(first), Tracked(golden.Monitor));
        Assert.False(Flags(golden.Monitor).Contains(key));
    }

    // ── fix round B: which logs of a channel are read, from where, and for whom ──

    private static readonly DateTime Day = new(2026, 1, 1, 12, 0, 0);

    /// <summary>T6-I2: a character that logs in again starts a new log of the channel. It takes the place of the one
    /// tracked for that character, which is never written again: the logs tracked for a channel don't grow with every
    /// relog (each one is asked its length at every pass).</summary>
    [Fact]
    public void ANewerLogOfACharacter_TakesThePlaceOfTheOneTracked()
    {
        using var golden = new GoldenLog();
        long ms = 0;
        golden.Monitor.Clock = () => ms;
        var first = ChannelLog(golden, "Fleet", Listener);
        var others = ChannelLog(golden, "Fleet", Alpha, "9900000002");
        Dated(first, Day);
        Dated(others, Day);
        golden.Monitor.SetCustomRules(Engine(Rule("cyno", channel: "Fleet")));
        golden.Poll();
        Assert.Equal(4, Tracked(golden.Monitor).Count);

        var relog = ChannelLogOf(golden, "Fleet", Listener, "9900000001", "20260101_130000");
        Dated(relog, Day.AddHours(1));
        ms += LogMonitorService.ChannelListingMs;
        golden.Poll();

        var tracked = Tracked(golden.Monitor);
        Assert.Contains(Path.GetFileName(relog), tracked);
        Assert.DoesNotContain(Path.GetFileName(first), tracked);            // let go
        Assert.Contains(Path.GetFileName(others), tracked);                 // another character's log stays
        Assert.Equal(4, tracked.Count);
        Raw(first, Message(Stamp + Alpha + " > cyno in the log of the session that ended"));
        Say(relog, Stamp + Alpha + " > cyno");
        Say(others, Stamp + "Fixture Bravo Two > cyno");
        Assert.Equal(new[] { RuleAlert, $"{RuleAlert} for '{Alpha}'" }.OrderBy(e => e), golden.Poll().OrderBy(e => e));
    }

    /// <summary>T6-I2: every rule channel is a listing of the chat log folder, and the reader passes far more often
    /// than a log appears. They are listed at most once in five seconds, by the clock; a change of the rules lists at
    /// once.</summary>
    [Fact]
    public void RuleChannels_AreListedAtMostOnceInFiveSeconds_ByTheClock()
    {
        using var golden = new GoldenLog();
        long ms = 1000;
        golden.Monitor.Clock = () => ms;
        golden.Monitor.SetCustomRules(Engine(Rule("cyno", channel: "Fleet")));
        golden.Poll();                                                       // listed: there is no log yet
        Assert.Equal(TheTwoGoldenLogs, Tracked(golden.Monitor));

        var fleet = Path.GetFileName(ChannelLog(golden, "Fleet", Listener));
        for (int pass = 0; pass < 40; pass++)
        {
            ms += 100;                                                       // forty passes in four seconds
            golden.Poll();
        }
        Assert.DoesNotContain(fleet, Tracked(golden.Monitor));
        ms = 1000 + LogMonitorService.ChannelListingMs - 1;
        golden.Poll();
        Assert.DoesNotContain(fleet, Tracked(golden.Monitor));
        ms = 1000 + LogMonitorService.ChannelListingMs;
        golden.Poll();
        Assert.Contains(fleet, Tracked(golden.Monitor));
        Assert.Equal(5000, LogMonitorService.ChannelListingMs);

        var corp = Path.GetFileName(ChannelLog(golden, "Corp", Listener));
        golden.Poll();
        Assert.DoesNotContain(corp, Tracked(golden.Monitor));
        golden.Monitor.SetCustomRules(Engine(Rule("cyno", channel: "Fleet"), Rule("cyno", channel: "Corp", id: "ef56ab78")));
        golden.Poll();                                                       // the same moment: the new rules' channels are listed at once
        Assert.Contains(corp, Tracked(golden.Monitor));
    }

    /// <summary>Does what the chat folder's watcher does when a file is created, without the watcher: P64 must not
    /// depend on how fast Windows reports a file, so the test hands the event in.</summary>
    private static void ChatLogCreated(LogMonitorService monitor, string log)
    {
        var handler = typeof(LogMonitorService).GetMethod("OnChatLogCreated", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.True(handler != null, "the monitor has no handler for a chat log the watcher saw created");
        handler!.Invoke(monitor, new object[] { monitor, new FileSystemEventArgs(WatcherChangeTypes.Created, Path.GetDirectoryName(log)!, Path.GetFileName(log)) });
    }

    private static bool FlagOf(LogMonitorService monitor, string field) =>
        (bool)typeof(LogMonitorService).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(monitor)!;

    /// <summary>P64 (b): a rule channel's new log was found at the next listing (once in five seconds) and then at the
    /// next scan (every twentieth pass): up to ten seconds late. The watcher's created event now asks for both at
    /// once, and only that event does: the five-second rule holds for a pass without one, and an event is used once.</summary>
    [Fact]
    public void ANewChannelLog_IsFoundAtTheNextPassAfterTheWatcherSawItCreated_NotAtTheNextListing()
    {
        using var golden = new GoldenLog();
        long ms = 1000;
        golden.Monitor.Clock = () => ms;
        golden.Monitor.SetCustomRules(Engine(Rule("cyno", channel: "Fleet"), Rule("cyno", channel: "Corp", id: "ef56ab78")));
        golden.Poll();                                                       // listed: there is no log yet

        var fleet = ChannelLogOf(golden, "Fleet", Listener, "9900000001", "20260101_130000", Stamp + Alpha + " > cyno up");
        Dated(fleet, Day.AddHours(1));
        ms += 100;
        Assert.Empty(golden.Poll());
        Assert.DoesNotContain(Path.GetFileName(fleet), Tracked(golden.Monitor));   // no event: it waits for the listing, as it did

        ChatLogCreated(golden.Monitor, fleet);
        Assert.True(FlagOf(golden.Monitor, "_logCreated"), "the event is noted for the reading thread");
        Assert.Empty(golden.Poll());                                         // found, its header read
        Assert.Contains(Path.GetFileName(fleet), Tracked(golden.Monitor));
        Assert.False(FlagOf(golden.Monitor, "_logCreated"), "the reading thread took the note");
        Assert.True(FlagOf(golden.Monitor, "_scanRequested"), "and asked for a scan of the folders, which the reading loop clears");
        Assert.Equal(new[] { RuleAlert }, golden.Poll());                    // then its lines

        var corp = ChannelLogOf(golden, "Corp", Listener, "9900000001", "20260101_130500", Stamp + Alpha + " > cyno here");
        Dated(corp, Day.AddHours(1));
        ms += 100;
        Assert.Empty(golden.Poll().Concat(golden.Poll()));
        Assert.DoesNotContain(Path.GetFileName(corp), Tracked(golden.Monitor));    // the first event was used up: still inside the five seconds
        ChatLogCreated(golden.Monitor, corp);
        golden.Poll();
        Assert.Contains(Path.GetFileName(corp), Tracked(golden.Monitor));
        Assert.Equal(new[] { RuleAlert.Replace("ab12cd34", "ef56ab78") }, golden.Poll());
    }

    /// <summary>P64 (a): the chat folder's watcher woke the reader only for Local_*.txt, so a rule channel's lines waited
    /// for the next poll (250 ms at most). It now also watches each rule channel's logs, and follows the rules while
    /// the monitor reads: the same watcher, switched off for the change and on again, Local's filter always in front.
    /// The game folder's is not touched.</summary>
    [Fact]
    public void TheChatWatcher_FiltersFollowTheRules_AndTheWatcherKeepsRaisingEvents()
    {
        using var golden = new GoldenLog();
        var type = typeof(LogMonitorService);
        const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Instance;
        golden.Monitor.SetCustomRules(Engine(Rule("cyno", channel: "Fleet")));
        type.GetMethod("StartFileWatchers", Any)!.Invoke(golden.Monitor, null);   // Start's step, without its thread
        var chat = (FileSystemWatcher)type.GetField("_chatWatcher", Any)!.GetValue(golden.Monitor)!;
        var game = (FileSystemWatcher)type.GetField("_gameWatcher", Any)!.GetValue(golden.Monitor)!;
        Assert.Equal(new[] { "Local_*.txt", "Fleet_*.txt" }, chat.Filters.ToArray());
        Assert.Equal(new[] { "*.txt" }, game.Filters.ToArray());

        // The wiring (T1-1): the chat watcher's own Created event, raised the way the framework raises it, reaches the
        // handler that notes a created chat log. A watcher wired to OnLogFileChanged would only wake the reader.
        Assert.False(FlagOf(golden.Monitor, "_logCreated"));
        typeof(FileSystemWatcher).GetMethod("OnCreated", Any)!
            .Invoke(chat, new object[] { new FileSystemEventArgs(WatcherChangeTypes.Created, golden.ChatFolder, "Local_x.txt") });
        Assert.True(FlagOf(golden.Monitor, "_logCreated"), "the chat watcher's Created event notes a created chat log");

        golden.Monitor.SetCustomRules(Engine(Rule("cyno", channel: "Corp"), Rule("cyno", channel: "Local", id: "ef56ab78")));
        Assert.Same(chat, type.GetField("_chatWatcher", Any)!.GetValue(golden.Monitor));
        Assert.Equal(new[] { "Local_*.txt", "Corp_*.txt" }, chat.Filters.ToArray());
        Assert.True(chat.EnableRaisingEvents);

        golden.Monitor.SetCustomRules(null);
        Assert.Equal(new[] { "Local_*.txt" }, chat.Filters.ToArray());
        Assert.True(chat.EnableRaisingEvents);
        Assert.Equal(new[] { "*.txt" }, game.Filters.ToArray());
    }

    /// <summary>P64, Review Focus: the watcher's thread only notes the event (a flag, then the wake); everything the
    /// reading thread alone may write stays out of its handler. The filters are changed with events off and on again,
    /// in a method of their own, so ApplyRules stays free of any lock.</summary>
    [Fact]
    public void TheWatcherHandler_OnlyNotesTheEvent_AndTheFiltersAreReappliedWithEventsOffAndOn()
    {
        var code = File.ReadAllText(RepoPaths.File("Services", "LogMonitorService.cs")).Replace("\r\n", "\n");
        string Between(string from, string to)
        {
            int start = code.IndexOf(from, StringComparison.Ordinal);
            return code[start..code.IndexOf(to, start, StringComparison.Ordinal)];
        }

        var created = Between("private void OnChatLogCreated(", "private void StopFileWatchers()");
        Assert.DoesNotContain("_nextChannelListing", created);
        Assert.DoesNotContain("_scanThrottleCounter", created);
        Assert.DoesNotContain("_scanRequested", created);
        Assert.True(created.IndexOf("_logCreated = true;", StringComparison.Ordinal) is var set and > 0 && created.IndexOf("WakeReader();", StringComparison.Ordinal) > set, "note first, then wake");

        var apply = Between("private void ApplyRules(CustomAlertEngine? engine)", "private int TrackRuleChannels(");
        Assert.Contains("ApplyWatchFilters(", apply);

        var filters = Between("private void ApplyWatchFilters(", "private void OnLogFileChanged(");
        int off = filters.IndexOf("EnableRaisingEvents = false;", StringComparison.Ordinal), change = filters.IndexOf("Filters.Clear();", StringComparison.Ordinal);
        int on = filters.IndexOf("EnableRaisingEvents = true;", StringComparison.Ordinal);
        int lk = filters.IndexOf("lock (_watchLock)", StringComparison.Ordinal);       // -1 when the lock is gone: then "off > lk" alone would still hold
        Assert.True(lk >= 0 && off > lk && change > off && on > change, "under _watchLock: off, change, on");
        int same = filters.IndexOf("watcher.Filters.SequenceEqual(filters)", StringComparison.Ordinal);
        Assert.True(same > lk && same < off, "the same channels: left as they are, no gap with events off");

        var born = Between("private FileSystemWatcher? TryCreateWatcher(", "/// <summary>Puts the chat watcher's filters");
        int createdHandler = born.IndexOf("watcher.Created += onCreated;", StringComparison.Ordinal);
        Assert.True(createdHandler > 0 && born.IndexOf("watcher.EnableRaisingEvents = true;", StringComparison.Ordinal) > createdHandler, "events on last: none is raised before its handlers are on");

        var loop = Between("private async Task MonitorLoop(", "private void StartFileWatchers()");
        Assert.True(loop.IndexOf("NoteCreatedLog();", StringComparison.Ordinal) is var noted and > 0 && noted < loop.IndexOf("if (_scanRequested)", StringComparison.Ordinal), "noted before the scan request is looked at");
        Assert.Contains("NoteCreatedLog();", Between("public void PollOnce()", "public void Refresh()"));
    }

    /// <summary>T6-m2: a log that was there when its channel was taken on is history: it is read on from its end. A
    /// log that begins later (a client that logs in, or joins the channel) is a session's first lines: what was said
    /// before the next listing found it is matched too. Each line once.</summary>
    [Fact]
    public void AChannelLogThatBeginsLater_IsReadFromBehindItsHeader_OneThatWasThere_FromItsEnd()
    {
        using var golden = new GoldenLog();
        long ms = 0;
        golden.Monitor.Clock = () => ms;
        var there = ChannelLog(golden, "Fleet", Alpha, "9900000002", Stamp + "Fixture Bravo Two > cyno, said before MultiPreview looked");
        Dated(there, Day);
        golden.Monitor.SetCustomRules(Engine(Rule("cyno", channel: "Fleet")));
        Assert.Empty(golden.Poll());
        Assert.Empty(golden.Poll());

        var began = ChannelLogOf(golden, "Fleet", Listener, "9900000001", "20260101_130000",
            Stamp + Alpha + " > cyno up", Stamp + Alpha + " > nothing of the kind", Stamp + Alpha + " > cyno again");
        Dated(began, Day.AddHours(1));
        Assert.Empty(golden.Poll());                                         // not listed yet
        ms += LogMonitorService.ChannelListingMs;
        var raised = golden.Poll().Concat(golden.Poll()).ToList();           // found, its header read; then its lines
        Assert.Equal(new[] { RuleAlert, RuleAlert }, raised);
        Assert.Empty(golden.Poll());                                         // each line once
        Say(began, Stamp + Alpha + " > cyno once more");
        Assert.Equal(new[] { RuleAlert }, golden.Poll());
        Assert.Null(golden.Monitor.GetCharacterSystem(Listener));

        // A log that was there, and only now becomes a character's newest, is still history: from its end.
        using var later = new GoldenLog();
        long laterMs = 0;
        later.Monitor.Clock = () => laterMs;
        var older = ChannelLogOf(later, "Fleet", "golden delta", "9900000003", "20251231_230000", Stamp + Alpha + " > cyno, long ago");
        var newer = ChannelLogOf(later, "Fleet", "golden delta", "9900000003", "20260101_000000");
        Dated(older, Day.AddHours(-1));
        Dated(newer, Day);
        later.Monitor.SetCustomRules(Engine(Rule("cyno", channel: "Fleet")));
        later.Poll();
        Assert.Contains(Path.GetFileName(newer), Tracked(later.Monitor));
        Assert.DoesNotContain(Path.GetFileName(older), Tracked(later.Monitor));
        File.SetLastWriteTime(older, Day.AddHours(2));                       // written again: now the newer of the two
        laterMs += LogMonitorService.ChannelListingMs;
        Assert.Empty(later.Poll().Concat(later.Poll()));
        Assert.Contains(Path.GetFileName(older), Tracked(later.Monitor));
        Assert.DoesNotContain(Path.GetFileName(newer), Tracked(later.Monitor));
        Say(older, Stamp + Alpha + " > cyno now");
        Assert.Equal(new[] { $"{RuleAlert} for 'golden delta'" }, later.Poll());
    }

    /// <summary>A channel that no rule read for a while is taken on anew: a log that began meanwhile is history, and
    /// nothing said in it while no rule read the channel is raised late.</summary>
    [Fact]
    public void AChannelThatIsTakenOnAgain_ReadsALogThatBeganMeanwhile_FromItsEnd()
    {
        using var golden = new GoldenLog();
        long ms = 0;
        golden.Monitor.Clock = () => ms;
        Dated(ChannelLog(golden, "Fleet", Alpha, "9900000002"), Day);
        golden.Monitor.SetCustomRules(Engine(Rule("cyno", channel: "Fleet")));
        golden.Poll();
        golden.Monitor.SetCustomRules(null);                                 // the rule is switched off

        var meanwhile = ChannelLogOf(golden, "Fleet", Listener, "9900000001", "20260101_130000", Stamp + Alpha + " > cyno, while no rule read the channel");
        Dated(meanwhile, Day.AddHours(1));
        golden.Monitor.SetCustomRules(Engine(Rule("cyno", channel: "Fleet")));
        Assert.Empty(golden.Poll().Concat(golden.Poll()));
        Say(meanwhile, Stamp + Alpha + " > cyno");
        Assert.Equal(new[] { RuleAlert }, golden.Poll());
    }

    /// <summary>When the chat log folder changes, what the new folder holds is history, as at startup: its logs are
    /// read on from their ends, however new they are beside the logs of the folder read before.</summary>
    [Fact]
    public void AfterAChangeOfTheChatFolder_TheLogsItHolds_AreReadFromTheirEnds()
    {
        using var golden = new GoldenLog();
        long ms = 0;
        golden.Monitor.Clock = () => ms;
        Dated(ChannelLog(golden, "Fleet", Listener), Day);
        golden.Monitor.SetCustomRules(Engine(Rule("cyno", channel: "Fleet")));
        golden.Poll();

        using var other = new GoldenLog();                                   // only its folder is used
        var moved = ChannelLogOf(other, "Fleet", Alpha, "9900000002", "20260101_150000", Stamp + "Fixture Bravo Two > cyno, said before the folder was read");
        Dated(moved, Day.AddHours(3));
        golden.Monitor.Reconfigure(other.ChatFolder, golden.GameFolder, chatEnabled: true, gameEnabled: true);
        Assert.DoesNotContain(RuleAlert, string.Join(" ", golden.Poll().Concat(golden.Poll())));
        Assert.Contains(Path.GetFileName(moved), Tracked(golden.Monitor));   // listed on that pass, not five seconds later
        Say(moved, Stamp + "Fixture Bravo Two > cyno");
        Assert.Equal(new[] { $"{RuleAlert} for '{Alpha}'" }, golden.Poll());
    }

    /// <summary>T6-m3: a rule channel's log belongs to the character its header named, or to nobody. A log of nobody
    /// raises no rule alert and records nothing: not for "Unknown", and not for a name that a line behind its first
    /// message gives (the second line of another player's long message can start like a header).</summary>
    [Fact]
    public void AChannelLogWhoseHeaderNamesNobody_RaisesNoRuleAlert()
    {
        var log = Errors();
        using var golden = new GoldenLog();
        golden.Monitor.Errors = log;
        var fleet = ChannelLogOf(golden, "Fleet", null, "9900000001", "20260101_000000");
        golden.Monitor.SetCustomRules(Engine(Rule("cyno", channel: "Fleet")));
        golden.Poll();
        Assert.Contains(Path.GetFileName(fleet), Tracked(golden.Monitor));

        Say(fleet, Stamp + Alpha + " > cyno");
        Assert.Empty(golden.Poll());
        Raw(fleet, "  Listener: " + Alpha + "\r\n");
        Say(fleet, Stamp + "Fixture Bravo Two > cyno");
        Assert.Empty(golden.Poll());
        Assert.Equal(0, log.Count);
    }

    /// <summary>T6-m6: Stop doesn't wait for the reading thread, which may still be in its last pass. A change of the
    /// rules that comes after Stop is not applied from the caller's thread beside that pass: nothing is let go, and
    /// the rules stay as they were.</summary>
    [Fact]
    public void AChangeOfTheRulesAfterStop_IsNotAppliedBesideTheReadersLastPass()
    {
        using var golden = new GoldenLog();
        var fleet = Path.GetFileName(ChannelLog(golden, "Fleet", Listener));
        var rules = Engine(Rule("cyno", channel: "Fleet"));
        golden.Monitor.SetCustomRules(rules);
        golden.Poll();
        Assert.Contains(fleet, Tracked(golden.Monitor));

        golden.Monitor.Stop();
        golden.Monitor.SetCustomRules(null);
        Assert.Contains(fleet, Tracked(golden.Monitor));
        Assert.Same(rules, RulesOf(golden.Monitor));
        golden.Monitor.SetCustomRules(Engine(Rule("cyno", channel: "Corp")));
        Assert.Same(rules, RulesOf(golden.Monitor));
    }

    private static object? RulesOf(LogMonitorService monitor) =>
        typeof(LogMonitorService).GetField("_customRules", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(monitor);

    /// <summary>T6-m1: a change of the folders and a change of the rules are taken under one lock a pass, as a change of
    /// the folders was before rules existed. Pinned by the code's text, as the reader's other promises are.</summary>
    [Fact]
    public void TheReader_LooksForAChangeOfFoldersAndRules_UnderOneLockAPass()
    {
        var code = File.ReadAllText(RepoPaths.File("Services", "LogMonitorService.cs")).Replace("\r\n", "\n");
        string Between(string from, string to)
        {
            int start = code.IndexOf(from, StringComparison.Ordinal);
            return code[start..code.IndexOf(to, start, StringComparison.Ordinal)];
        }

        Assert.Equal(3, Regex.Matches(code, @"lock \(_foldersLock\)").Count);   // Reconfigure, SetCustomRules, and the one a pass
        var apply = Between("private void ApplyPendingFolders()", "private static string NormalFolder(");
        int taken = apply.IndexOf("lock (_foldersLock)", StringComparison.Ordinal), nothing = apply.IndexOf("if (folders is not { } pending) return;", StringComparison.Ordinal);
        Assert.True(taken > 0 && nothing > taken && apply.IndexOf("lock (", nothing, StringComparison.Ordinal) > nothing, "one lock, then out when no folder changed");
        Assert.Equal(taken, apply.IndexOf("lock (", StringComparison.Ordinal));
        Assert.Equal(apply.LastIndexOf("lock (_foldersLock)", StringComparison.Ordinal), taken);
        Assert.Contains("if (rulesChanged) ApplyRules(engine);", apply[taken..nothing]);
        Assert.DoesNotContain("lock (", Between("private void ApplyRules(CustomAlertEngine? engine)", "private int TrackRuleChannels("));
        var loop = Between("private async Task MonitorLoop(", "private void StartFileWatchers()");
        Assert.Single(Regex.Matches(loop, @"ApplyPending\w+\("));
        Assert.DoesNotContain("lock (", loop);
    }

    /// <summary>T6-I1 through the reader: a rule that costs too much is switched off, and what stands in front of it on
    /// every line (the built-in alert, and a plain-text rule) comes on every line, before and after.</summary>
    [Fact]
    public void ARuleThatCostsTooMuch_IsSwitchedOff_AndTheBuiltInAlertsComeOnEveryLine()
    {
        var errors = Errors();
        long ticks = 0;
        int reads = 0;
        // Every match of a regular expression takes 5 ms by this clock: 40 lines count 200 ms, which a hundred lines
        // may cost (2 ms each), and the 41st makes 205 ms.
        long Clock() => ++reads % 2 == 0 ? ticks += System.Diagnostics.Stopwatch.Frequency / 200 : ticks;
        using var golden = new GoldenLog();
        golden.Monitor.SetCustomRules(CustomAlertEngine.Build(new[] { Rule(".", regex: true), Rule("from", id: "ef56ab78") }, errors, Clock));

        int costly = 0, plain = 0, attack = 0;
        for (int line = 0; line < 60; line++)
        {
            var raised = golden.Game(Hit);
            Assert.Equal(new[] { "alert:attack:critical", "damage_in:player" }, raised.Take(2).OrderBy(e => e));   // first, as without rules
            costly += raised.Count(e => e == RuleAlert);
            plain += raised.Count(e => e == "alert:custom:ef56ab78:warning");
            attack += raised.Count(e => e == "alert:attack:critical");
        }
        Assert.Equal((41, 60, 60), (costly, plain, attack));
        Assert.Equal(1, errors.Count);
        Assert.Contains("Custom alert rule custom:ab12cd34 was switched off (average)", File.ReadAllText(_t.File("error_log.txt")));
    }

    // ── which logs are a channel's ──

    [Theory]
    [InlineData("Fleet_20260101_000000_9900000001.txt", "Fleet", "9900000001")]
    [InlineData("fleet_20260101_000000_9900000001.txt", "Fleet", "9900000001")]
    [InlineData("Fleet_20260101_000000.txt", "Fleet", "")]                     // as EVE named logs until 2021
    [InlineData("Fleet_20260101_000000_9900000001.TXT", "Fleet", "9900000001")]   // B2-6: Windows lists *.txt without regard to case
    [InlineData("Fleet_20260101_000000.Txt", "Fleet", "")]
    [InlineData("Fleet_20260101_000000_9900000001.TXT.bak", "Fleet", null)]
    [InlineData("My Intel - North (2)_20260101_000000_9900000001.txt", "My Intel - North (2)", "9900000001")]
    [InlineData("Fleet_Ops_20260101_000000_9900000001.txt", "Fleet_Ops", "9900000001")]
    [InlineData("Fleet_Ops_20260101_000000_9900000001.txt", "Fleet", null)]    // another channel's log
    [InlineData("Fleets_20260101_000000_9900000001.txt", "Fleet", null)]
    [InlineData("Fleet_20260101_000000_9900000001.txt.bak", "Fleet", null)]
    [InlineData("Fleet_2026_000000_9900000001.txt", "Fleet", null)]
    [InlineData("Fleet_20260101_000000_abc.txt", "Fleet", null)]
    [InlineData("Fleet_.txt", "Fleet", null)]
    [InlineData("Fleet", "Fleet", null)]
    public void AChannelsLog_IsTheChannelsNameThenADateATimeAndAnId(string file, string channel, string? owner) =>
        Assert.Equal(owner, LogMonitorService.ChannelLogOwner(file, channel));

    [Fact]
    public void TheNewestLogOfEachCharacter_IsTaken_AtMostTwelve()
    {
        using var dir = new TempDir();
        var now = new DateTime(2026, 1, 10, 12, 0, 0);
        void Log(string name, int hoursAgo)
        {
            File.WriteAllText(dir.File(name), "x");
            File.SetLastWriteTime(dir.File(name), now.AddHours(-hoursAgo));
        }
        Log("Fleet_20260101_000000_9900000001.txt", 50);                     // an older session of the same character
        Log("Fleet_20260109_000000_9900000001.txt", 2);
        Log("Fleet_20260108_000000_9900000002.txt", 30);
        Log("Fleet_Ops_20260109_000000_9900000001.txt", 1);                  // another channel
        Log("Local_20260109_000000_9900000001.txt", 1);
        Log("Fleet_notes.txt", 1);                                           // no log of EVE's

        Assert.Equal(new[] { "Fleet_20260109_000000_9900000001.txt", "Fleet_20260108_000000_9900000002.txt" },
            LogMonitorService.NewestChannelLogs(dir.Path, "Fleet", now).Select(f => Path.GetFileName(f)!));
        Assert.Equal(new[] { "Fleet_Ops_20260109_000000_9900000001.txt" },
            LogMonitorService.NewestChannelLogs(dir.Path, "fleet_ops", now).Select(f => Path.GetFileName(f)!));

        for (int i = 10; i < 30; i++) Log($"Corp_20260109_000000_99000000{i}.txt", i);
        var corp = LogMonitorService.NewestChannelLogs(dir.Path, "Corp", now);
        Assert.Equal(LogMonitorService.ChannelLogsTaken, corp.Count);
        Assert.EndsWith("Corp_20260109_000000_9900000010.txt", corp[0]);     // newest first
    }

    // ── what the reader hands a rule is what the Test box shows ──

    /// <summary>Review Focus: the editor's Test box and the reader give a rule the same text. Each line goes through
    /// the real monitor and through CustomAlertEngine.Test, and both must have looked at the same characters.</summary>
    [Theory]
    [InlineData(false, "(notify) Your <b>cloak</b>   deactivates due to proximity to a nearby Stargate (Caldari System).")]
    [InlineData(false, "(combat) <color=0xffcc0000><b>55</b> <color=0x77ffffff><font size=10>from</font> <b><color=0xffffffff>Guristas Despoiler</b> - Hits")]
    [InlineData(false, "(None) Jumping from <localized hint=\"Jita\">Jita*</localized> to <localized hint=\"Perimeter\">Perimeter*</localized>")]
    [InlineData(false, "(notify) 5 < 7 and <localized hint=\"<localized hint=\">x*\">y*")]
    [InlineData(true, "Fixture Alpha > cyno   up on the <b>gate</b> > now")]
    [InlineData(true, "Fixture Alpha  >   <localized hint=\"Jita\">Jita*</localized> is camped")]
    [InlineData(true, "EVE System > Channel changed to Local : <localized hint=\"Amarr\">Amarr*</localized>")]
    public void WhatTheReaderHandsARule_IsWhatTheTestBoxShows(bool chat, string body)
    {
        var rule = Rule(".", regex: true, channel: chat ? "Fleet" : null);
        using var golden = new GoldenLog();
        var seen = new List<string?>();
        golden.Monitor.AlertTriggered += (_, type, _) => { if (CustomAlertTypes.IsCustom(type)) seen.Add(golden.Monitor.RaisingCustomText); };
        var fleet = ChannelLog(golden, "Fleet", Listener);
        golden.Monitor.SetCustomRules(Engine(rule));
        golden.Poll();

        if (chat) { Say(fleet, Stamp + body); golden.Poll(); }
        else golden.Game(Stamp + body);

        var test = CustomAlertEngine.Test(rule, (chat ? ((char)0xFEFF).ToString() : "") + Stamp + body);
        Assert.Equal(CustomRuleTestOutcome.Matches, test.Outcome);
        Assert.Equal(new[] { test.Seen }, seen);
    }

    // ── P62: only a Local log is read as Local ──

    /// <summary>P62 (in the released app): the scan for Local logs took every file named Local_*.txt, so the log of a
    /// player-made channel "Local_Intel" was read as Local, and a "Channel changed to Local" line in it moved the
    /// character's system. Only Local_‹date›_‹time›[_‹id›].txt is a Local log.</summary>
    [Theory]
    [InlineData("Local_20260101_000000_9900000001.txt", true)]
    [InlineData("local_20260101_000000_9900000001.txt", true)]              // Windows matches names without case
    [InlineData("Local_20260101_000000.txt", true)]                         // as EVE named logs until 2021
    [InlineData("Local_20260101_000000.TXT", true)]                         // B2-6: the ending without regard to case too
    [InlineData("LOCAL_20260101_000000_9900000001.Txt", true)]
    [InlineData("Local_Intel_20260101_000000.txt", false)]                  // another channel
    [InlineData("Local_Intel_20260101_000000.TXT", false)]
    [InlineData("Local_Intel_20260101_000000_9900000001.txt", false)]
    [InlineData("Local_20260101_000000_9900000001_Intel.txt", false)]
    [InlineData("Local_2026_000000_9900000001.txt", false)]
    [InlineData("Local_notes.txt", false)]
    [InlineData("Local_20260101_000000_9900000001.txt.bak", false)]
    public void OnlyAFileNamedLikeALocalLog_IsScannedAsOne(string name, bool taken)
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File(name), "x");
        Assert.Equal(taken ? new[] { name } : Array.Empty<string>(),
            LogMonitorService.NewestLocalLogs(dir.Path, DateTime.Now).Select(f => Path.GetFileName(f)!));
    }

    /// <summary>The twelve newest Local logs are taken, however many logs of channels named like Local are newer.</summary>
    [Fact]
    public void LogsOfChannelsNamedLikeLocal_TakeNoPlaceAmongTheTwelve()
    {
        using var dir = new TempDir();
        var now = new DateTime(2026, 1, 10, 12, 0, 0);
        void Log(string name, int minutesAgo)
        {
            File.WriteAllText(dir.File(name), "x");
            File.SetCreationTime(dir.File(name), now.AddMinutes(-minutesAgo));
            File.SetLastWriteTime(dir.File(name), now.AddMinutes(-minutesAgo));
        }
        for (int i = 0; i < 20; i++) Log($"Local_Intel_20260110_1100{i:00}_99000000{i:00}.txt", i);          // the newest files of all
        for (int i = 0; i < 15; i++) Log($"Local_20260110_1000{i:00}_99000000{i:00}.txt", 60 + i);

        var taken = LogMonitorService.NewestLocalLogs(dir.Path, now).Select(f => Path.GetFileName(f)!).ToList();
        Assert.Equal(Enumerable.Range(0, LogMonitorService.LocalLogsTaken).Select(i => $"Local_20260110_1000{i:00}_99000000{i:00}.txt"), taken);
    }

    /// <summary>P62 through the reader: the log of a channel named "Local_Intel" is not read as Local. A "Channel
    /// changed to Local" line in it moves nobody; with a rule on that channel it is that channel's log, read by rules
    /// and by nothing else; and a rule on Local does not read it.</summary>
    [Fact]
    public void TheLogOfAChannelNamedLikeLocal_IsNotReadAsLocal()
    {
        string moved = Stamp + "EVE System > Channel changed to Local : Amarr";
        using var golden = new GoldenLog();
        var intel = ChannelLog(golden, "Local_Intel", Listener);
        Assert.Empty(golden.Poll());
        Assert.Equal(TheTwoGoldenLogs, Tracked(golden.Monitor));
        Say(intel, moved);
        Assert.Empty(golden.Poll());
        Assert.Null(golden.Monitor.GetCharacterSystem(Listener));

        golden.Monitor.SetCustomRules(Engine(Rule("amarr", channel: "Local", id: "ef56ab78")));
        golden.Poll();
        Say(intel, moved);
        Assert.Empty(golden.Poll());                                         // a rule on Local reads Local
        Assert.Equal(TheTwoGoldenLogs, Tracked(golden.Monitor));

        golden.Monitor.SetCustomRules(Engine(Rule("amarr", channel: "Local_Intel")));
        golden.Poll();
        Assert.Contains(Path.GetFileName(intel), Tracked(golden.Monitor));
        Say(intel, moved);
        Assert.Equal(new[] { RuleAlert }, golden.Poll());                    // the rule's alert, and no move
        Assert.Null(golden.Monitor.GetCharacterSystem(Listener));
        Assert.Equal(new[] { "system:Amarr", "alert:system_change:info" }, golden.Chat(moved));   // where it belongs it does what it did
    }

    // ── P61: whose log a log is, is said once ──

    /// <summary>P61 (in the released app): any later line that started like a header changed whose log a file was. In a
    /// chat log such a line is another player's text (the second line of a long message), and from then on that
    /// character's system changes went to the name in it. A chat log's character is the one its header named: behind
    /// the first line with a timestamp no line names it.</summary>
    [Fact]
    public void ALaterLineThatStartsLikeAHeader_DoesNotChangeWhoseChatLogItIs()
    {
        using var golden = new GoldenLog();
        var local = Path.Combine(golden.ChatFolder, "Local_20260101_000000_9900000001.txt");
        Assert.Equal(new[] { "system:Jita", "alert:system_change:info" }, golden.Chat(Stamp + "EVE System > Channel changed to Local : Jita"));

        Raw(local, "  Listener: " + Alpha + "\r\n");                         // no mark in front: the second line of a message
        Raw(local, "          Listener:        " + Alpha + "\r\n");
        Assert.Equal(new[] { "system:Amarr", "alert:system_change:info" }, golden.Chat(Stamp + "EVE System > Channel changed to Local : Amarr"));
        Assert.Equal("Amarr", golden.Monitor.GetCharacterSystem(Listener));
        Assert.Null(golden.Monitor.GetCharacterSystem(Alpha));
    }

    /// <summary>The same in a game log: a line further down that starts like a header (a message of several lines)
    /// gives the log to nobody else, and is not read as anything.</summary>
    [Fact]
    public void ALaterLineThatStartsLikeAHeader_DoesNotChangeWhoseGameLogItIs()
    {
        using var golden = new GoldenLog();
        Assert.Empty(golden.Game("  Listener: " + Alpha));
        var hit = golden.Game(Hit);
        Assert.Contains("alert:attack:critical", hit);                       // for the log's own character: no "for '...'" behind it
        Assert.DoesNotContain(hit, e => e.Contains(" for '"));
    }

    // ── fix round B2: a header line counts until the first line with a timestamp, and the first name wins ──

    private const string Bravo = "Fixture Bravo Two";
    private const string HeaderShaped = "  Listener: " + Bravo;              // what the second line of a long message can look like

    private static string[] Sorted(IEnumerable<string> events) => events.OrderBy(e => e, StringComparer.Ordinal).ToArray();

    /// <summary>One more log beside a GoldenLog's own two, of another character (id 9900000002): a Local log
    /// ("local"), a game log ("game"), or the log of the chat channel "Fleet" ("channel"), which is read once a rule
    /// names that channel. It is written piece by piece, as a client writes it. What the monitor raises from it
    /// comes back from Poll with " for '‹name›'" behind it.</summary>
    private sealed class SecondLog
    {
        private readonly string _kind;
        private bool Game => _kind == "game";
        public string Path { get; }

        public SecondLog(GoldenLog golden, string kind)
        {
            _kind = kind;
            Path = Game ? System.IO.Path.Combine(golden.GameFolder, "20260101_000100_9900000002.txt")
                : System.IO.Path.Combine(golden.ChatFolder, (kind == "local" ? "Local" : "Fleet") + "_20260101_000100_9900000002.txt");
        }

        /// <summary>The header's lines as EVE writes them (GoldenLog, ChannelLogOf): a game log's third line names
        /// the listener, a chat log's ninth. With no listener the header names nobody.</summary>
        public List<string> Header(string? listener)
        {
            var lines = Game
                ? new List<string>
                {
                    "------------------------------------------------------------",
                    "  Gamelog",
                    "  Listener: " + listener,
                    "  Session Started: 2026.01.01 00:00:00",
                    "------------------------------------------------------------",
                }
                : new List<string>
                {
                    "", "", "", "",
                    "        ---------------------------------------------------------------", "",
                    "          Channel ID:      " + (_kind == "local" ? "local" : "-1"),
                    "          Channel Name:    " + (_kind == "local" ? "Local" : "Fleet"),
                    "          Listener:        " + listener,
                    "          Session started: 2026.01.01 00:00:00",
                    "        ---------------------------------------------------------------", "",
                };
            if (listener == null) lines.RemoveAt(Game ? 2 : 8);
            return lines;
        }

        /// <summary>A line with a timestamp, as this kind of log holds one: a chat log's stands behind U+FEFF.</summary>
        public string Entry(string body) => (Game ? "" : ((char)0xFEFF).ToString()) + Stamp + body;

        /// <summary>An entry that raises nothing.</summary>
        public string Filler => Entry(Game ? "(notify) nothing to see" : Bravo + " > nothing to see");

        /// <summary>An entry that this kind of log raises something from: a change of system, a hit, a rule's word.</summary>
        public string Event => _kind switch
        {
            "local" => Entry("EVE System > Channel changed to Local : Amarr"),
            "game" => Hit,
            _ => Entry(Bravo + " > cyno up"),
        };

        /// <summary>What Event raises for the log's character, sorted. A rule channel's log of nobody raises nothing;
        /// a Local log and a game log of nobody raise for "Unknown".</summary>
        public string[] Raised(string who) => Sorted((_kind switch
        {
            "local" => new[] { "system:Amarr", "alert:system_change:info" },
            "game" => new[] { "alert:attack:critical", "damage_in:player" },
            _ => who == "Unknown" ? Array.Empty<string>() : new[] { RuleAlert },
        }).Select(e => $"{e} for '{who}'"));

        /// <summary>The first write: the file as a client begins it (a chat log starts with its byte order mark).</summary>
        public void Begin(IEnumerable<string> lines) =>
            File.WriteAllText(Path, Text(lines), Game ? new UTF8Encoding(false) : Encoding.Unicode);

        /// <summary>Every later write: the lines as they are.</summary>
        public void Write(params string[] lines) =>
            File.AppendAllText(Path, Text(lines), Game ? new UTF8Encoding(false) : new UnicodeEncoding(bigEndian: false, byteOrderMark: false));

        private static string Text(IEnumerable<string> lines) => string.Concat(lines.Select(l => l + "\r\n"));
    }

    /// <summary>B2-1: a client can write a log's header in two writes, and the reader, which the first write wakes,
    /// can read between them. The second part still names the log: a header line counts until the first line with
    /// a timestamp. A line that starts like a header behind that line names nobody, and the first name stays.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]                                                          // everything up to the line that names the listener
    public void AGameLogWhoseHeaderCameInTwoPieces_GetsItsCharacter_Once(int first)
    {
        using var golden = new GoldenLog();
        var log = new SecondLog(golden, "game");
        var header = log.Header(Alpha);
        log.Begin(header.Take(first));
        Assert.Empty(golden.Poll());                                         // the first read: no character yet
        Assert.Contains(Path.GetFileName(log.Path), Tracked(golden.Monitor));

        log.Write(header.Skip(first).Append(log.Event).ToArray());           // the rest of the header and a hit
        Assert.Equal(log.Raised(Alpha), Sorted(golden.Poll()));

        log.Write(HeaderShaped, log.Event);
        Assert.Equal(log.Raised(Alpha), Sorted(golden.Poll()));              // still the header's character
    }

    /// <summary>B2-1, the regression of round B: only a game log could still take its name behind its first read. A
    /// Local log that was read between the two writes of its header belonged to nobody, and every change of system
    /// of that character went to "Unknown" until MultiPreview restarted (the released app got that right).</summary>
    [Theory]
    [InlineData(0)]                                                          // the first read saw nothing but the file's byte order mark
    [InlineData(6)]
    [InlineData(8)]                                                          // everything up to the line that names the listener
    public void ALocalLogWhoseHeaderCameInTwoWrites_GetsItsCharacter_AndTheNextChannelChangeMovesIt(int first)
    {
        using var golden = new GoldenLog();
        var log = new SecondLog(golden, "local");
        var header = log.Header(Alpha);
        log.Begin(header.Take(first));
        Assert.Empty(golden.Poll());                                         // the first read: no character yet
        Assert.Contains(Path.GetFileName(log.Path), Tracked(golden.Monitor));

        log.Write(header.Skip(first).ToArray());
        Assert.Empty(golden.Poll());
        log.Write(log.Event);
        Assert.Equal(log.Raised(Alpha), Sorted(golden.Poll()));
        Assert.Equal("Amarr", golden.Monitor.GetCharacterSystem(Alpha));
        Assert.Null(golden.Monitor.GetCharacterSystem("Unknown"));

        log.Write(HeaderShaped, log.Entry("EVE System > Channel changed to Local : Jita"));
        Assert.Equal(Sorted(new[] { $"system:Jita for '{Alpha}'", $"alert:system_change:info for '{Alpha}'" }), Sorted(golden.Poll()));
    }

    /// <summary>B2-1 for a rule channel's log: read between the two writes of its header, it raised no rule alert until
    /// the rules changed. The second part gives it its listener, whose own lines are skipped from then on.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(8)]
    public void ARuleChannelsLogWhoseHeaderCameInTwoWrites_GetsItsListener(int first)
    {
        using var golden = new GoldenLog();
        var log = new SecondLog(golden, "channel");
        var header = log.Header(Alpha);
        log.Begin(header.Take(first));
        golden.Monitor.SetCustomRules(Engine(Rule("cyno", channel: "Fleet")));
        Assert.Empty(golden.Poll());                                         // taken on and first read: nobody's yet
        Assert.Contains(Path.GetFileName(log.Path), Tracked(golden.Monitor));

        log.Write(header.Skip(first).ToArray());
        Assert.Empty(golden.Poll());
        log.Write(log.Entry(Alpha + " > cyno, said by me"), log.Event);
        Assert.Equal(log.Raised(Alpha), golden.Poll());                      // one alert: the listener's own line is skipped

        log.Write(HeaderShaped, log.Entry(Alpha + " > cyno, said by me again"), log.Event);
        Assert.Equal(log.Raised(Alpha), golden.Poll());                      // the first name stays
    }

    /// <summary>The same for a log that begins after its channel was taken on, which is how a session's log is met: a
    /// listing finds it while only the first part of its header is written. It is read again from its first line,
    /// the second part names it, and what was said in it since is matched.</summary>
    [Fact]
    public void ARuleChannelsLogThatBeginsLater_WithItsHeaderInTwoWrites_GetsItsListener_AndItsFirstLinesAreMatched()
    {
        using var golden = new GoldenLog();
        long ms = 0;
        golden.Monitor.Clock = () => ms;
        golden.Monitor.SetCustomRules(Engine(Rule("cyno", channel: "Fleet")));
        golden.Poll();                                                       // the channel is taken on: it has no log yet
        var log = new SecondLog(golden, "channel");
        var header = log.Header(Alpha);
        log.Begin(header.Take(6));
        Dated(log.Path, Day);
        ms += LogMonitorService.ChannelListingMs;
        Assert.Empty(golden.Poll());                                         // found, and read for the first time

        log.Write(header.Skip(6).Append(log.Event).ToArray());
        Assert.Equal(log.Raised(Alpha), golden.Poll());
        Assert.Empty(golden.Poll());                                         // once
    }

    /// <summary>B2-2: the first read looks for the header in a file's first 15 lines, and took the LAST line among
    /// them that starts like a header line. In a game log with such a line as its seventh (the second line of a
    /// message), every alert of that client went to the name in it. The header ends at the first line with a
    /// timestamp, and its first name stays. A chat log's header is twelve lines long with its empty lines; without
    /// them the seventh line stands right behind it, with no timestamp between.</summary>
    [Theory]
    [InlineData("game", 7)]
    [InlineData("game", 15)]
    [InlineData("local", 7)]
    [InlineData("local", 15)]
    [InlineData("channel", 7)]
    [InlineData("channel", 15)]
    public void AHeaderShapedLineAmongTheFirstFifteen_DoesNotWinOverTheHeadersName(string kind, int at)
    {
        using var golden = new GoldenLog();
        var log = new SecondLog(golden, kind);
        var lines = log.Header(Alpha).Where(l => at > 7 || l.Length > 0).ToList();
        while (lines.Count < at - 1) lines.Add(log.Filler);
        lines.Add(HeaderShaped);
        lines.Add(log.Filler);
        Assert.Equal(HeaderShaped, lines[at - 1]);
        log.Begin(lines);
        if (kind == "channel") golden.Monitor.SetCustomRules(Engine(Rule("cyno", channel: "Fleet")));
        Assert.Empty(golden.Poll());                                         // the first read: the header, then on from the end

        log.Write(log.Event);
        Assert.Equal(log.Raised(Alpha), Sorted(golden.Poll()));
    }

    /// <summary>The ruling: once a line with a timestamp was seen, a line that starts like a header line is text and
    /// names nobody, also when the log has no character: in a chat log it is another player's. That holds for what
    /// the first read sees of the file's head (before) and for what is written later (live). In a chat log the
    /// line with the timestamp is read behind U+FEFF here, as every message but the first of a read is.</summary>
    [Theory]
    [InlineData("local", false)]
    [InlineData("local", true)]
    [InlineData("channel", false)]
    [InlineData("channel", true)]
    [InlineData("game", false)]
    [InlineData("game", true)]
    public void AHeaderShapedLineBehindTheFirstLineWithATimestamp_NamesNobody(string kind, bool live)
    {
        using var golden = new GoldenLog();
        var log = new SecondLog(golden, kind);
        var behind = new[] { "the second line of a long message", log.Filler, "  Listener: " + Alpha, "          Listener:        " + Alpha };
        var head = log.Header(null);
        Assert.True(head.Count + behind.Length <= 15, "the first read must see every line");
        log.Begin(live ? head : head.Concat(behind));
        if (kind == "channel") golden.Monitor.SetCustomRules(Engine(Rule("cyno", channel: "Fleet")));
        Assert.Empty(golden.Poll());
        if (live)
        {
            log.Write(behind);
            Assert.Empty(golden.Poll());
        }

        log.Write(log.Event);
        Assert.Equal(log.Raised("Unknown"), Sorted(golden.Poll()));
        Assert.Null(golden.Monitor.GetCharacterSystem(Alpha));
    }

    /// <summary>Which line has a timestamp is told as the parsers tell it: by the bracket it starts with, and white
    /// space in front of that is passed over, as the parsers pass it. Such a line ends the header too.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhiteSpaceInFrontOfATimestamp_IsPassedOver_AsTheParsersPassIt(bool live)
    {
        using var golden = new GoldenLog();
        var log = new SecondLog(golden, "game");
        var behind = new[] { "  " + log.Filler, "  Listener: " + Alpha };
        log.Begin(live ? log.Header(null) : log.Header(null).Concat(behind));
        Assert.Empty(golden.Poll());
        if (live) log.Write(behind);

        log.Write(log.Event);
        Assert.Equal(log.Raised("Unknown"), Sorted(golden.Poll()));
    }

    /// <summary>The first read looks for the header in a file's first 15 lines and no further. A file that shows no
    /// line with a timestamp there has no header left to wait for: from then on a line that starts like a header
    /// line names nobody. With fewer lines the header may still be on its way, and its name is taken.</summary>
    [Theory]
    [InlineData("game", 14, true)]
    [InlineData("game", 15, false)]
    [InlineData("local", 14, true)]
    [InlineData("local", 15, false)]
    public void TheFirstReadWaitsForTheHeadersName_OnlyWhileTheFileHasFewerThanFifteenLines(string kind, int lines, bool named)
    {
        using var golden = new GoldenLog();
        var log = new SecondLog(golden, kind);
        var head = log.Header(null);
        while (head.Count < lines) head.Add("a line without a timestamp");
        log.Begin(head);
        Assert.Empty(golden.Poll());

        log.Write("  Listener: " + Alpha, log.Event);
        Assert.Equal(log.Raised(named ? Alpha : "Unknown"), Sorted(golden.Poll()));
    }

    /// <summary>A log that was there at startup is read on from its end, however long it is, and has its character
    /// from its head: nothing it held is raised again, and what is written from now on is raised for its
    /// character.</summary>
    [Fact]
    public void ALongLogThatWasThereAtStartup_IsReadOnFromItsEnd_AndHasItsCharacter()
    {
        var hits = Enumerable.Repeat(Hit, 300).ToArray();
        var said = Enumerable.Range(0, 300).Select(i => $"{Stamp}{Alpha} > cyno {i}").Append(Stamp + "EVE System > Channel changed to Local : Jita").ToArray();
        using var golden = new GoldenLog(gameBefore: hits, chatBefore: said);
        Assert.Equal(new[] { "system:Jita" }, golden.AtStart);              // where the listener is, told once; no alert of old

        var fleet = ChannelLog(golden, "Fleet", Alpha, "9900000002", said);
        golden.Monitor.SetCustomRules(Engine(Rule("cyno", channel: "Fleet")));
        Assert.Empty(golden.Poll());

        Assert.Equal(Sorted(new[] { "alert:attack:critical", "damage_in:player" }), Sorted(golden.Game(Hit)));
        Assert.Equal(new[] { "system:Amarr", "alert:system_change:info" }, golden.Chat(Stamp + "EVE System > Channel changed to Local : Amarr"));
        Say(fleet, Stamp + Bravo + " > cyno up");
        Assert.Equal(new[] { $"{RuleAlert} for '{Alpha}'" }, golden.Poll());
    }

    /// <summary>What lets a line with a timestamp go past the header words unread: none of them begins with a bracket
    /// or with U+FEFF, so such a line never was a header line.</summary>
    [Fact]
    public void NoHeaderWord_BeginsLikeALineWithATimestamp()
    {
        var words = AlertPatterns.Get("log_header_keys");
        Assert.True(words.Length >= 10, "the header words were not read: the test proves nothing");
        Assert.All(words, word => Assert.True(word.Length > 0 && word[0] != '[' && word[0] != (char)0xFEFF && !char.IsWhiteSpace(word[0])));
    }

    // ── fix round B2: which log of a channel is new, the clock, and a log's name in capitals ──

    /// <summary>B2-3: a log that is copied into the folder (a backup put back, a log from another PC) has the moment of
    /// the copy as its creation time, so it looked like a session that had just begun, and every line it held raised
    /// its alert once. A copy keeps the last write of its original, which is before its creation: such a log is
    /// history and is read on from its end. A log a client begins is written after it was created, and is still
    /// read from behind its header.</summary>
    [Fact]
    public void AChannelLogThatWasCopiedIn_IsNotReplayed_OneThatAClientBegins_IsReadFromBehindItsHeader()
    {
        using var golden = new GoldenLog();
        long ms = 0;
        golden.Monitor.Clock = () => ms;
        Dated(ChannelLog(golden, "Fleet", "golden delta", "9900000003"), Day);
        golden.Monitor.SetCustomRules(Engine(Rule("cyno", channel: "Fleet")));
        golden.Poll();

        var copied = ChannelLogOf(golden, "Fleet", Alpha, "9900000002", "20251231_230000", Stamp + Bravo + " > cyno, said in a session long over");
        File.SetCreationTime(copied, Day.AddHours(2));
        File.SetLastWriteTime(copied, Day.AddHours(-1));                     // last written before it was created: a copy
        var begun = ChannelLogOf(golden, "Fleet", Listener, "9900000001", "20260101_130000", Stamp + Alpha + " > cyno up");
        File.SetCreationTime(begun, Day.AddHours(1));
        File.SetLastWriteTime(begun, Day.AddHours(1).AddMinutes(5));         // written since it was created: a session
        ms += LogMonitorService.ChannelListingMs;
        Assert.Equal(new[] { RuleAlert }, golden.Poll().Concat(golden.Poll()));   // the session's line, for its listener
        Assert.Contains(Path.GetFileName(copied), Tracked(golden.Monitor));

        Say(copied, Stamp + Bravo + " > cyno now");                          // read on from its end, like any log that was there
        Assert.Equal(new[] { $"{RuleAlert} for '{Alpha}'" }, golden.Poll());
    }

    /// <summary>B2-4: Clock is a public property, and with no clock every scan threw once a rule named a chat channel:
    /// the reading loop then never came to read a line. Setting it to nothing changes nothing.</summary>
    [Fact]
    public void AClockOfNothing_IsNotTaken_AndAScanWithChannelRulesDoesNotThrow()
    {
        using var golden = new GoldenLog();
        var fleet = Path.GetFileName(ChannelLog(golden, "Fleet", Listener));
        golden.Monitor.SetCustomRules(Engine(Rule("cyno", channel: "Fleet")));
        var own = golden.Monitor.Clock;
        golden.Monitor.Clock = null!;
        golden.Poll();                                                       // the scan that lists the channel, by the clock
        Assert.Contains(fleet, Tracked(golden.Monitor));
        Assert.Same(own, golden.Monitor.Clock);

        // A clock that was given stays, and the listings are still counted by it.
        using var timed = new GoldenLog();
        long ms = 1000;
        Func<long> mine = () => ms;
        timed.Monitor.Clock = mine;
        timed.Monitor.Clock = null!;
        Assert.Same(mine, timed.Monitor.Clock);
        timed.Monitor.SetCustomRules(Engine(Rule("cyno", channel: "Corp")));
        timed.Poll();                                                        // listed: there is no log yet
        var corp = Path.GetFileName(ChannelLog(timed, "Corp", Listener));
        ms += LogMonitorService.ChannelListingMs - 1;
        timed.Poll();
        Assert.DoesNotContain(corp, Tracked(timed.Monitor));
        ms++;
        timed.Poll();
        Assert.Contains(corp, Tracked(timed.Monitor));
    }

    /// <summary>B2-5: a listing takes on the twelve logs of a channel that were written last. With more than twelve
    /// characters in a channel, the log of a session that begins can be outside the twelve when a listing first
    /// sees it (the others were written since) and is taken on by a later listing, once it is written to. It still
    /// began after its channel was taken on, and what was said in it is matched. Round B counted a log as new in
    /// the first listing that saw it and never again, so this one was read on from its end.</summary>
    [Fact]
    public void WithMoreThanTwelveCharacters_ALogThatBeganOutsideTheTwelve_IsReadFromBehindItsHeader_WhenItIsTakenOn()
    {
        using var golden = new GoldenLog();
        long ms = 0;
        golden.Monitor.Clock = () => ms;
        var twelve = Enumerable.Range(0, LogMonitorService.ChannelLogsTaken)
            .Select(i => ChannelLog(golden, "Fleet", "golden delta", $"99000001{i:00}")).ToList();
        foreach (var log in twelve) Dated(log, Day);
        golden.Monitor.SetCustomRules(Engine(Rule("cyno", channel: "Fleet")));
        golden.Poll();                                                       // the channel is taken on, with twelve logs
        Assert.Equal(2 + LogMonitorService.ChannelLogsTaken, Tracked(golden.Monitor).Count);

        // A thirteenth character logs in an hour later, and the twelve others are written after that.
        var began = ChannelLogOf(golden, "Fleet", Alpha, "9900000002", "20260101_130000", Stamp + Bravo + " > cyno up");
        Dated(began, Day.AddHours(1));
        foreach (var log in twelve) File.SetLastWriteTime(log, Day.AddHours(2));
        ms += LogMonitorService.ChannelListingMs;
        Assert.Empty(golden.Poll());
        Assert.DoesNotContain(Path.GetFileName(began), Tracked(golden.Monitor));   // listed, and outside the twelve

        Say(began, Stamp + Bravo + " > cyno again");
        File.SetLastWriteTime(began, Day.AddHours(3));                       // written to: now one of the twelve
        ms += LogMonitorService.ChannelListingMs;
        var raised = golden.Poll().Concat(golden.Poll()).ToList();           // taken on, its header read; then its lines
        Assert.Contains(Path.GetFileName(began), Tracked(golden.Monitor));
        Assert.Equal(new[] { $"{RuleAlert} for '{Alpha}'", $"{RuleAlert} for '{Alpha}'" }, raised);
        Assert.Empty(golden.Poll());                                         // each line once
    }

    /// <summary>The other side of B2-5: what the folder held when the channel was taken on is history, also a log that
    /// was outside the twelve then, and also when it is the one created last of them all. Taken on later, it is
    /// read on from its end: nothing said in it before the channel was read is raised late.</summary>
    [Fact]
    public void WithMoreThanTwelveCharacters_ALogThatWasThereOutsideTheTwelve_IsReadOnFromItsEnd_WhenItIsTakenOn()
    {
        using var golden = new GoldenLog();
        long ms = 0;
        golden.Monitor.Clock = () => ms;
        var twelve = Enumerable.Range(0, LogMonitorService.ChannelLogsTaken)
            .Select(i => ChannelLog(golden, "Fleet", "golden delta", $"99000001{i:00}")).ToList();
        foreach (var log in twelve)
        {
            File.SetCreationTime(log, Day);
            File.SetLastWriteTime(log, Day.AddHours(2));
        }
        var quiet = ChannelLogOf(golden, "Fleet", Alpha, "9900000002", "20260101_130000", Stamp + Bravo + " > cyno, before the channel was read");
        Dated(quiet, Day.AddHours(1));                                       // created last, written first
        golden.Monitor.SetCustomRules(Engine(Rule("cyno", channel: "Fleet")));
        Assert.Empty(golden.Poll());                                         // the channel is taken on, with thirteen logs
        Assert.DoesNotContain(Path.GetFileName(quiet), Tracked(golden.Monitor));

        File.SetLastWriteTime(quiet, Day.AddHours(3));                       // written to: now one of the twelve
        ms += LogMonitorService.ChannelListingMs;
        Assert.Empty(golden.Poll().Concat(golden.Poll()));
        Assert.Contains(Path.GetFileName(quiet), Tracked(golden.Monitor));
        Say(quiet, Stamp + Bravo + " > cyno now");
        Assert.Equal(new[] { $"{RuleAlert} for '{Alpha}'" }, golden.Poll());
    }

    /// <summary>A log is read from behind its header once. When two logs of one character are written by turns (the
    /// same character on two servers), each takes the other's place at a listing: a log that was read from behind
    /// its header before is then read on from its end, and nothing in it is raised a second time.</summary>
    [Fact]
    public void ALogThatWasReadFromBehindItsHeader_IsReadOnFromItsEnd_WhenItIsTakenOnAgain()
    {
        using var golden = new GoldenLog();
        long ms = 0;
        golden.Monitor.Clock = () => ms;
        golden.Monitor.SetCustomRules(Engine(Rule("cyno", channel: "Fleet")));
        golden.Poll();                                                       // the channel is taken on: it has no log yet

        var one = ChannelLogOf(golden, "Fleet", Listener, "9900000001", "20260101_130000", Stamp + Alpha + " > cyno in the first");
        Dated(one, Day.AddHours(1));
        ms += LogMonitorService.ChannelListingMs;
        Assert.Equal(new[] { RuleAlert }, golden.Poll().Concat(golden.Poll()));
        var two = ChannelLogOf(golden, "Fleet", Listener, "9900000001", "20260101_140000", Stamp + Alpha + " > cyno in the second");
        Dated(two, Day.AddHours(2));
        ms += LogMonitorService.ChannelListingMs;
        Assert.Equal(new[] { RuleAlert }, golden.Poll().Concat(golden.Poll()));   // a later session: from behind its header

        File.SetLastWriteTime(one, Day.AddHours(3));                         // the first is written again
        ms += LogMonitorService.ChannelListingMs;
        Assert.Empty(golden.Poll().Concat(golden.Poll()));
        Assert.Contains(Path.GetFileName(one), Tracked(golden.Monitor));
        Assert.DoesNotContain(Path.GetFileName(two), Tracked(golden.Monitor));
        File.SetLastWriteTime(two, Day.AddHours(4));                         // then the second
        ms += LogMonitorService.ChannelListingMs;
        Assert.Empty(golden.Poll().Concat(golden.Poll()));
        Assert.Contains(Path.GetFileName(two), Tracked(golden.Monitor));
        Say(two, Stamp + Alpha + " > cyno now");
        Assert.Equal(new[] { RuleAlert }, golden.Poll());
    }

    /// <summary>P66 (3): the hour the clocks go back. A character's log of the first pass of the repeated hour is
    /// written at a LATER local time than its next session's log, which is written in the second pass. The new
    /// session's log must still be the one taken on, and read from behind its header, whatever the local clock says;
    /// the old one is let go. The times are set in UTC, so the test does not depend on the machine's time zone (the
    /// instants are the moments the clocks go back in the EU and in the four US zones).</summary>
    [Theory]
    [InlineData(2026, 10, 25, 1)]
    [InlineData(2026, 11, 1, 6)]
    [InlineData(2026, 11, 1, 7)]
    [InlineData(2026, 11, 1, 8)]
    [InlineData(2026, 11, 1, 9)]
    public void InTheHourTheClocksGoBack_TheNewSessionsLog_IsTakenOn_AndTheOldOneIsNotPreferred(int year, int month, int day, int hour)
    {
        var change = new DateTime(year, month, day, hour, 0, 0, DateTimeKind.Utc);
        using var golden = new GoldenLog();
        long ms = 0;
        golden.Monitor.Clock = () => ms;
        var older = ChannelLogOf(golden, "Fleet", "golden delta", "9900000003", "20261025_000000", Stamp + Alpha + " > cyno, long ago");
        File.SetCreationTimeUtc(older, change.AddHours(-2));
        File.SetLastWriteTimeUtc(older, change.AddMinutes(-30));             // the first pass of the repeated hour
        golden.Monitor.SetCustomRules(Engine(Rule("cyno", channel: "Fleet")));
        golden.Poll();                                                       // the channel is taken on with the one log
        Assert.Contains(Path.GetFileName(older), Tracked(golden.Monitor));

        var began = ChannelLogOf(golden, "Fleet", "golden delta", "9900000003", "20261025_001500", Stamp + Alpha + " > cyno up");
        File.SetCreationTimeUtc(began, change.AddMinutes(5));                // the second pass: later in UTC, a smaller local reading
        File.SetLastWriteTimeUtc(began, change.AddMinutes(10));
        ms += LogMonitorService.ChannelListingMs;
        var raised = golden.Poll().Concat(golden.Poll()).ToList();           // taken on, its header read; then its lines

        Assert.Contains(Path.GetFileName(began), Tracked(golden.Monitor));
        Assert.DoesNotContain(Path.GetFileName(older), Tracked(golden.Monitor));
        Assert.Equal(new[] { $"{RuleAlert} for 'golden delta'" }, raised);   // what the new session said, from behind its header
    }

    /// <summary>B2-6 through the reader: Windows lists "Local_*.txt" without regard to case, and the name check took
    /// the ".txt" as written. A Local log whose name ends in ".TXT" is a Local log.</summary>
    [Fact]
    public void ALocalLogWhoseNameEndsInCapitals_IsReadAsLocal()
    {
        using var golden = new GoldenLog();
        var local = Path.Combine(golden.ChatFolder, "Local_20260101_000100.TXT");
        File.WriteAllText(local, string.Concat(new SecondLog(golden, "local").Header(Alpha).Select(l => l + "\r\n")), Encoding.Unicode);
        Assert.Empty(golden.Poll());
        Assert.Contains("Local_20260101_000100.TXT", Tracked(golden.Monitor));

        Say(local, Stamp + "EVE System > Channel changed to Local : Amarr");
        Assert.Equal(new[] { $"system:Amarr for '{Alpha}'", $"alert:system_change:info for '{Alpha}'" }, golden.Poll());
    }

    // ── a rule's alert that goes wrong ──

    /// <summary>A listener that throws on a rule's alert is recorded like any line that throws: the type and the
    /// stack, nothing of the line. The matched text is taken back, and the next line is read.</summary>
    [Fact]
    public void AListenerThatThrowsOnARulesAlert_IsRecordedWithoutTheLine_AndTheNextLineIsRead()
    {
        var log = Errors();
        using var golden = new GoldenLog();
        golden.Monitor.Errors = log;
        var fleet = ChannelLog(golden, "Fleet", Listener);
        golden.Monitor.SetCustomRules(Engine(Rule("cyno", channel: "Fleet")));
        golden.Poll();
        bool thrown = false;
        golden.Monitor.AlertTriggered += (_, _, _) =>
        {
            if (thrown) return;
            thrown = true;
            throw new InvalidDataException("POISON-MESSAGE");
        };

        // The line that throws is read by itself: were the matched text not taken back when a listener throws,
        // nothing behind it in the same read would put that right.
        Say(fleet, Stamp + Alpha + " > cyno SECRET-WORDS");
        Assert.Equal(new[] { RuleAlert }, golden.Poll());
        Assert.Null(golden.Monitor.RaisingCustomText);
        Say(fleet, Stamp + Alpha + " > cyno again");
        Assert.Equal(new[] { RuleAlert }, golden.Poll());
        Assert.Null(golden.Monitor.RaisingCustomText);
        Assert.Equal(1, log.Count);
        var logged = File.ReadAllText(log.FilePath);
        Assert.Contains("LogMonitor:Line: InvalidOperationException: A log line made a parser or a listener throw: InvalidDataException", logged);
        Assert.DoesNotContain("POISON-MESSAGE", logged, StringComparison.Ordinal);
        Assert.DoesNotContain("SECRET-WORDS", logged, StringComparison.Ordinal);
        Assert.DoesNotContain(Alpha, logged, StringComparison.Ordinal);
        Assert.DoesNotContain("Fleet_", logged, StringComparison.Ordinal);
    }
}
