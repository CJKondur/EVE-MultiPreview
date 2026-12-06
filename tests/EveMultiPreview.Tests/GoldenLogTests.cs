using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #24, golden logs: every kind of line an English EVE client writes that the log monitor reacts to,
/// and the look-alikes it must ignore, run through the real monitor. The lines keep EVE's wording and markup as it
/// was found in real logs; every name, ticker, id and time in them comes from Fixtures/logs/pool.json, and every
/// number is a made-up run of at most 7 digits. All 11 files of the fixtures folder are pinned by SHA-256
/// (<see cref="LogFixtures.Pins"/>) and nothing is read from them before every pin holds, so a failure message may quote
/// pinned, reviewed text but never text of an unreviewed file. The guards that load a damaged copy on purpose name a file
/// and an entry number only.</summary>
public class GoldenLogTests
{
    /// <summary>A copy of the fixtures folder to damage on purpose; the real one is never written.</summary>
    private static void CopyFixtures(TempDir to)
    {
        foreach (var file in Directory.GetFiles(LogFixtures.Folder)) File.Copy(file, to.File(Path.GetFileName(file)));
    }

    /// <summary>Replaces the first <paramref name="from"/> in a copied file; false when it was not there (the test would prove nothing).</summary>
    private static bool Damage(TempDir copy, string name, string from, string to)
    {
        var text = File.ReadAllText(copy.File(name));
        int at = text.IndexOf(from, StringComparison.Ordinal);
        if (at < 0) return false;
        File.WriteAllText(copy.File(name), text[..at] + to + text[(at + from.Length)..], new System.Text.UTF8Encoding(false));
        return true;
    }

    /// <summary>The bugs the fixtures showed that are still open, by the label their shapes carry. A shape with one of
    /// these labels is checked against what the monitor does today ("today"), so the suite stays green and the bug stays
    /// written down. Fixing one means removing its label here and its "today" lines in the fixtures, in the same change.</summary>
    private static readonly string[] OpenGaps = Array.Empty<string>();

    private static string Stamp => $"[ {LogFixtures.Timestamp} ] ";
    private static string[] Systems => LogFixtures.Pool["system"];

    private static IReadOnlyList<string> Raised(string log, string line, bool pveMode)
    {
        using var golden = new GoldenLog(pveMode);
        return log == "chat" ? golden.Chat(line) : golden.Game(line);
    }

    private static string Show(IEnumerable<string> events) => "[" + string.Join(", ", events) + "]";

    [Fact]
    public void EveryEnglishLine_RaisesWhatItsShapeSays()
    {
        var shapes = LogFixtures.Shapes.ToDictionary(s => s.Id);
        var wrong = new List<string>();
        foreach (var entry in LogFixtures.English)
        {
            if (!shapes.TryGetValue(entry.Shape, out var shape)) continue;      // EveryEnglishLine_HoldsOnlyPoolNames reports both
            var slots = LogFixtures.Slots(shape.Template, entry.Line);
            if (slots == null) continue;
            foreach (bool pveMode in new[] { false, true })
            {
                var expected = LogFixtures.Resolve(shape.Expected(pveMode), slots);
                var raised = Raised(shape.Log, entry.Line, pveMode);
                if (!expected.SequenceEqual(raised))
                    wrong.Add($"{shape.Id}{(pveMode ? " in PvE mode" : "")}: expected {LogFixtures.Hide(Show(expected), slots)}, raised {LogFixtures.Hide(Show(raised), slots)}");
            }
        }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong.Distinct()));
    }

    /// <summary>The privacy guard, and it runs anywhere: a fixture line is accepted only as its shape's template with
    /// pool values in the slots. Anything else in a line (a real name, a real id, free text) fails here. The message
    /// gives the line's number and shape, never its text.</summary>
    [Fact]
    public void EveryEnglishLine_HoldsOnlyPoolNames()
    {
        var shapes = LogFixtures.Shapes.ToDictionary(s => s.Id);
        var bad = new List<string>();
        for (int i = 0; i < LogFixtures.English.Count; i++)
        {
            var entry = LogFixtures.English[i];
            if (!shapes.TryGetValue(entry.Shape, out var shape)) bad.Add($"line {i + 1}: its shape is not one of shapes.en.json");
            else if (LogFixtures.Slots(shape.Template, entry.Line) == null) bad.Add($"line {i + 1} ({shape.Id}) is not its template filled from pool.json");
            else if (entry.Origin != shape.Source) bad.Add($"line {i + 1} ({shape.Id}) says an origin other than its shape's");
        }
        Assert.NotEmpty(LogFixtures.English);
        Assert.True(bad.Count == 0, "Fixtures/logs/en.json: " + string.Join("; ", bad));
    }

    /// <summary>What the tests enforce about the pool: its characters are built from approved made-up words (whole names,
    /// at least one marking word), its tickers are on a closed list, its ids are three fixed runs above any id EVE gives
    /// out, the time and type id are fixed digits, and nothing is listed twice. The other lists (ships, NPCs, systems ...)
    /// are public game data pinned by hash (<see cref="ThePinnedFiles_AreTheOnesReviewed"/>), not checked name by name.</summary>
    [Fact]
    public void ThePool_NamesItselfAsInvented()
    {
        var problems = LogFixtures.PoolProblems(LogFixtures.Pool, LogFixtures.Listener, LogFixtures.Timestamp, LogFixtures.TypeId);
        Assert.True(problems.Count == 0, string.Join("; ", problems));
        Assert.True(LogFixtures.PoolKinds.OrderBy(k => k, StringComparer.Ordinal)
            .SequenceEqual(LogFixtures.Pool.Keys.OrderBy(k => k, StringComparer.Ordinal)), "pool.json holds other lists than the known ones");
    }

    [Fact]
    public void ThePool_RefusesAValueThatOnlyLooksInvented_WithoutPrintingIt()
    {
        var pool = LogFixtures.Pool.ToDictionary(p => p.Key, p => p.Value.ToArray());
        pool["char"] = pool["char"].Concat(new[] { "Somebody Else", "Fixture Somebody Else", "Marigolden Sky", "Fixture" + "  Alpha" }).ToArray();
        pool["corp"] = pool["corp"].Concat(new[] { "FOX", "FLEX" }).ToArray();
        pool["id"] = pool["id"].Concat(new[] { "9900000099", "12345", "99000000٣٣" }).ToArray();
        var problems = LogFixtures.PoolProblems(pool, "Somebody Different", "2025.12.31 23:59:59", "free text");

        Assert.Equal(4 + 2 + 3 + 1 + 1 + 1, problems.Count(p => !p.Contains("twice")));
        var all = string.Join("\n", problems);
        foreach (var value in new[] { "Somebody", "Marigolden", "FLEX", "FOX", "9900000099", "12345", "free text", "2025.12.31" })
            Assert.False(all.Contains(value, StringComparison.Ordinal), "a guard message printed a bad value");
    }

    [Fact]
    public void AMessageAboutALine_HidesItsSlotValues()
    {
        var slots = new Dictionary<string, string> { ["char"] = "Somebody Else", ["system"] = "Nowhere" };
        var shown = LogFixtures.Hide("[system:Nowhere, hit by Somebody Else]", slots);
        Assert.False(shown.Contains("Somebody", StringComparison.Ordinal) || shown.Contains("Nowhere", StringComparison.Ordinal), "a slot value was printed");
        Assert.Equal("[system:{system}, hit by {char}]", shown);
    }

    [Fact]
    public void ThePinnedFiles_AreTheOnesReviewed()
    {
        var problems = LogFixtures.PinProblems(LogFixtures.Folder);
        Assert.True(problems.Count == 0, string.Join("; ", problems));
    }

    [Fact]
    public void APoolOrShapesFileThatChanged_BreaksItsPin_AndTheCopyIsRead_WhateverItsLineEnds()
    {
        using var copy = new TempDir();
        CopyFixtures(copy);
        Assert.Empty(LogFixtures.PinProblems(copy.Path));

        // Line ends and a BOM make no difference to the pin: a checkout with core.autocrlf, or an editor that adds a BOM.
        var crlf = LogFixtures.ReadText(copy.Path, "shapes.en.json").Replace("\n", "\r\n");
        File.WriteAllText(copy.File("shapes.en.json"), crlf, new System.Text.UTF8Encoding(true));
        Assert.Empty(LogFixtures.PinProblems(copy.Path));
        File.WriteAllText(copy.File("shapes.en.json"), crlf.Replace("\r\n", "\n"), new System.Text.UTF8Encoding(false));

        // An unchecked list gains a name; a vocabulary word is swapped; a shape's fixed text gains a name.
        Assert.True(Damage(copy, "pool.json", "\"Thera\"]", "\"Thera\", \"Somebody Else\"]"));
        Assert.True(Damage(copy, "shapes.en.json", "\"Hits\"", "\"Somebody Else\""));
        var problems = LogFixtures.PinProblems(copy.Path);
        Assert.Equal(2, problems.Count);
        Assert.DoesNotContain("Somebody", string.Join("\n", problems), StringComparison.Ordinal);

        using var shapeCopy = new TempDir();
        CopyFixtures(shapeCopy);
        Assert.True(Damage(shapeCopy, "shapes.en.json", "Following {char} in warp", "Following {char} in warp, Somebody Else"));
        Assert.Single(LogFixtures.PinProblems(shapeCopy.Path));
    }

    private static string Refusal(Action act) => Assert.Throws<InvalidOperationException>(act).Message;

    [Fact]
    public void TheRealFixturesFolder_PassesItsPins_AndLoads()
    {
        LogFixtures.RequirePinned(LogFixtures.Folder);
        Assert.NotEmpty(LogFixtures.Shapes);
        Assert.Equal(11, LogFixtures.Pins.Count);
    }

    /// <summary>The loader without the pin check is for a damaged copy in a temp folder. Given the real folder it
    /// throws, however the folder is spelled, so no test can read the real fixtures past their pins by passing false.</summary>
    [Fact]
    public void TheRealFixturesFolder_IsNeverLoadedWithoutItsPins()
    {
        var real = LogFixtures.Folder;
        foreach (var spelled in new[]
                 {
                     real, real + Path.DirectorySeparatorChar, real.ToUpperInvariant(), real.ToLowerInvariant(),
                     Path.Combine(real, "..", Path.GetFileName(real)), real.Replace('\\', '/'),
                 })
        {
            var message = Refusal(() => LogFixtures.Load(spelled, requirePins: false));
            Assert.StartsWith("The real fixtures folder is only ever read with its pins checked.", message);
        }

        using var copy = new TempDir();
        CopyFixtures(copy);
        Assert.NotEmpty(LogFixtures.Load(copy.Path, requirePins: false).Shapes);      // a copy elsewhere is what it is for
    }

    /// <summary>The loader every test reads the fixtures through asks for the pins. It reads the real folder, which
    /// can't be loaded any other way (the test above), so the default can't be turned off without every fixture test
    /// failing; the line itself is pinned too.</summary>
    [Fact]
    public void TheDefaultLoader_RequiresThePins()
    {
        Assert.NotEmpty(LogFixtures.English);
        var code = File.ReadAllText(RepoPaths.File("tests", "EveMultiPreview.Tests", "LogFixtures.cs"));
        Assert.Contains("Lazy<Loaded> Default = new(() => Load(Folder, requirePins: true));", code);
        Assert.Single(Regex.Matches(code, @"\bLoad\(Folder,"));                         // and nothing else loads the real folder
    }

    /// <summary>A damaged copy of each kind of file (hand-written pool, shapes, the English lines, a pattern file) is
    /// refused before anything is parsed: the planted text also breaks the JSON, so a parser that ran first would throw its
    /// own, and quoting, exception. The refusal is the fixed message with the file name and the computed hash.</summary>
    [Theory]
    [InlineData("pool.json")]
    [InlineData("shapes.en.json")]
    [InlineData("en.json")]
    [InlineData("patterns.ru.json")]
    public void ADamagedCopyOfAnyKindOfFile_IsRefusedBeforeAnythingIsParsed_WithoutItsContent(string file)
    {
        using var copy = new TempDir();
        CopyFixtures(copy);
        LogFixtures.RequirePinned(copy.Path);
        Assert.True(Damage(copy, file, "{", "Somebody Else {"), "the test's damage did not apply");

        var message = Refusal(() => LogFixtures.RequirePinned(copy.Path));
        Assert.StartsWith("The log fixtures are not the reviewed ones. ", message);
        Assert.Contains(file + " changed (SHA-256 of its text is now ", message);
        Assert.Matches("now [0-9a-f]{64}\\)", message);
        Assert.DoesNotContain("Somebody", message, StringComparison.Ordinal);
        Assert.Equal(message, Refusal(() => LogFixtures.Load(copy.Path, requirePins: true)));      // the loader the tests use asks first
        Assert.ThrowsAny<System.Text.Json.JsonException>(() => LogFixtures.Load(copy.Path, requirePins: false));   // without the pins the parser is what answers
    }

    /// <summary>The four members that no rule looked at: en.json's root language, a pattern entry's log, a sender on a
    /// game line, a "today" without a gap. Any change to a generated file is a change to its pin.</summary>
    [Theory]
    [InlineData("en.json", "\"language\": \"en\"", "\"language\": \"Somebody Else\"")]
    [InlineData("patterns.de.json", "\"log\": \"game\"", "\"log\": \"game Somebody Else\"")]
    [InlineData("patterns.de.json", "\"log\": \"game\",", "\"log\": \"game\", \"sender\": \"Somebody Else\",")]
    [InlineData("patterns.de.json", "\"expect\":", "\"today\": [\"Somebody Else\"], \"expect\":")]
    public void AValueNoRuleLooksAt_StillBreaksThePin(string file, string from, string to)
    {
        using var copy = new TempDir();
        CopyFixtures(copy);
        Assert.True(Damage(copy, file, from, to), "the test's damage did not apply");
        Assert.Empty(LogFixtures.StructureProblems(copy.Path));          // the member rules alone let it through
        var message = Refusal(() => LogFixtures.RequirePinned(copy.Path));
        Assert.Contains(file + " changed", message);
        Assert.DoesNotContain("Somebody", message, StringComparison.Ordinal);
        Assert.Single(LogFixtures.PinProblems(copy.Path));
    }

    [Theory]
    [InlineData("notes.txt")]
    [InlineData("patterns.it.json")]
    public void AStrayFile_IsRefusedByThePins_AndOnlyCounted(string name)
    {
        using var copy = new TempDir();
        CopyFixtures(copy);
        File.WriteAllText(copy.File(name), "Somebody Else");
        var message = Refusal(() => LogFixtures.RequirePinned(copy.Path));
        Assert.Equal("The log fixtures are not the reviewed ones. 1 unexpected file(s) or folder(s) in the fixtures folder.", message);
        Assert.Equal(message, Refusal(() => LogFixtures.Load(copy.Path, requirePins: true)));
    }

    /// <summary>The fixtures folder holds the known files and nothing else, and every member of every file is one the
    /// tests read: a pasted line can't ride along in an extra member, a stray file or a vocabulary list.</summary>
    [Fact]
    public void TheFixturesFolder_HoldsOnlyWhatTheTestsRead()
    {
        LogFixtures.RequirePinned(LogFixtures.Folder);                 // first: the two checks below parse the real files
        var problems = LogFixtures.StructureProblems(LogFixtures.Folder);
        Assert.True(problems.Count == 0, string.Join("; ", problems));
        Assert.Empty(LogFixtures.PoolProblems(LogFixtures.Folder));
    }

    [Theory]
    [InlineData("en.json", "\"origin\":", "\"raw\": \"Somebody Else\", \"origin\":")]       // an entry with a member nobody reads
    [InlineData("en.json", "\"lines\":", "\"samples\": [\"Somebody Else\"], \"lines\":")]   // a root member
    [InlineData("patterns.de.json", "\"key\":", "\"raw\": \"Somebody Else\", \"key\":")]
    [InlineData("shapes.en.json", "\"source\":", "\"raw\": \"Somebody Else\", \"source\":")]
    [InlineData("pool.json", "\"listener\":", "\"samples\": [\"Somebody Else\"], \"listener\":")]
    [InlineData("shapes.en.json", "\"tackle\":", "\"char\":")]                              // a vocabulary list that shadows a pool list
    [InlineData("shapes.en.json", "\"tackle\":", "\"other\":")]                             // a vocabulary list nobody knows
    [InlineData("en.json", "\"language\":", "\"lang\":")]                                      // a root member REPLACED, same count
    [InlineData("pool.json", "\"comment\":", "\"remark\":")]
    public void AFixtureFileWithAnExtraMember_IsRefused_WithoutPrintingIt(string file, string from, string to)
    {
        using var copy = new TempDir();
        CopyFixtures(copy);
        Assert.Empty(LogFixtures.StructureProblems(copy.Path));
        Assert.True(Damage(copy, file, from, to), "the test's damage did not apply");
        var problems = LogFixtures.StructureProblems(copy.Path);
        Assert.NotEmpty(problems);
        Assert.DoesNotContain("Somebody", string.Join("\n", problems), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("notes.txt")]
    [InlineData("en.json.bak")]
    [InlineData("patterns.it.json")]
    [InlineData("raw.log")]
    public void AStrayFileInTheFixturesFolder_IsRefused_AndOnlyCounted(string name)
    {
        using var copy = new TempDir();
        CopyFixtures(copy);
        File.WriteAllText(copy.File(name), "Somebody Else");
        var problems = LogFixtures.StructureProblems(copy.Path);
        Assert.Single(problems);
        Assert.Equal("1 unexpected file(s) or folder(s) in the fixtures folder", problems[0]);
    }

    /// <summary>A number slot holds at most 7 plain digits (an id is 10), no Unicode digits, and money and distances in bounded groups.</summary>
    [Fact]
    public void ANumberSlot_IsPlainAndShort()
    {
        Assert.NotNull(LogFixtures.Slots("hit {n}", "hit 1234567"));
        Assert.Null(LogFixtures.Slots("hit {n}", "hit 12345678"));
        Assert.Null(LogFixtures.Slots("hit {n}", "hit 9900000001"));
        Assert.Null(LogFixtures.Slots("hit {n}", "hit ١٢٣"));          // Arabic-Indic digits
        Assert.NotNull(LogFixtures.Slots("paid {isk}", "paid 123,456,789"));
        Assert.Null(LogFixtures.Slots("paid {isk}", "paid 1,234,567,890,123"));
        Assert.NotNull(LogFixtures.Slots("at {dist}", "at 1.234"));
        Assert.Null(LogFixtures.Slots("at {dist}", "at 12345678901234567890"));
    }

    /// <summary>The guard itself, shown refusing: one name from outside the pool, a word too many or a missing
    /// piece of the template, and the line is not a fixture line.</summary>
    [Fact]
    public void ALineThatIsNotItsTemplateFilledFromThePool_IsRefused()
    {
        var shape = LogFixtures.Shapes.First(s => s.Id == "notify.follow");
        var (line, slots) = LogFixtures.Fill(shape.Template, 0);
        Assert.NotNull(LogFixtures.Slots(shape.Template, line));
        Assert.Null(LogFixtures.Slots(shape.Template, line.Replace(slots["char"], "Somebody Else")));
        Assert.Null(LogFixtures.Slots(shape.Template, line + " and more"));
        Assert.Null(LogFixtures.Slots(shape.Template, line.Replace("(notify)", "(combat)")));
        Assert.Null(LogFixtures.Slots(shape.Template, line.Replace(LogFixtures.Timestamp, "2025.12.31 23:59:59")));
    }

    [Fact]
    public void EveryShapeHasItsLines_AndEveryAlertARealOne()
    {
        var lines = LogFixtures.English.GroupBy(l => l.Shape).ToDictionary(g => g.Key, g => g.Count());
        var without = LogFixtures.Shapes.Where(s => !lines.ContainsKey(s.Id)).Select(s => s.Id).ToList();
        Assert.True(without.Count == 0, "Shapes with no line in en.json (tools/golden-logs/extract_en.py writes them): " + string.Join(", ", without));

        // Every alert the app can raise is raised by at least one shape whose wording came from a real log, with the
        // severity the settings window shows for it.
        var raisedByRealLines = LogFixtures.Shapes.Where(s => s.Source == "real").SelectMany(s => s.Expect)
            .Where(e => e.StartsWith("alert:", StringComparison.Ordinal)).ToHashSet();
        // "Crystal broken" (P49) fires for a mining module only. EVE writes the same sentence for a weapon's charge, which
        // is all the real logs hold (shape notify.weapon.crystal, expected silent); the mining shape is synthetic until a
        // real mining-laser crystal line is captured. An exemption must stay needed: it fails once a real shape raises it.
        var syntheticOnly = new[] { "alert:mine_crystal_broken:warning" };
        var missing = AlertEvents.All.Select(e => $"alert:{e.Key}:{e.Severity}")
            .Where(e => !raisedByRealLines.Contains(e) && !syntheticOnly.Contains(e)).ToList();
        Assert.True(missing.Count == 0, "Alerts with no real-log shape: " + string.Join(", ", missing));
        var noLongerNeeded = syntheticOnly.Where(raisedByRealLines.Contains).ToList();
        Assert.True(noLongerNeeded.Count == 0, "Alerts with a real-log shape now, drop them from syntheticOnly: " + string.Join(", ", noLongerNeeded));
        Assert.True(LogFixtures.Shapes.Any(s => s.Source == "synthetic" && s.Expect.Contains(syntheticOnly[0])), "the synthetic mining crystal shape is gone");
        var unknown = LogFixtures.Shapes.SelectMany(s => s.Expect.Concat(s.Pve ?? Array.Empty<string>()))
            .Where(e => e.StartsWith("alert:", StringComparison.Ordinal))
            .Where(e => !AlertEvents.All.Any(a => e == $"alert:{a.Key}:{a.Severity}")).Distinct().ToList();
        Assert.True(unknown.Count == 0, "Shapes expect alerts the app doesn't have: " + string.Join(", ", unknown));
    }

    [Fact]
    public void TheOpenGaps_AreTheKnownOnes()
    {
        var inFixtures = LogFixtures.Shapes.Select(s => s.Gap)
            .Concat(LogFixtures.Patterns.SelectMany(f => f.Lines).Select(l => l.Gap))
            .Where(g => g != null).Distinct().OrderBy(g => g, StringComparer.Ordinal).ToArray();
        Assert.True(OpenGaps.SequenceEqual(inFixtures), $"the fixtures hold {inFixtures.Length} open gap label(s) and the known ones are {OpenGaps.Length}");
        Assert.All(LogFixtures.Shapes.Where(s => s.Gap == null), s => Assert.True(s.Today == null && s.TodayPve == null, s.Id + " has 'today' without a 'gap'"));
    }

    /// <summary>Local only, and cheap: the characters whose game logs are on this PC (the newest 200 logs' headers) are
    /// named nowhere in the fixtures or the tools. On a PC without EVE logs, and on CI, there is nothing to compare
    /// with and the test passes. A failure names the file and line, never the character.</summary>
    [Trait("Category", "LocalOnly")] // reads tools/golden-logs and this PC's EVE logs, local only
    [Fact]
    public void NoFixture_NamesACharacterOfThisPc()
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "EVE", "logs", "Gamelogs");
        // Nothing under the logs folder may reach a message or an exception xUnit prints: a path there holds the Windows
        // user name and a character id. Both helpers swallow what the file system throws, and say nothing about it.
        var names = ListenerNames(NewestLogs(folder), OpenLog);
        names.Remove("");
        if (names.Count == 0) return;
        var whole = names.Select(n => new Regex(@"(?<![\p{L}\p{N}])" + Regex.Escape(n) + @"(?![\p{L}\p{N}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)).ToList();
        var found = new List<string>();
        foreach (var path in Directory.GetFiles(LogFixtures.Folder).Concat(Directory.GetFiles(RepoPaths.File("tools", "golden-logs"))))
        {
            var text = File.ReadAllLines(path);
            for (int i = 0; i < text.Length; i++)
                if (whole.Any(name => name.IsMatch(text[i]))) found.Add($"{Path.GetFileName(path)} line {i + 1}");
        }
        Assert.True(found.Count == 0, "A character whose log is on this PC is named in: " + string.Join(", ", found));
    }

    /// <summary>The newest 200 game logs of a folder, or none when the folder can't be listed (missing, no access, a file
    /// being deleted). Never throws and never reports why.</summary>
    private static List<FileInfo> NewestLogs(string folder)
    {
        try
        {
            if (!Directory.Exists(folder)) return new List<FileInfo>();
            return new DirectoryInfo(folder).EnumerateFiles("*.txt").OrderByDescending(f => f.LastWriteTimeUtc).Take(200).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return new List<FileInfo>(); }
    }

    private static TextReader OpenLog(FileInfo file) =>
        new StreamReader(new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));

    /// <summary>The "Listener:" names in the first lines of the given logs. A log that can't be opened or read is skipped,
    /// without a word: the exception's text holds its path.</summary>
    private static HashSet<string> ListenerNames(IEnumerable<FileInfo> files, Func<FileInfo, TextReader> open)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            try
            {
                using var reader = open(file);
                for (int i = 0; i < 6 && reader.ReadLine() is { } line; i++)
                    if (line.Trim().StartsWith("Listener:", StringComparison.Ordinal)) names.Add(line.Trim()["Listener:".Length..].Trim());
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        }
        return names;
    }

    [Fact]
    public void TheLocalCheck_SkipsALogItCannotOpen_WithoutAWord()
    {
        using var dir = new TempDir();
        var files = new[] { "a.txt", "b.txt", "c.txt", "d.txt" }.Select(n => { File.WriteAllText(dir.File(n), ""); return new FileInfo(dir.File(n)); }).ToList();
        var names = ListenerNames(files, file => file.Name switch
        {
            "a.txt" => throw new UnauthorizedAccessException("Access to the path 'C:\\Users\\Somebody\\a.txt' is denied."),
            "b.txt" => throw new IOException("The process cannot access the file 'C:\\Users\\Somebody\\b.txt'"),
            "c.txt" => new StringReader("Gamelog\nListener: Somebody Else\n"),
            _ => new StringReader("nothing here"),
        });
        Assert.Single(names);
        Assert.Contains("somebody else", names);
        Assert.Empty(NewestLogs(dir.File("no such folder")));
    }

    // ── Lines that depend on what came before them ──

    /// <summary>#98: once the Local chat log has named a system for a character, a jump in the game log (written when
    /// the jump starts) waits for Local to confirm the arrival, and the system changes once.</summary>
    [Fact]
    public void AJumpInTheGameLog_WaitsForLocal_OnceLocalHasNamedASystem()
    {
        using var golden = new GoldenLog();
        Assert.Equal(new[] { $"system:{Systems[0]}", "alert:system_change:info" },
            golden.Chat(Stamp + "EVE System > Channel changed to Local : " + Systems[0]));
        Assert.Empty(golden.Game(Stamp + $"(None) Jumping from {Systems[0]} to {Systems[1]}"));           // still in the tunnel
        Assert.Equal(new[] { $"system:{Systems[1]}", "alert:system_change:info" },
            golden.Chat(Stamp + "EVE System > Channel changed to Local : " + Systems[1]));                 // arrived: once
        Assert.Empty(golden.Chat(Stamp + "EVE System > Channel changed to Local : " + Systems[1]));       // the same system again
    }

    /// <summary>A character without a working chat log keeps the jump line's system at once, as before #98.</summary>
    [Fact]
    public void WithoutLocal_TheJumpLineSetsTheSystemAtOnce()
    {
        using var golden = new GoldenLog();
        Assert.Equal(new[] { $"system:{Systems[1]}", "alert:system_change:info" },
            golden.Game(Stamp + $"(None) Jumping from {Systems[0]} to {Systems[1]}"));
        Assert.Equal(Systems[1], golden.Monitor.GetCharacterSystem(GoldenLog.Listener));
    }

    /// <summary>EVE starts every message line of a chat log with U+FEFF. The reader drops it from the first line of a
    /// read only, so a Local change written right behind another line used to be missed.</summary>
    [Fact]
    public void ALocalChange_BehindAnotherLineInTheSameRead_IsSeen()
    {
        using var golden = new GoldenLog();
        // A player's fake line comes later in the same read, so it carries U+FEFF too: it changes nothing.
        var raised = golden.Chat(Stamp + $"{LogFixtures.Pool["char"][0]} > o7",
                                 Stamp + "EVE System > Channel changed to Local : " + Systems[2],
                                 Stamp + $"{LogFixtures.Pool["char"][1]} > Channel changed to Local : " + Systems[3]);
        Assert.Equal(new[] { $"system:{Systems[2]}", "alert:system_change:info" }, raised);
    }

    /// <summary>No speaker is no EVE: the line changes nothing. Two U+FEFF in front are read like one (the speaker
    /// pattern takes any number of them), so EVE's own line is still understood.</summary>
    [Fact]
    public void ALocalChange_WithoutASpeaker_ChangesNothing_AndTwoFeffAreReadLikeOne()
    {
        using var golden = new GoldenLog();
        Assert.Empty(golden.Chat(Stamp + " > Channel changed to Local : " + Systems[0]));
        // One read, two lines: the reader drops a leading U+FEFF of the FIRST line as a byte order mark, so only a
        // second line really carries two (the harness adds one, the line adds the other).
        Assert.Equal(new[] { $"system:{Systems[1]}", "alert:system_change:info" },
            golden.Chat(Stamp + $"{LogFixtures.Pool["char"][0]} > o7",
                        "\uFEFF" + Stamp + "EVE System > Channel changed to Local : " + Systems[1]));
    }

    /// <summary>At startup the system comes from the Local chat log (its last change by EVE itself), also for a
    /// character that logged in and hasn't jumped since, whose game log has no line to take it from.</summary>
    [Fact]
    public void AtStartup_TheSystemComesFromTheLocalLog()
    {
        using var golden = new GoldenLog(chatBefore: new[]
        {
            Stamp + "EVE System > Channel changed to Local : " + Systems[0],
            Stamp + "EVE System > Channel changed to Local : " + Systems[1],
            Stamp + $"{LogFixtures.Pool["char"][1]} > Channel changed to Local : " + Systems[3],     // LAST: a player typing it changes nothing
        });
        Assert.Equal(new[] { $"system:{Systems[1]}" }, golden.AtStart);       // told once, and without an alert
        Assert.Equal(Systems[1], golden.Monitor.GetCharacterSystem(GoldenLog.Listener));
    }

    /// <summary>A pilot whose name begins with "You" is not "you". A tackle on that pilot is someone else's, and a
    /// tackle by that pilot on this client is ours, in PvE mode too. The names here are invented.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APilotWhoseNameBeginsWithYou_IsNotYou(bool pveMode)
    {
        const string start = "(combat) <color=0xffffffff><b>Warp scramble attempt</b> <color=0x77ffffff><font size=10>from</font> <color=0xffffffff><b>";
        const string to = "</b> <color=0x77ffffff><font size=10>to <b><color=0xffffffff></font>";
        static string Pilot(string name) =>
            $"<font size=12><color=0xFFFFFFFF><b>{name}</b> </color></font><font size=12>[{LogFixtures.Pool["corp"][0]}]</font> <font size=12><color=0xFFFFFFFF><b>{LogFixtures.Pool["ship"][1]}</b></color></font>";

        using var golden = new GoldenLog(pveMode);
        Assert.Empty(golden.Game(Stamp + start + Pilot(LogFixtures.Pool["char"][0]) + to + Pilot("You Golden")));
        Assert.Equal(new[] { "alert:warp_scramble:critical" }, golden.Game(Stamp + start + Pilot("You Golden") + to + "you!"));
    }

    private const string TackleStart = "(combat) <color=0xffffffff><b>Warp scramble attempt</b> <color=0x77ffffff><font size=10>from</font> <color=0xffffffff><b>";
    private const string TackleTo = "</b> <color=0x77ffffff><font size=10>to <b><color=0xffffffff></font>";

    private static string TacklePilot(string name) =>
        $"<font size=12><color=0xFFFFFFFF><b>{name}</b> </color></font><font size=12>[{LogFixtures.Pool["corp"][0]}]</font> <font size=12><color=0xFFFFFFFF><b>{LogFixtures.Pool["ship"][1]}</b></color></font>";

    /// <summary>Only a line whose RAW text ends in EVE's own plain "you!" (after trailing spaces and closing tags) is a
    /// tackle on the player. The names are invented.</summary>
    [Theory]
    [InlineData("target-ends-in-To-You", false)]
    [InlineData("target-ends-in-To-You", true)]
    [InlineData("cut-after-b-You", false)]
    [InlineData("cut-after-b-You", true)]
    [InlineData("cut-between-you-and-bang", false)]
    [InlineData("cut-between-you-and-bang", true)]
    [InlineData("you-bang-then-spaces", false)]
    [InlineData("you-bang-then-spaces", true)]
    [InlineData("you-bang-then-closing-tag", false)]
    [InlineData("you-bang-then-closing-tag", true)]
    [InlineData("ship-named-Nice-to-you-bang", false)]
    [InlineData("ship-named-Nice-to-you-bang", true)]
    public void ATackleCounts_OnlyWhenTheRawLineEndsInEvesOwnYou(string row, bool pveMode)
    {
        string other = TacklePilot(LogFixtures.Pool["char"][0]);
        bool alert = row.StartsWith("you-bang", StringComparison.Ordinal);
        string line = Stamp + TackleStart + other + TackleTo + row switch
        {
            "target-ends-in-To-You" => "<font size=12><color=0xFFFFFFFF><b>Golden Up To You</b></color></font>",
            "ship-named-Nice-to-you-bang" => $"<font size=12><color=0xFFFFFFFF><b>{LogFixtures.Pool["char"][1]}</b> </color></font><font size=12>[{LogFixtures.Pool["corp"][0]}]</font> <font size=12><color=0xFFFFFFFF><b>Nice to you!</b></color></font>",
            "cut-after-b-You" => "<font size=12><color=0xFFFFFFFF><b>You",
            "cut-between-you-and-bang" => "you",
            "you-bang-then-spaces" => "you!   ",
            _ => "you!</font>",
        };
        using var golden = new GoldenLog(pveMode);
        var raised = golden.Game(line);
        Assert.True(alert ? raised.SequenceEqual(new[] { "alert:warp_scramble:critical" }) : raised.Count == 0,
            $"row {row}{(pveMode ? " in PvE mode" : "")}: raised {Show(raised)}");
    }

    /// <summary>A pilot named only with digits turns a tackle line into something the damage pattern takes; the tackle
    /// is still seen.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATackle_ByAPilotNamedWithDigitsOnly_IsSeen(bool pveMode)
    {
        using var golden = new GoldenLog(pveMode);
        Assert.Equal(new[] { "alert:warp_scramble:critical" }, golden.Game(Stamp + TackleStart + TacklePilot("0451") + TackleTo + "you!"));
    }

    /// <summary>An NPC that scrambles the player raises Warp scrambled in normal mode and nothing in PvE mode, also
    /// when its name has a possessive (the tackle path asks IsNpc; only the bubble rule reads the possessive).</summary>
    [Theory]
    [InlineData(0, false, true)]
    [InlineData(0, true, false)]
    [InlineData(2, false, true)]       // the pool's NPC with a possessive in its name
    [InlineData(2, true, false)]
    public void AnNpcsScram_RaisesWarpScrambled_InNormalModeOnly(int npc, bool pveMode, bool alert)
    {
        using var golden = new GoldenLog(pveMode);
        var raised = golden.Game(Stamp + TackleStart + LogFixtures.Pool["npc"][npc] + TackleTo + "you!");
        Assert.Equal(alert ? new[] { "alert:warp_scramble:critical" } : Array.Empty<string>(), raised);
    }

    /// <summary>A name made only of digits, longer than an int, once made the parser throw: the reader then never moved
    /// past the line, so every poll re-read the batch and nothing behind it was ever seen. Names are invented.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATackleOnThePlayer_ByAPilotWithAHugeNumberAsName_IsSeen(bool pveMode)
    {
        using var golden = new GoldenLog(pveMode);
        Assert.Equal(new[] { "alert:warp_scramble:critical" }, golden.Game(Stamp + TackleStart + TacklePilot("99999999999") + TackleTo + "you!"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AThirdPartyTackle_ByAPilotWithAHugeNumberAsName_RaisesNothing_AndTheNextReadIsStillRead(bool pveMode)
    {
        using var golden = new GoldenLog(pveMode);
        var hit = LogFixtures.English.First(l => l.Shape == "combat.hit.in.player").Line;
        Assert.Empty(golden.Game(Stamp + TackleStart + TacklePilot("99999999999") + TackleTo + TacklePilot(LogFixtures.Pool["char"][0])));
        Assert.Equal(new[] { "damage_in:player" }, golden.Game(hit).Where(e => e.StartsWith("damage_in", StringComparison.Ordinal)).ToArray());
        Assert.Empty(golden.Game());                    // a poll with no new text raises nothing
    }

    /// <summary>A bounty line whose amount is only commas used to make double.Parse throw.</summary>
    [Fact]
    public void ABountyLineWithNoDigits_RaisesNothing_AndTheNextLineIsStillRead()
    {
        using var golden = new GoldenLog();
        var hit = LogFixtures.English.First(l => l.Shape == "combat.hit.in.player").Line;
        Assert.Equal(new[] { "damage_in:player" }, golden.Game(Stamp + "(bounty) ,,, ISK", hit).Where(e => e.StartsWith("damage_in", StringComparison.Ordinal)).ToArray());
        Assert.Empty(golden.Game());
    }

    // ── The line's own tag ──

    private const string BubbleStart = "(notify) You are within a warp disruption zone. Get 1,234 meters from ";

    /// <summary>Six ship names that hold a tag or a whole log line of EVE's, each alone and behind the "Pilot's" a
    /// player's ship is named with by default. In PvE mode the bubble rule decides by that possessive alone: a name
    /// without it counts as an NPC's and is silent. Every name is invented.</summary>
    public static TheoryData<string, bool, bool> ShipNamesThatHoldATag()
    {
        var rows = new TheoryData<string, bool, bool>();
        foreach (var name in new[]
                 {
                     "x (combat) x", "(mining) x", "(bounty) 999,999,999 ISK", "Undocking from A to Jita solar system.",
                     "(None) Jumping from A to Amarr", "(combat) x misses you",
                 })
        {
            rows.Add(name, false, true);
            rows.Add(name, true, false);
            rows.Add("Fixture Alpha's " + name, false, true);
            rows.Add("Fixture Alpha's " + name, true, true);
        }
        return rows;
    }

    /// <summary>Another player chooses a ship's name, and a ship's name stands in the bubble line of whoever flies into
    /// its bubble. Whatever the name holds, the line is a (notify) line: it raises Warp scrambled and nothing else. It
    /// once could lose that alert ("(combat)", "(mining)"), record a bounty, move the character to another system, or
    /// raise Under attack.</summary>
    [Theory]
    [MemberData(nameof(ShipNamesThatHoldATag))]
    public void AShipNamedLikeALogLine_InABubbleLine_RaisesOnlyWarpScrambled(string shipName, bool pveMode, bool alert)
    {
        using var golden = new GoldenLog(pveMode);
        var raised = golden.Game(Stamp + BubbleStart + shipName + " to warp.");
        var expected = alert ? new[] { "alert:warp_scramble:critical" } : Array.Empty<string>();
        Assert.True(expected.SequenceEqual(raised), $"expected {Show(expected)}, raised {Show(raised)}");
        Assert.Null(golden.Monitor.GetCharacterSystem(GoldenLog.Listener));
    }

    /// <summary>The same rule for the three other tags the monitor reads, (notify), (question) and (None): a tag's text
    /// inside a name is not the line's tag. A station or a container can be named by a player too. The jump and the
    /// undock line are (None) lines: a line with another tag never moves the character.</summary>
    [Theory]
    [InlineData("(None) Undocking from Golden Station (notify) You are within a warp disruption zone. Get to Jita solar system.", "system:Jita, alert:system_change:info")]
    [InlineData("(None) Undocking from Golden Station (notify) Your cloak deactivates to Jita solar system.", "system:Jita, alert:system_change:info")]
    [InlineData("(None) Undocking from Golden Station (question) x join their fleet to Jita solar system.", "system:Jita, alert:system_change:info")]
    [InlineData("(notify) Golden Container (None) x is inviting you to a conversation.", "")]
    [InlineData("(notify) Golden Container (question) x wants you to join their fleet", "")]
    [InlineData("(question) Golden Container (notify) Your cloak deactivates", "")]
    [InlineData("(hint) Golden Container (None) Jumping from A to Amarr", "")]
    [InlineData("(hint) Undocking from Golden Station to Jita solar system.", "")]
    public void ATagInsideAName_IsNotTheLinesTag(string line, string expected)
    {
        foreach (bool pveMode in new[] { false, true })
        {
            using var golden = new GoldenLog(pveMode);
            var raised = string.Join(", ", golden.Game(Stamp + line));
            Assert.True(expected == raised, $"{(pveMode ? "PvE mode: " : "")}expected [{expected}], raised [{raised}]");
        }
    }

    /// <summary>A line with no tag of its own right after a timestamp (the second line of a message that runs over
    /// several lines) is read as it always was: by the tag's text anywhere in it, and an undock without any tag.</summary>
    [Fact]
    public void ALineWithoutATagInItsPlace_IsReadAsBefore()
    {
        using var golden = new GoldenLog();
        Assert.Equal(new[] { "alert:warp_scramble:critical" }, golden.Game(BubbleStart + "Fixture Alpha's Sabre to warp."));
        Assert.Equal(new[] { "alert:attack:critical" }, golden.Game("  (combat) Guristas Despoiler misses you completely"));
        Assert.Equal(new[] { $"system:{Systems[1]}", "alert:system_change:info" }, golden.Game($"(None) Jumping from {Systems[0]} to {Systems[1]}"));
        Assert.Equal(new[] { $"system:{Systems[2]}", "alert:system_change:info" }, golden.Game($"Undocking from Golden Station to {Systems[2]} solar system."));
        Assert.Equal(new[] { "bounty" }, golden.Game("(bounty) 1,234 ISK added to next bounty payout"));
        Assert.Equal(new[] { "alert:attack:critical" }, golden.Game("] (notify) x (combat) Guristas Despoiler misses you completely"));   // "] (" without a timestamp in front is no tag
    }

    /// <summary>IDEAS P48: PvE mode drops a miss from a bare name (an NPC's), but a player's or a drone's miss carries
    /// a weapon after the dash or "belonging to" and still alerts. Normal mode alerts on all of them. The lines are
    /// EVE's wording with pool names.</summary>
    [Theory]
    [InlineData(false, "{npc} misses you completely", true)]
    [InlineData(true, "{npc} misses you completely", false)]
    [InlineData(true, "{npc} misses you completely - {weapon}", true)]
    [InlineData(true, "{drone} belonging to {char} misses you completely - {drone}", true)]
    [InlineData(true, "{drone} belonging to {char} misses you completely", true)]
    [InlineData(true, "{char} misses you completely - {weapon}", true)]
    [InlineData(true, "{npc} misses you completely - ", false)]
    [InlineData(true, "{npc} misses you completely -", false)]
    [InlineData(true, "{npc} misses you", false)]
    [InlineData(true, "Your {drone} misses {npc} completely - {drone}", false)]
    public void APlayersOrADronesMiss_AlertsInPveMode_ABareNpcMissDoesNot(bool pveMode, string template, bool alerts)
    {
        var line = Stamp + "(combat) " + template
            .Replace("{npc}", LogFixtures.Pool["npc"][0]).Replace("{weapon}", LogFixtures.Pool["weapon"][1])
            .Replace("{drone}", LogFixtures.Pool["drone"][0]).Replace("{char}", LogFixtures.Pool["char"][1]);
        using var golden = new GoldenLog(pveMode);
        var raised = golden.Game(line);
        Assert.True(alerts == raised.Contains("alert:attack:critical"),
            $"{(pveMode ? "PvE mode" : "Normal mode")}, {template}: raised {Show(raised)}");
    }

    /// <summary>IDEAS P48: the PVE-mode card and the combat help both say, in every language, that a player's or a
    /// drone's miss still raises an alert. Key words only: the sentences are the owner's.</summary>
    [Fact]
    public void ThePveCardAndTheCombatHelp_SayAPlayersOrADronesMissStillAlerts_InEveryLanguage()
    {
        var miss = new Dictionary<string, string>
        {
            ["en"] = "miss ", ["de"] = "Fehlschuss", ["es"] = "fallo", ["fr"] = "manqué", ["it"] = "mancato colpo",
            ["ja"] = "ミス", ["ko"] = "빗나가", ["ru"] = "Промах", ["zh"] = "未命中",
        };
        var drone = new Dictionary<string, string>
        {
            ["en"] = "drone", ["de"] = "Drohne", ["es"] = "dron", ["fr"] = "drone", ["it"] = "drone",
            ["ja"] = "ドローン", ["ko"] = "드론", ["ru"] = "дрона", ["zh"] = "无人机",
        };
        foreach (var (language, word) in miss)
        {
            var strings = language == "en" ? TestStrings.English() : TestStrings.Load(language);
            foreach (var key in new[] { "L.S.alerts.events.pve.Desc", "L.Help.alerts.events.combat.Body" })
            {
                Assert.True(strings[key].Contains(word, StringComparison.Ordinal), $"{language}: {key} does not mention the miss");
                Assert.True(strings[key].Contains(drone[language], StringComparison.Ordinal), $"{language}: {key} does not mention the drone");
            }
        }
    }

    /// <summary>The same when the game log is first read (the app starting beside a running client): without a Local
    /// chat log the system comes from the last jump or undock line of the game log, and only from a (None) line.</summary>
    [Fact]
    public void AtStartup_OnlyALineTaggedNone_GivesTheSystem()
    {
        using (var spoofed = new GoldenLog(gameBefore: new[]
               {
                   Stamp + BubbleStart + "Undocking from A to Jita solar system. to warp.",
                   Stamp + BubbleStart + "(None) Jumping from A to Amarr to warp.",
               }))
        {
            Assert.Empty(spoofed.AtStart);
            Assert.Null(spoofed.Monitor.GetCharacterSystem(GoldenLog.Listener));
        }

        using var real = new GoldenLog(gameBefore: new[]
        {
            Stamp + $"(None) Undocking from Golden Station to {Systems[0]} solar system.",
            Stamp + $"(None) Jumping from {Systems[0]} to {Systems[1]}",
            Stamp + BubbleStart + $"Undocking from A to {Systems[2]} solar system. to warp.",      // LAST: a ship's name changes nothing
        });
        Assert.Equal(new[] { $"system:{Systems[1]}" }, real.AtStart);
    }

    /// <summary>The speaker pattern of a chat line took time with the cube of a run of spaces: a line "[x]" and 2,000
    /// spaces without a "&gt;" held the one reading thread for about a second, 4,000 for about 16. Each size is read three
    /// times and the best counts, so a busy disk doesn't fail it; the small size comes first, so the old pattern fails
    /// in seconds instead of running for minutes.</summary>
    [Fact]
    public void AChatLineOfSpaces_WithoutASpeaker_IsReadQuickly()
    {
        using var golden = new GoldenLog();
        foreach (int spaces in new[] { 2_000, 20_000 })
        {
            double best = double.MaxValue;
            for (int run = 0; run < 3; run++)
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                Assert.Empty(golden.Chat("[x]" + new string(' ', spaces)));
                best = Math.Min(best, watch.Elapsed.TotalMilliseconds);
            }
            Assert.True(best < 200, $"a chat line of [x] and {spaces} spaces took {best:F0} ms to read");
        }
        // And the reader still understands what comes behind such a line.
        Assert.Equal(new[] { $"system:{Systems[0]}", "alert:system_change:info" },
            golden.Chat("[x]" + new string(' ', 20_000), Stamp + "EVE System > Channel changed to Local : " + Systems[0]));
    }

    /// <summary>What the speaker pattern reads: the text between the "]" that closes the timestamp and the first "&gt;",
    /// whatever white space is around it; with no text there, or no "&gt;", nobody spoke and the line changes nothing.</summary>
    [Theory]
    [InlineData("EVE System > Channel changed to Local : {0}", true)]
    [InlineData("   EVE System   > Channel changed to Local : {0}", true)]
    [InlineData("EVE System> Channel changed to Local : {0}", true)]
    [InlineData("EVE  System > Channel changed to Local : {0}", false)]
    [InlineData("EVE System x > Channel changed to Local : {0}", false)]
    [InlineData("> Channel changed to Local : {0}", false)]
    [InlineData("  > Channel changed to Local : {0}", false)]
    [InlineData("EVE System Channel changed to Local : {0}", false)]
    [InlineData("Fixture Alpha > EVE System > Channel changed to Local : {0}", false)]
    public void TheSpeakerOfAChatLine_IsTheTextBeforeTheFirstArrow(string message, bool moves)
    {
        using var golden = new GoldenLog();
        var raised = golden.Chat("[ " + LogFixtures.Timestamp + " ]" + (message.StartsWith('>') ? "" : " ") + string.Format(message, Systems[3]));
        Assert.Equal(moves ? new[] { $"system:{Systems[3]}", "alert:system_change:info" } : Array.Empty<string>(), raised);
    }

    private sealed class LineThrew : Exception { public LineThrew(string message) : base(message) { } }

    /// <summary>Layer (b): whatever throws on one line, the lines before and behind it are raised exactly once, a poll
    /// with no new text raises nothing, and what is recorded holds the exception's type and where it was thrown, but
    /// not its message (a message can quote another player's name), nothing of the line and not the log's name. A
    /// listener that throws stands in for a parser that does: events are raised on the reading thread, so both end in
    /// the same place. The record goes to a log of the test's own, so what other tests recorded makes no difference.</summary>
    [Fact]
    public void AThrowingLine_IsSkipped_ItsNeighboursAreRaisedOnce_AndTheRecordSaysWhereButNothingOfItsText()
    {
        using var home = new TempDir();
        var log = new ErrorLog(() => home.File("error_log.txt"));
        using var golden = new GoldenLog();
        golden.Monitor.Errors = log;
        golden.Monitor.DamageReceived += _ => throw new LineThrew("POISON-MESSAGE");
        var tackle = Stamp + TackleStart + TacklePilot(LogFixtures.Pool["char"][0]) + TackleTo + "you!";
        var hit = LogFixtures.English.First(l => l.Shape == "combat.hit.in.player").Line;

        Assert.Equal(new[] { "alert:warp_scramble:critical", "damage_in:player", "alert:warp_scramble:critical" }, golden.Game(tackle, hit, tackle));
        Assert.Empty(golden.Game());

        Assert.Equal(1, log.Count);                                               // the one line that threw, once
        var logged = File.ReadAllText(log.FilePath);
        Assert.Contains("LogMonitor:Line: InvalidOperationException: A log line made a parser or a listener throw: LineThrew", logged);
        var stack = logged[logged.IndexOf("Stack: ", StringComparison.Ordinal)..];
        Assert.Contains(nameof(AThrowingLine_IsSkipped_ItsNeighboursAreRaisedOnce_AndTheRecordSaysWhereButNothingOfItsText), stack);   // the listener that threw
        Assert.Contains("LogMonitorService.ParseCombatLine", stack);              // and the parser that raised the event
        Assert.DoesNotContain("POISON-MESSAGE", logged, StringComparison.Ordinal);
        Assert.DoesNotContain(LogFixtures.Pool["char"][0], logged, StringComparison.Ordinal);
        Assert.DoesNotContain("9900000001", logged, StringComparison.Ordinal);    // the log file's name
        Assert.DoesNotContain("Gamelogs", logged, StringComparison.Ordinal);      // or its folder
    }

    /// <summary>Plan 23 fix wave C (C-4): SystemMoved is raised just before SystemChanged, so a subscriber that throws must not
    /// skip SystemChanged or the system_change alert behind it. The throw is recorded (its type, never its message or a name), once
    /// per move, on the live path and on the start-up/folder-change flush.</summary>
    [Fact]
    public void AThrowingSystemMovedListener_NeverStopsSystemChanged_OrTheSystemChangeAlert()
    {
        using var home = new TempDir();
        var log = new ErrorLog(() => home.File("error_log.txt"));
        using var golden = new GoldenLog();
        golden.Monitor.Errors = log;
        golden.Monitor.SystemMoved += (_, _, _, _) => throw new LineThrew("POISON-MESSAGE");

        Assert.Equal(new[] { $"system:{Systems[0]}", "alert:system_change:info" },
            golden.Chat(Stamp + "EVE System > Channel changed to Local : " + Systems[0]));
        Assert.Equal(new[] { $"system:{Systems[1]}", "alert:system_change:info" },
            golden.Chat(Stamp + "EVE System > Channel changed to Local : " + Systems[1]));          // and the next move too
        Assert.Equal(2, log.Count);                                               // each throw recorded once
        var logged = File.ReadAllText(log.FilePath);
        Assert.Contains("LineThrew", logged);
        Assert.DoesNotContain("POISON-MESSAGE", logged, StringComparison.Ordinal);
        Assert.DoesNotContain(Systems[0], logged, StringComparison.Ordinal);

        using var other = new GoldenLog(chatBefore: Stamp + "EVE System > Channel changed to Local : " + Systems[2]);
        golden.Monitor.Reconfigure(other.ChatFolder, other.GameFolder, chatEnabled: true, gameEnabled: true);
        Assert.Contains(golden.Poll(), e => e.StartsWith("system:", StringComparison.Ordinal));   // the flush still raises SystemChanged
        Assert.Equal(3, log.Count);
    }

    /// <summary>A listener's Dispatcher.Invoke is cancelled when the app exits, and the exception lands in the reader
    /// like any other. While the monitor is stopping that is no error and nothing is recorded; the same exception
    /// while it runs is recorded.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AListenerCancelledWhileTheMonitorStops_IsNotRecorded(bool stopping)
    {
        using var home = new TempDir();
        var log = new ErrorLog(() => home.File("error_log.txt"));
        using var golden = new GoldenLog();
        golden.Monitor.Errors = log;
        golden.Monitor.DamageReceived += _ =>
        {
            if (stopping) golden.Monitor.Stop();
            throw new OperationCanceledException();
        };
        golden.Game(LogFixtures.English.First(l => l.Shape == "combat.hit.in.player").Line);

        Assert.Equal(stopping ? 0 : 1, log.Count);
        Assert.Equal(!stopping, File.Exists(log.FilePath));
    }

    /// <summary>The reader's live loop wraps exactly the call of ProcessLine in a try/catch (the one change the plan
    /// allows there), and the catch records nothing of the line.</summary>
    [Fact]
    public void TheReader_WrapsExactlyTheProcessLineCall()
    {
        var code = File.ReadAllText(RepoPaths.File("Services", "LogMonitorService.cs")).Replace("\r\n", "\n");
        int read = code.IndexOf("private void ReadNewLines()", StringComparison.Ordinal);
        int end = code.IndexOf("void RecordBadLine(", read, StringComparison.Ordinal);
        var reader = code[read..end];
        Assert.Single(Regex.Matches(reader, @"ProcessLine\(line, state\)"));
        Assert.Matches(@"try\s*\{\s*ProcessLine\(line, state\);\s*\}\s*catch \(Exception ex\)\s*\{\s*RecordBadLine\(path, ex\);\s*\}", reader);
    }

    /// <summary>One whole line of a log that raises a known event (P50): a combat hit for a game log; a Local change
    /// (starting with U+FEFF, as EVE writes it) for a chat log. <paramref name="n"/> picks a distinct system for chat.</summary>
    private static (string Line, string[] Raised) AlertingLine(bool chat, int n = 0) => chat
        ? ("﻿" + Stamp + "EVE System > Channel changed to Local : " + Systems[n],
           new[] { $"system:{Systems[n]}", "alert:system_change:info" })
        : (LogFixtures.English.First(l => l.Shape == "combat.hit.in.player").Line, new[] { "damage_in:player", "alert:attack:critical" });

    private static IReadOnlyList<string> Put(GoldenLog golden, bool chat, string text) =>
        chat ? golden.ChatRaw(text) : golden.GameRaw(text);

    /// <summary>P50: a line the game wrote without its line break yet is not read; it is read once, whole, when the
    /// break arrives. Guard: the old reader raised (or lost) the first half at once.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnUnterminatedLastLine_IsNotRaisedUntilItsLineBreakArrives(bool chat)
    {
        using var golden = new GoldenLog();
        var (line, expected) = AlertingLine(chat);
        int half = line.Length / 2;

        Assert.Empty(Put(golden, chat, line[..half]));
        Assert.Equal(expected, Put(golden, chat, line[half..] + "\r\n"));
    }

    /// <summary>P50: three pieces, a read between each: nothing until the break, then once.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALineWrittenInThreePieces_RaisesOnce(bool chat)
    {
        using var golden = new GoldenLog();
        var (line, expected) = AlertingLine(chat);
        int a = line.Length / 3, b = 2 * line.Length / 3;

        Assert.Empty(Put(golden, chat, line[..a]));
        Assert.Empty(Put(golden, chat, line[a..b]));
        Assert.Equal(expected, Put(golden, chat, line[b..] + "\r\n"));
        Assert.Empty(golden.Poll());                                   // nothing more, and nothing twice
    }

    /// <summary>P50: a UTF-16 write that ends in the middle of a character leaves an odd byte; the next read starts
    /// at that byte, not one after it. Guard: the old reader moved its position past a byte its decoder still held.</summary>
    [Fact]
    public void AnOddByteAtTheTail_OfAUtf16Log_DoesNotMisalignTheNextRead()
    {
        using var golden = new GoldenLog();
        var first = AlertingLine(chat: true, 0);
        var second = AlertingLine(chat: true, 1);
        var firstBytes = System.Text.Encoding.Unicode.GetBytes(first.Line + "\r\n");
        var secondBytes = System.Text.Encoding.Unicode.GetBytes(second.Line + "\r\n");

        Assert.Equal(first.Raised, golden.ChatBytes(firstBytes.Append(secondBytes[0]).ToArray()));    // the line, and half of U+FEFF
        Assert.Equal(second.Raised, golden.ChatBytes(secondBytes[1..]));
    }

    /// <summary>P50 follow-up: a chat log first met at an odd length (the game is in the middle of a character) used
    /// to keep that odd position, and every later read started a byte off: no line feed was ever found at an even
    /// offset, so the file stalled for good. Its first position is now rounded down to a whole character. Guard: the
    /// alert line is never raised with the old position.</summary>
    [Fact]
    public void AChatLog_FirstReadAtAnOddLength_IsStillReadWhenItsLineArrives()
    {
        using var dir = new TempDir();
        var chat = Directory.CreateDirectory(Path.Combine(dir.Path, "Chatlogs")).FullName;
        var game = Directory.CreateDirectory(Path.Combine(dir.Path, "Gamelogs")).FullName;
        var log = Path.Combine(chat, "Local_20260101_000000_9900000001.txt");
        var header =
            "\r\n\r\n\r\n\r\n" +
            "        ---------------------------------------------------------------\r\n\r\n" +
            "          Channel ID:      local\r\n" +
            "          Channel Name:    Local\r\n" +
            $"          Listener:        {GoldenLog.Listener}\r\n" +
            "          Session started: 2026.01.01 00:00:00\r\n" +
            "        ---------------------------------------------------------------\r\n\r\n";
        var (line, expected) = AlertingLine(chat: true, 0);
        var lineBytes = System.Text.Encoding.Unicode.GetBytes(line + "\r\n");
        var first = System.Text.Encoding.Unicode.GetPreamble()
            .Concat(System.Text.Encoding.Unicode.GetBytes(header)).Append(lineBytes[0]).ToArray();   // ends inside U+FEFF
        Assert.Equal(1, first.Length % 2);
        File.WriteAllBytes(log, first);

        using var monitor = new LogMonitorService();
        var raised = new List<string>();
        monitor.SetCooldown(0);
        monitor.AlertTriggered += (_, type, severity) => raised.Add($"alert:{type}:{severity}");
        monitor.SystemChanged += (_, system) => raised.Add($"system:{system}");
        monitor.Reconfigure(chat, game, chatEnabled: true, gameEnabled: false);
        monitor.PollOnce();                                    // the first read, at an odd length
        raised.Clear();

        using (var fs = new FileStream(log, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
            fs.Write(lineBytes, 1, lineBytes.Length - 1);      // the rest of the character, and the whole line
        monitor.PollOnce();
        Assert.Equal(expected, raised);
        raised.Clear();
        monitor.PollOnce();
        Assert.Empty(raised);                                  // and once only
    }

    /// <summary>P50 follow-up: the reader cuts a UTF-16 tail only at a line feed (0A 00) at an EVEN offset. A tail
    /// fragment whose bytes hold 0A 00 across a character boundary (U+0A41 U+0100 is 41 0A 00 01) is no line feed.
    /// Guard: cut there, the position lands in the middle of a character and the line after it is garbled.</summary>
    [Fact]
    public void AUtf16Tail_WithAnOddOffsetLineFeedPair_IsNotCutThere()
    {
        using var golden = new GoldenLog();
        var (line, expected) = AlertingLine(chat: true, 0);

        Assert.Empty(golden.ChatRaw("ੁĀ"));                      // no line feed yet: nothing, and not cut
        Assert.Equal(expected, golden.ChatRaw("\r\n" + line + "\r\n"));      // the fragment's own break, then a whole line
    }

    /// <summary>P50: two whole lines and the start of a third in one write: the two now, the third when it is whole.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TwoLinesAndAHalf_RaiseTwoNow_AndTheHalfLater(bool chat)
    {
        using var golden = new GoldenLog();
        var l0 = AlertingLine(chat, 0);
        var l1 = AlertingLine(chat, 1);
        var l2 = AlertingLine(chat, 2);
        int half = l2.Line.Length / 2;

        Assert.Equal(l0.Raised.Concat(l1.Raised), Put(golden, chat, l0.Line + "\r\n" + l1.Line + "\r\n" + l2.Line[..half]));
        Assert.Equal(l2.Raised, Put(golden, chat, l2.Line[half..] + "\r\n"));
    }

    /// <summary>An alert the player switched off is not raised; the hit still counts for the stats.</summary>
    [Fact]
    public void AnAlertSwitchedOff_IsNotRaised()
    {
        using var golden = new GoldenLog();
        golden.Monitor.SetEnabledAlertTypes(new Dictionary<string, bool> { ["attack"] = false });
        var hit = LogFixtures.English.First(l => l.Shape == "combat.hit.in.player").Line;
        Assert.Equal(new[] { "damage_in:player" }, golden.Game(hit));
    }
}
