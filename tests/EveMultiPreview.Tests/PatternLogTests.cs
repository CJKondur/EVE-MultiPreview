using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #24, the 8 languages an EVE client has (English, German, French, Spanish, Russian, Japanese, Korean,
/// Chinese; EVE has no Italian client). Fixtures/logs/patterns.*.json holds one log line per pattern of
/// Resources/alert_patterns.json, built by tools/golden-logs/derive_patterns.py from the pattern's own text.
/// What this proves: every pattern still reaches the event it was added for, through the real reader, with that
/// language's log header. What it can't prove: that a real client writes that text. Only a real log can (the English
/// lines in en.json are that).</summary>
public class PatternLogTests
{
    private static readonly string[] Languages = LogFixtures.Languages;

    /// <summary>How many lines each language's file holds today (one per pattern of alert_patterns.json that the language
    /// needs). A pattern deleted, and derive_patterns.py run again, would shrink the fixtures silently without this.</summary>
    private static readonly Dictionary<string, int> LineCounts = new()
    {
        ["de"] = 35, ["en"] = 48, ["es"] = 36, ["fr"] = 37, ["ja"] = 34, ["ko"] = 35, ["ru"] = 37, ["zh"] = 43,
    };

    /// <summary>For a message: the language and the key only when they are known ones, never what a fixture says.</summary>
    private static string Known(string value, IEnumerable<string> known) => known.Contains(value) ? value : "?";

    private static readonly Dictionary<string, string[]> AppPatterns =
        JsonSerializer.Deserialize<Dictionary<string, string[]>>(File.ReadAllText(RepoPaths.File("Resources", "alert_patterns.json"), Encoding.UTF8))!;

    private static IEnumerable<(PatternFile File, PatternLine Line, int Number)> AllLines() =>
        LogFixtures.Patterns.SelectMany(f => f.Lines.Select((l, i) => (f, l, i)));

    private static string Show(IEnumerable<string> events) => "[" + string.Join(", ", events) + "]";

    [Fact]
    public void EveryClientLanguage_HasItsFile()
    {
        Assert.True(Languages.SequenceEqual(LogFixtures.Patterns.Select(f => f.Language).OrderBy(l => l, StringComparer.Ordinal)),
            "the pattern files are not the 8 languages of an EVE client");
        Assert.True(LogFixtures.Patterns.All(f => f.Origin == "pattern"), "a pattern file says an origin other than 'pattern'");
        Assert.True(LogFixtures.Patterns.All(f => AppPatterns["log_header_keys"].Contains(f.Header)), "a pattern file names a header that is not one of log_header_keys");
    }

    [Fact]
    public void EveryLanguage_HasItsLines_AllOfThem()
    {
        var wrong = CountProblems(LogFixtures.Patterns);
        Assert.True(wrong.Count == 0, string.Join("; ", wrong) + " (tools/golden-logs/derive_patterns.py; update LineCounts when a pattern was added or removed on purpose)");
    }

    [Fact]
    public void EveryPatternLine_RaisesWhatItsPatternIsFor()
    {
        var wrong = new List<string>();
        foreach (var (file, line, number) in AllLines())
        {
            var (text, slots) = LogFixtures.Fill(line.Template, number);
            foreach (bool pveMode in new[] { false, true })
            {
                // A header line tests the header word itself: the log is that language's, the line a plain English one.
                using var golden = new GoldenLog(pveMode, headerKey: line.Log == "header" ? line.Pattern : file.Header);
                var raised = line.Log == "chat" ? golden.Chat(text) : golden.Game(text);
                var expected = LogFixtures.Resolve(line.Expected(pveMode), slots);
                if (!expected.SequenceEqual(raised))
                    wrong.Add($"{Known(file.Language, Languages)} {Known(line.Key, AppPatterns.Keys)} #{number + 1}{(pveMode ? " in PvE mode" : "")}: expected {LogFixtures.Hide(Show(expected), slots)}, raised {LogFixtures.Hide(Show(raised), slots)}");
            }
        }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    /// <summary>The same guard as for the English lines, for lines that have no shape: outside its {slots}, a line's
    /// text is exactly the app's own pattern (public text in the repo; only white space may differ), so no name can be
    /// in it. The slots are filled from the pool when the test runs.</summary>
    [Fact]
    public void EveryPatternLine_IsItsPatternAndSlots()
    {
        var bad = PatternProblems(AllLines());
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    /// <summary>The guard of <see cref="EveryPatternLine_IsItsPatternAndSlots"/>, over any lines. Its messages name the
    /// language and key only when they are known ones, and the line's number; never what a fixture says.</summary>
    private static List<string> PatternProblems(IEnumerable<(PatternFile File, PatternLine Line, int Number)> lines)
    {
        var every = AppPatterns.Values.SelectMany(v => v).ToHashSet();
        var bad = new List<string>();
        foreach (var (file, line, number) in lines)
        {
            string where = $"{Known(file.Language, Languages)} {Known(line.Key, AppPatterns.Keys)} #{number + 1}";
            if (!AppPatterns.TryGetValue(line.Key, out var entries) || !entries.Contains(line.Pattern)) { bad.Add(where + ": its pattern is not in alert_patterns.json"); continue; }
            if (line.Pattern2 != null && !every.Contains(line.Pattern2)) { bad.Add(where + ": its second pattern is not in alert_patterns.json"); continue; }

            var start = line.Log == "chat"
                ? Regex.Match(line.Template, @"\A\[ \{ts\} \] (?<sender>.+?) > ")
                : Regex.Match(line.Template, @"\A\[ \{ts\} \] \((combat|notify|question|None|mining)\) ");
            if (!start.Success) { bad.Add(where + ": doesn't start like a log line"); continue; }
            if (line.Log == "chat" && (start.Groups["sender"].Value != line.Sender || !AppPatterns["chat_system_sender"].Contains(line.Sender)))
            { bad.Add(where + ": its speaker is not one of chat_system_sender"); continue; }

            string body = line.Template[start.Length..].Replace("<color=0xffccff66><b>{n}</b> ", "");
            string own = Regex.Replace(body, @"\{[a-z]+\d?\}", "");
            if (own.Contains('<') || own.Contains('{')) { bad.Add(where + ": holds markup or a slot the guard doesn't know"); continue; }
            string pattern = line.Key.EndsWith("_regex", StringComparison.Ordinal) ? Literal(line.Pattern) : line.Pattern;
            string seen = NoSpace(own);
            string allowed = line.Key switch
            {
                "log_header_keys" => line.Pattern2 ?? "",                       // the header word is in the header, not in the line
                "warp_scramble_combat" => pattern + "from to you!",             // the line's own words around the slot
                // The pattern starts at the bracket that closes "({ship})", whose opening bracket the template keeps.
                "combat_miss" when pattern.Length > 0 && (pattern[0] == ')' || pattern[0] == '\uFF09') => (pattern[0] == ')' ? "(" : "\uFF08") + pattern,
                // The pattern ends in a class [:colon] that the template fills with one colon, half or full width.
                "local_regex" when seen.Length > 0 && (seen[^1] == ':' || seen[^1] == '\uFF1A') => pattern + seen[^1],
                _ => pattern + line.Pattern2,
            };
            if (seen != NoSpace(allowed)) bad.Add(where + ": holds text that is not its pattern's");
        }
        return bad;
    }

    private static List<string> CountProblems(IEnumerable<PatternFile> files) =>
        files.Where(f => !LineCounts.TryGetValue(f.Language, out var count) || f.Lines.Length != count)
            .Select(f => $"{Known(f.Language, Languages)} has {f.Lines.Length} lines, expected {LineCounts.GetValueOrDefault(f.Language)}").ToList();

    /// <summary>The guards refuse a line whose text differs from its pattern in a digit, a mark or a word, and a file
    /// that lost a line, and none of their messages carries what the bad fixture said.</summary>
    [Fact]
    public void ThePatternGuards_RefuseAnAlteredLine_AndNeverPrintIt()
    {
        var english = LogFixtures.Patterns.Single(f => f.Language == "en");
        var scramble = english.Lines.Select((l, i) => (File: english, Line: l, Number: i)).First(x => x.Line.Key == "warp_scramble_combat");
        Assert.Empty(PatternProblems(new[] { scramble }));
        foreach (var altered in new[] { " 1234", "!!", " Somebody", "99" })
        {
            var line = scramble.Line with { Template = scramble.Line.Template.Replace("to you!", "to you!" + altered) };
            Assert.Single(PatternProblems(new[] { (scramble.File, line, scramble.Number) }));
        }
        var digit = scramble.Line with { Template = scramble.Line.Template.Replace("attempt", "attempt7") };
        Assert.Single(PatternProblems(new[] { (scramble.File, digit, scramble.Number) }));

        var named = new PatternFile("Somebody Else", "pattern", "Listener", new[] { scramble.Line with { Key = "Somebody Else", Template = "Somebody Else" } });
        var messages = string.Join("\n", PatternProblems(named.Lines.Select((l, i) => (named, l, i))).Concat(CountProblems(new[] { named })));
        Assert.NotEmpty(messages);
        Assert.DoesNotContain("Somebody", messages, StringComparison.Ordinal);

        Assert.Empty(CountProblems(LogFixtures.Patterns));
        var shorter = english with { Lines = english.Lines.Skip(1).ToArray() };
        Assert.Single(CountProblems(new[] { shorter }));
    }

    /// <summary>A pattern added to alert_patterns.json without a line here fails, so the next one gets its test too.</summary>
    [Fact]
    public void EveryPattern_HasALine()
    {
        var lines = AllLines().Select(x => (x.Line.Key, x.Line.Pattern)).ToHashSet();
        var senders = AllLines().Select(x => x.Line.Sender).Where(s => s != null).ToHashSet();
        var without = new List<string>();
        foreach (var (key, entries) in AppPatterns)
        {
            for (int i = 0; i < entries.Length; i++)
                if (key == "chat_system_sender" ? !senders.Contains(entries[i]) : !lines.Contains((key, entries[i])))
                    without.Add($"{key} #{i + 1}");
        }
        Assert.True(without.Count == 0, "Patterns with no fixture line (run tools/golden-logs/derive_patterns.py): " + string.Join(", ", without));
    }

    /// <summary>IDEAS P54: a key of alert_patterns.json that no code names is dead text (jump, local_change and undock were:
    /// the *_regex keys replaced them). Every key is a quoted literal in LogMonitorService.cs, the only reader of the
    /// file's keys (AlertPatterns looks a key up by the name it is given and never walks the file).</summary>
    [Fact]
    public void EveryPatternKey_IsReadByTheLogMonitor()
    {
        var code = File.ReadAllText(RepoPaths.File("Services", "LogMonitorService.cs"));
        var unread = AppPatterns.Keys.Where(key => !code.Contains("\"" + key + "\"", StringComparison.Ordinal)).OrderBy(k => k, StringComparer.Ordinal).ToList();
        Assert.True(unread.Count == 0, "Keys of alert_patterns.json that no code reads (take them out, or read them): " + string.Join(", ", unread));
    }

    private static string NoSpace(string text) => new(text.Where(c => !char.IsWhiteSpace(c)).ToArray());

    /// <summary>The text of a capture pattern without its regex syntax: groups, classes, \s and quantifiers go, an escaped
    /// character stays as itself.</summary>
    private static string Literal(string pattern)
    {
        var text = new StringBuilder();
        for (int i = 0; i < pattern.Length; i++)
        {
            char c = pattern[i];
            if (c == '\\') { i++; if (!"sdwSDW".Contains(pattern[i])) text.Append(pattern[i]); }
            else if (c == '(') i = pattern.IndexOf(')', i);
            else if (c == '[') i = pattern.IndexOf(']', i);
            else if (!"+*?".Contains(c)) text.Append(c);
        }
        return text.ToString();
    }

    // ── Names and headers a non-English client writes differently ──

    private static string Stamp => $"[ {LogFixtures.Timestamp} ] ";
    private static string[] Systems => LogFixtures.Pool["system"];

    /// <summary>A non-English client wraps every name as &lt;localized hint="…"&gt;…*&lt;/localized&gt;. Which side is English
    /// depends on the player's "English names" setting, and EVE leaves the closing tag out on some lines (#86).
    /// The display names here are invented.</summary>
    [Theory]
    [InlineData("<localized hint=\"{0}\">星系甲*</localized>")]                         // a Chinese client: the hint is English
    [InlineData("<localized hint=\"Система\">{0}*</localized>")]   // a Russian client showing English names: the text is
    [InlineData("<localized hint=\"{0}\">星系甲*")]                                     // no closing tag
    public void ALocalizedName_IsReadAsItsEnglishName(string wrapped)
    {
        using var golden = new GoldenLog();
        Assert.Equal(new[] { $"system:{Systems[1]}", "alert:system_change:info" },
            golden.Game(Stamp + $"(None) Jumping from {Systems[0]} to " + string.Format(wrapped, Systems[1])));
    }

    /// <summary>CJK clients put a full-width colon after the header word; an alert must still find its character.</summary>
    [Fact]
    public void AHeaderWithAFullWidthColon_StillNamesTheCharacter()
    {
        using var golden = new GoldenLog(headerKey: "收听者", colon: "\uFF1A");
        Assert.Equal(new[] { "alert:follow_warp:warning" }, golden.Game(Stamp + $"(notify) Following {LogFixtures.Pool["char"][0]} in warp"));
    }

    /// <summary>A mining laser the client writes with another first letter (or in capitals) than the list holds it by
    /// ("extractor minero" is listed in lower case) still counts as a mining module, so the crystal alert is raised
    /// (P49 gate). Only the module name is case-blind: the crystal sentence itself stays an exact match.</summary>
    [Fact]
    public void ACrystalBreak_OnAModuleNamedInAnotherCase_IsStillRaised()
    {
        const string listed = "extractor minero";
        Assert.Contains(listed, AppPatterns["mining_module_names"]);
        string sentence = AppPatterns["mining_crystal_broken"].Single(p => p.StartsWith("se desactiva por", StringComparison.Ordinal));
        foreach (var written in new[] { "Extractor minero", listed.ToUpperInvariant() })
        {
            Assert.NotEqual(listed, written);
            using var golden = new GoldenLog(headerKey: "Oyente");
            Assert.Equal(new[] { "alert:mine_crystal_broken:warning" }, golden.Game(Stamp + $"(notify) {written} II {sentence}"));
        }
        using var exact = new GoldenLog(headerKey: "Oyente");
        Assert.Empty(exact.Game(Stamp + $"(notify) {listed} II {sentence.ToUpperInvariant()}"));
    }

    /// <summary>A log whose header names no character gives its alerts to "Unknown": the fixture harness shows that as
    /// a wrong name, which is what makes a broken header word fail the tests above.</summary>
    [Fact]
    public void AnUnknownHeaderWord_LeavesTheAlertWithoutItsCharacter()
    {
        using var golden = new GoldenLog(headerKey: "Zuhörer");
        Assert.Equal(new[] { "alert:follow_warp:warning for 'Unknown'" }, golden.Game(Stamp + $"(notify) Following {LogFixtures.Pool["char"][0]} in warp"));
    }
}
