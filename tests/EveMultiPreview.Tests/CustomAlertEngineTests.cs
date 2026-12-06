using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #8: custom alert rules, without the log monitor: what a rule looks at, how a pattern is matched, and
/// that no pattern a player writes can hold the thread that reads the logs. Names are the invented ones of
/// Fixtures/logs/pool.json.</summary>
public class CustomAlertEngineTests : IDisposable
{
    private const string Stamp = "[ 2026.01.01 00:00:00 ] ";
    private readonly TempDir _t = new();
    public void Dispose()
    {
        CustomAlertTypes.Publish(Array.Empty<CustomAlertRule>());
        _t.Dispose();
    }

    private ErrorLog Errors() => new(() => _t.File("error_log.txt"));

    private static CustomAlertRule Rule(string pattern, bool regex = false, string? channel = null, string name = "A rule", string id = "ab12cd34") => new()
    {
        Id = id, Name = name, Enabled = true, Pattern = pattern, Kind = regex ? CustomRules.KindRegex : CustomRules.KindText,
        Source = channel == null ? CustomRules.SourceGame : CustomRules.SourceChat, Channel = channel ?? "",
    };

    private static List<string> Game(CustomAlertEngine engine, string line, string character = "Fixture Listener")
    {
        var raised = new List<string>();
        engine.MatchGame(line, character, (rule, text) => raised.Add($"{rule.Id}|{text}"));
        return raised;
    }

    private static List<string> Chat(CustomAlertEngine engine, string line, string channel = "Fleet", string listener = "Fixture Listener")
    {
        var raised = new List<string>();
        engine.MatchChat(line, channel, listener, (rule, text) => raised.Add($"{rule.Id}|{text}"));
        return raised;
    }

    // ── what a rule looks at ──

    [Fact]
    public void AGameLine_IsSeenWithoutItsTimestampAndMarkup()
    {
        const string hit = Stamp + "(combat) <color=0xffcc0000><b>123</b> <color=0x77ffffff><font size=10>from</font> <b><color=0xffffffff>Guristas Despoiler</b><font size=10><color=0x77ffffff> - Hits";
        Assert.Equal("(combat) 123 from Guristas Despoiler - Hits", CustomRuleText.Game(hit));
        Assert.Equal("(notify) Your cloak deactivates due to proximity to a nearby Stargate (Caldari System).",
            CustomRuleText.Game(Stamp + "(notify)   Your cloak   deactivates due to proximity to a nearby Stargate (Caldari System). "));
        Assert.Equal("(notify) 5 < 7 is text", CustomRuleText.Game(Stamp + "(notify) 5 < 7 is text"));   // no ">" behind it: not markup
    }

    /// <summary>A non-English client wraps each name in a tag that holds the English one. The log monitor puts the
    /// English name in its place in every line it reads, before anything looks at the line; the Test box does the
    /// same to what is pasted, so a rule written against the English name is tried against the English name.</summary>
    [Fact]
    public void ThePastedLine_GetsItsLocalizedNamesResolved_AsEveryLineTheMonitorReads()
    {
        const string jump = Stamp + "(None) Jumping from <localized hint=\"Jita\">Jita*</localized> to <localized hint=\"Perimeter\">Perimeter*</localized>";
        var test = CustomAlertEngine.Test(Rule("from Jita to Perimeter"), jump);
        Assert.Equal((CustomRuleTestOutcome.Matches, "(None) Jumping from Jita to Perimeter"), (test.Outcome, test.Seen));
        // A Chinese client: the tag holds the English name, the text behind it the Chinese one.
        var zh = CustomAlertEngine.Test(Rule("Jita"), Stamp + "(None) <localized hint=\"Jita\">吉他*</localized>");
        Assert.Equal((CustomRuleTestOutcome.Matches, "(None) Jita"), (zh.Outcome, zh.Seen));
    }

    [Fact]
    public void TheTestBox_TakesNoMoreThanItsLimit()
    {
        var huge = "(notify) cyno " + new string('x', 2_000_000) + " far behind";
        var test = CustomAlertEngine.Test(Rule("far behind"), huge);
        Assert.Equal(CustomRuleTestOutcome.NoMatch, test.Outcome);
        Assert.Equal(CustomRules.MaxText, test.Seen.Length);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("  Listener: Fixture Listener")]                            // a header line
    [InlineData("------------------------------------------------------------")]
    [InlineData("the second line of a long message")]
    [InlineData("[CORP] not a timestamp")]
    public void ALineThatIsNoLogEntry_IsNotSeenByTheReader(string line)
    {
        Assert.Null(CustomRuleText.Game(line));
        Assert.Null(CustomRuleText.Chat(line, out _));
    }

    [Fact]
    public void AGameLineOfNothingButMarkup_IsNotSeen() =>
        Assert.Null(CustomRuleText.Game(Stamp + "<b></b>  <color=0xffffffff> "));

    /// <summary>The Test box takes what a player pastes: a line from the log file, or the text the game shows, which
    /// has no timestamp.</summary>
    [Fact]
    public void PastedText_NeedsNoTimestamp()
    {
        Assert.Equal("Your cloak deactivates", CustomRuleText.Game("  Your <b>cloak</b> deactivates ", pasted: true));
        Assert.Equal("(notify) Your cloak deactivates", CustomRuleText.Game(Stamp + "(notify) Your cloak deactivates", pasted: true));
        Assert.Equal("[CORP] ping", CustomRuleText.Game("[CORP] ping", pasted: true));           // a bracket that is no timestamp stays
        Assert.Equal("Fixture Alpha > cyno up", CustomRuleText.Chat("Fixture Alpha > cyno up", out var speaker, pasted: true));
        Assert.Equal("Fixture Alpha", speaker);
        Assert.Null(CustomRuleText.Chat("no speaker here", out _, pasted: true));
    }

    [Fact]
    public void AChatLine_IsSeenAsSpeakerAndMessage()
    {
        // EVE starts every message line of a chat log with U+FEFF.
        string line = ((char)0xFEFF) + Stamp + "Fixture Alpha > cyno   up on the <b>gate</b> > now";
        Assert.Equal("Fixture Alpha > cyno up on the <b>gate</b> > now", CustomRuleText.Chat(line, out var speaker));
        Assert.Equal("Fixture Alpha", speaker);                              // everything before the FIRST ">": a name can't hold one
        Assert.Null(CustomRuleText.Chat(Stamp + "> no speaker", out _));
        Assert.Null(CustomRuleText.Chat(Stamp + "a line without the sign", out _));
    }

    [Fact]
    public void AVeryLongLine_IsCutBeforeARuleSeesIt()
    {
        var seen = CustomRuleText.Game(Stamp + "(notify) " + new string('x', 100_000));
        Assert.Equal(CustomRules.MaxText, seen!.Length);
        var chat = CustomRuleText.Chat(Stamp + "Fixture Alpha > " + new string('y', 100_000), out _);
        Assert.Equal(CustomRules.MaxText, chat!.Length);
        // The cut comes before the markup is taken out: 8,192 characters of the raw line, never more work than that.
        Assert.Null(CustomRuleText.Game(Stamp + new string(' ', CustomRules.MaxRawLine) + "(notify) far behind the cut"));
    }

    /// <summary>T5-m4: what a rule sees is never a character longer than 2,000, also when the cut falls on a space
    /// (a space and the letter behind it once made 2,001), and it never ends in a space.</summary>
    [Fact]
    public void WhatARuleSees_IsNeverLongerThan2000_AndNeverEndsInASpace()
    {
        string x = new string('x', CustomRules.MaxText - 1);
        Assert.Equal(x, CustomRuleText.Game(Stamp + x + " yz"));                       // the space and "y" would make 2,001
        Assert.Equal(x[1..] + " y", CustomRuleText.Game(Stamp + x[1..] + " yz"));      // exactly 2,000
        Assert.Equal(x[1..] + " y", CustomRuleText.Game(Stamp + x[1..] + "  \t yz", pasted: true));
        string speaker = "Fixture Alpha > ";
        string said = new string('y', CustomRules.MaxText - 1 - speaker.Length);
        Assert.Equal(speaker + said, CustomRuleText.Chat(Stamp + speaker + said + " zz", out _));
        Assert.Equal(CustomRules.MaxText - 1, CustomRuleText.Chat(Stamp + speaker + said + " zz", out _)!.Length);
    }

    /// <summary>T5-m5: EVE's markup is taken out of a game-log line; what a player typed is not. Only a run shaped like
    /// a tag goes: "&lt;", an optional "/", a letter, then anything but "&lt;" up to the next "&gt;".</summary>
    [Theory]
    [InlineData("(notify) 5 < 7 and 9 > 3 cyno", "(notify) 5 < 7 and 9 > 3 cyno")]
    [InlineData("a <b>bold</b> c", "a bold c")]
    [InlineData("<color=0xffcc0000>red</color> <font size=10>small</font>", "red small")]
    [InlineData("x <3 y > z", "x <3 y > z")]                                 // a digit opens no tag
    [InlineData("x < b> y", "x < b> y")]                                     // nor does a space
    [InlineData("x <> y </> z", "x <> y </> z")]
    [InlineData("1 <a <b> 2", "1 <a 2")]                                     // "<a " is never closed: it stays; "<b>" goes
    [InlineData("an unclosed <b at the end", "an unclosed <b at the end")]
    [InlineData("ends in <", "ends in <")]
    [InlineData("<localized hint=\"Jita\">", null)]                          // nothing but a tag: not a line a rule sees
    public void OnlyWhatIsShapedLikeATag_IsTakenOutOfAGameLine(string body, string? seen)
    {
        Assert.Equal(seen, CustomRuleText.Game(Stamp + body));
        Assert.Equal(seen, CustomRuleText.Game(body, pasted: true));         // the Test box and the reader: one function
    }

    // ── matching ──

    [Fact]
    public void PlainText_IsFoundAnywhere_WhateverItsCase_UnlessTheRuleSaysOtherwise()
    {
        var engine = CustomAlertEngine.Build(new[] { Rule("CYNO") }, Errors())!;
        Assert.Equal(new[] { "ab12cd34|(notify) A cyno was lit" }, Game(engine, Stamp + "(notify) A cyno was lit"));
        Assert.Empty(Game(engine, Stamp + "(notify) nothing of the kind"));

        var exact = Rule("CYNO");
        exact.CaseSensitive = true;
        engine = CustomAlertEngine.Build(new[] { exact }, Errors())!;
        Assert.Empty(Game(engine, Stamp + "(notify) A cyno was lit"));
        Assert.Single(Game(engine, Stamp + "(notify) A CYNO was lit"));

        // Plain text is plain: characters a regular expression would read are looked for as they are.
        engine = CustomAlertEngine.Build(new[] { Rule("(a+)+$ [x] .*") }, Errors())!;
        Assert.Single(Game(engine, Stamp + "(notify) say (a+)+$ [x] .* now"));
        Assert.Empty(Game(engine, Stamp + "(notify) aaaa"));
    }

    [Fact]
    public void ARegularExpression_Matches_WhateverItsCase_UnlessTheRuleSaysOtherwise()
    {
        var engine = CustomAlertEngine.Build(new[] { Rule(@"^\(notify\) .*cloak deactivates", regex: true) }, Errors())!;
        Assert.Single(Game(engine, Stamp + "(notify) Your CLOAK deactivates due to proximity"));
        Assert.Empty(Game(engine, Stamp + "(combat) Your cloak deactivates"));

        var exact = Rule("Cyno", regex: true);
        exact.CaseSensitive = true;
        engine = CustomAlertEngine.Build(new[] { exact }, Errors())!;
        Assert.Empty(Game(engine, Stamp + "(notify) a cyno"));
        Assert.Single(Game(engine, Stamp + "(notify) a Cyno"));
    }

    // ── no pattern holds the reader: the reviewers' patterns, for real (fix round B: T5-C1, T5-I1, T6-I1) ──

    /// <summary>What one line may cost the reading thread while a hostile rule is still on, measured as the CPU time
    /// the thread used (CpuTime). By the arithmetic it is the 50 ms all regular expressions get on a line and the one
    /// match that was running when they ran out, about 115 ms (the tests with a handed-in clock pin that to the
    /// tick). It only has to tell two time limits from fifty of them.</summary>
    private static readonly TimeSpan LineBound = TimeSpan.FromMilliseconds(250);

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentThread();

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetThreadTimes(IntPtr thread, out long created, out long exited, out long inTheKernel, out long inItsOwnCode);

    /// <summary>The CPU time the calling thread has used so far. What a line costs is measured by this, not by the
    /// wall clock: on a PC that is busy with other things a thread is kept waiting for longer than any bound, in the
    /// middle of a line, and that says nothing about the rules (N2: "line 26 took 307 ms" in a whole-suite run).
    /// Windows counts it in steps of about 16 ms, which is fine for a bound of hundreds.</summary>
    private static TimeSpan CpuTime()
    {
        Assert.True(GetThreadTimes(GetCurrentThread(), out _, out _, out long inTheKernel, out long inItsOwnCode), "the thread's CPU time can't be read");
        return TimeSpan.FromTicks(inTheKernel + inItsOwnCode);
    }

    private static readonly Lazy<string[]> PoolWords = new(() =>
        LogFixtures.Pool.OrderBy(p => p.Key, StringComparer.Ordinal).SelectMany(p => p.Value).SelectMany(v => v.Split(' ')).ToArray());

    /// <summary>Ordinary text of <paramref name="length"/> characters made of the invented names of
    /// Fixtures/logs/pool.json: the same text for the same turn, on every PC.</summary>
    private static string Words(int turn, int length)
    {
        var words = PoolWords.Value;
        var text = new StringBuilder(length + 32);
        for (uint i = (uint)turn * 7919u; text.Length < length; i += 31u) text.Append(words[i % words.Length]).Append(' ');
        return text.ToString(0, length);
    }

    /// <summary>Letters from a to f, the same for the same turn on every PC: text in which the three-way pattern
    /// below finds a start at every other place.</summary>
    private static string Letters(int turn, int length)
    {
        var random = new Random(turn);
        var text = new char[length];
        for (int i = 0; i < length; i++) text[i] = (char)('a' + random.Next(6));
        return new string(text);
    }

    private static string[] Ids(IEnumerable<string> raised) => raised.Select(r => r.Split('|')[0]).ToArray();

    /// <summary>The ids of the rules the engine has switched off for what they cost, in the order of their ids.</summary>
    private static string[] Off(CustomAlertEngine engine) =>
        engine.SwitchedOff.Keys.Select(type => type[CustomAlertTypes.Prefix.Length..]).OrderBy(id => id, StringComparer.Ordinal).ToArray();

    private string Log() => File.Exists(_t.File("error_log.txt")) ? File.ReadAllText(_t.File("error_log.txt")) : "";

    /// <summary>T5-C1, for real. A reviewer's 33-character pattern held gigabytes under RegexOptions.NonBacktracking
    /// and stalled single lines for half a second without ever being given up. An ordinary regular expression keeps
    /// nothing between lines.</summary>
    [Fact]
    public void AThreeWayPattern_KeepsMemoryFlat_AndNoLineWaits()
    {
        var engine = CustomAlertEngine.Build(new[] { Rule(@"(.*a.{12}b|.*c.{12}d|.*e.{12}f)x", regex: true) }, Errors())!;
        Game(engine, Stamp + Letters(0, 300));                               // the first match makes what every match needs
        long before = GC.GetTotalMemory(true);
        var slowest = TimeSpan.Zero;
        for (int i = 1; i <= 2000; i++)
        {
            string line = Stamp + Letters(i, 300);
            var cpu = CpuTime();
            engine.MatchGame(line, "Fixture Listener", (_, _) => { });
            var took = CpuTime() - cpu;
            if (took > slowest) slowest = took;
        }
        long kept = GC.GetTotalMemory(true) - before;
        GC.KeepAlive(engine);
        Assert.True(kept < 4 * 1024 * 1024, $"2,000 lines left {kept / 1024} KB behind");
        Assert.True(slowest < LineBound, $"one line took {slowest.TotalMilliseconds:0} ms of the thread's CPU time");
    }

    /// <summary>T5-C1, for real: a nested repeat on a line as long as a rule ever sees. Every match is given up after
    /// the time limit, and after three such lines the rule is off; the error log says so once, by the rule's id. On a
    /// PC that kept the reader waiting inside the first two matches the average can say so a line earlier (two matches
    /// of more than 100 ms each are more than a hundred lines may cost): either word is the rule switched off, and
    /// ANestedRepeat_IsOffAfterThreeLines_WhateverTheClockSays pins "three lines, by the time limit" without a clock.</summary>
    [Fact]
    public void ANestedRepeat_IsGivenUp_AndItsRuleIsOffAfterThreeLines()
    {
        var errors = Errors();
        var engine = CustomAlertEngine.Build(new[] { Rule(@"(a+)+$", regex: true, name: "Secret rule name"), Rule("aaa", id: "ef56ab78") }, errors)!;
        string line = Stamp + new string('a', CustomRules.MaxText - 1) + "!";

        for (int i = 1; i <= 3 && errors.Count == 0; i++)
        {
            var cpu = CpuTime();
            Assert.Equal(new[] { "ef56ab78" }, Ids(Game(engine, line)));     // the plain-text rule beside it always answers
            var took = CpuTime() - cpu;
            Assert.True(took < LineBound, $"line {i} took {took.TotalMilliseconds:0} ms of the thread's CPU time");
            if (i == 1) Assert.Equal(0, errors.Count);                       // one line is never a verdict
        }
        Assert.Equal(1, errors.Count);                                       // three lines at the most
        var after = CpuTime();
        for (int i = 0; i < 20; i++) Assert.Equal(new[] { "ef56ab78" }, Ids(Game(engine, line)));
        Assert.True(CpuTime() - after < TimeSpan.FromMilliseconds(500), "20 lines behind were as slow: the rule is not off");

        Assert.Equal(1, errors.Count);
        Assert.Matches(@"Custom alert rule custom:ab12cd34 was switched off \((timeout|average)\)", Log());
        Assert.DoesNotContain("Secret rule name", Log());
        Assert.DoesNotContain("(a+)+", Log());
        Assert.DoesNotContain("aaaa", Log());
    }

    /// <summary>T6-I1, for real. A reviewer's "reasonable-looking" rule: never slow enough on one line to be given up,
    /// and slow on every line, so the reader fell from about 13,000 lines a second to about 270. It is switched off
    /// within a few hundred lines of ordinary text.</summary>
    [Fact]
    public void ARuleThatIsSlowOnEveryLine_IsSwitchedOffWithinAFewHundredLines()
    {
        var errors = Errors();
        var engine = CustomAlertEngine.Build(new[] { Rule(@"(?<!no )(?:\w+\s?){1,6}cyno", regex: true, name: "Secret rule name") }, errors)!;
        int lines = 0;
        while (errors.Count == 0 && lines < 300) Game(engine, Stamp + "(notify) " + Words(lines++, 200));

        Assert.True(errors.Count == 1, $"still on after {lines} lines");
        Assert.Contains("Custom alert rule custom:ab12cd34", Log());
        Assert.DoesNotContain("Secret rule name", Log());
        Assert.DoesNotContain("cyno", Log());
        Assert.DoesNotContain("Fixture", Log());
    }

    /// <summary>T5-I1, for real: fifty rules that each need their whole time limit. No line ever runs more than two of
    /// them (the line's 50 ms, and the match that was running when they ran out), and after three lines for each all
    /// fifty are off: one line in the error log for each, by its id. That is 150 lines, give or take: a line less
    /// where .NET gives a match up a little early (it counts the 50 ms by a clock that ticks every 15 ms) and the line
    /// has time to start the next rule; a line or two more for the rule whose three lines lie across the end of a
    /// hundred, where its strikes are forgotten (N1).
    ///
    /// The engine's clock is the real one here, and the test only counts how often it is read: two reads are one
    /// match. On a PC that keeps the reader waiting inside a match, another bound than the time limit can be the one
    /// that speaks (two matches of more than 100 ms are more than a hundred lines may cost, and two long waits in one
    /// hundred lines are more than the left-out matches may): any of the three words is the rule switched off. The
    /// tests with a handed-in clock pin which bound speaks when.</summary>
    [Fact]
    public void FiftyRulesThatEachNeedTheWholeTimeLimit_NeverCostALineMoreThanTwoOfThem_AndAreAllOffWithin200Lines()
    {
        var errors = Errors();
        var rules = Enumerable.Range(0, 50).Select(i => Rule(@"(?=x)|(.*){34}y", regex: true, name: "Secret rule name", id: $"slow{i:0000}"))
            .ToList();                                                       // fifty: as many rules as there can be
        int reads = 0;
        long CountedClock()
        {
            reads++;
            return Stopwatch.GetTimestamp();
        }
        var engine = CustomAlertEngine.Build(rules, errors, CountedClock)!;
        const string line = Stamp + "(combat) 55 from Guristas Despoiler - Hits";

        int lines = 0;
        while (errors.Count < 50 && lines < 200)
        {
            lines++;
            int readsBefore = reads;
            var cpu = CpuTime();
            Assert.Empty(Game(engine, line));
            var took = CpuTime() - cpu;
            Assert.InRange((reads - readsBefore) / 2, 1, 2);                 // one of the fifty, or two: never more
            Assert.True(took < LineBound, $"line {lines} took {took.TotalMilliseconds:0} ms of the thread's CPU time");
        }

        Assert.Equal(50, errors.Count);
        Assert.InRange(lines, 25, 200);                                      // 25: two rules a line, each gone on its first, is the least any bound allows
        var log = Log();
        for (int i = 0; i < 50; i++) Assert.Single(Regex.Matches(log, $@"Custom alert rule custom:slow{i:0000} was switched off \((timeout|average|peaks)\)"));
        Assert.DoesNotContain("Secret rule name", log);
        Assert.DoesNotContain("{34}", log);
        Assert.DoesNotContain("Despoiler", log);
        int readsWhenAllWereOff = reads;
        for (int i = 0; i < 20; i++) Assert.Empty(Game(engine, line));
        Assert.Equal(readsWhenAllWereOff, reads);                            // a rule that is off is not asked again
    }

    /// <summary>T5-C1 by a clock the test hands in. The clock says the three-way pattern is cheap, so by the clock
    /// nothing switches its rule off and all 2,000 lines are really matched: memory stays flat because an ordinary
    /// regular expression keeps nothing, not because the rule went off.
    ///
    /// A match of this pattern really takes a millisecond or two, so on a PC that is busy with other things .NET can
    /// really give one up, whatever the handed-in clock says; three of those in a hundred lines switch the rule off
    /// by the time limit (N2). That is the PC, not the rule: the lines behind go to a new engine, so that every line
    /// is still matched, and the test says that no other bound ever spoke.</summary>
    [Fact]
    public void AThreeWayPattern_KeepsMemoryFlat_AlsoWhenNothingSwitchesItsRuleOff()
    {
        var clock = new FakeClock();
        clock.NextLine(Ms(0.01));
        var errors = Errors();
        var rule = Rule(@"(.*a.{12}b|.*c.{12}d|.*e.{12}f)x", regex: true);
        var engine = CustomAlertEngine.Build(new[] { rule }, errors, clock.Read)!;
        Game(engine, Stamp + Letters(0, 300));
        long before = GC.GetTotalMemory(true);
        var slowest = TimeSpan.Zero;
        int givenUpByTheTimeLimit = 0;
        for (int i = 1; i <= 2000; i++)
        {
            string line = Stamp + Letters(i, 300);
            var cpu = CpuTime();
            engine.MatchGame(line, "Fixture Listener", (_, _) => { });
            var took = CpuTime() - cpu;
            if (took > slowest) slowest = took;
            if (engine.SwitchedOff.Count == 0) continue;
            givenUpByTheTimeLimit++;
            engine = CustomAlertEngine.Build(new[] { rule }, errors, clock.Read)!;
        }
        long kept = GC.GetTotalMemory(true) - before;
        Assert.Equal(2 * 2001, clock.Reads);                                 // every one of the lines was matched
        Assert.Equal(givenUpByTheTimeLimit, errors.Count);
        Assert.DoesNotContain("(average)", Log());                           // by the clock, nothing ever switched the rule off
        Assert.DoesNotContain("(peaks)", Log());
        Assert.True(kept < 4 * 1024 * 1024, $"2,000 lines left {kept / 1024} KB behind");
        Assert.True(slowest < LineBound, $"one line took {slowest.TotalMilliseconds:0} ms of the thread's CPU time");
    }

    /// <summary>T5-C1: a nested repeat is given up by .NET itself, and that alone is a strike: the rule is off after
    /// three lines also when the clock says no match took any time at all.</summary>
    [Fact]
    public void ANestedRepeat_IsOffAfterThreeLines_WhateverTheClockSays()
    {
        var clock = new FakeClock();
        var errors = Errors();
        var engine = CustomAlertEngine.Build(new[] { Rule(@"(a+)+$", regex: true) }, errors, clock.Read)!;
        string line = Stamp + new string('a', CustomRules.MaxText - 1) + "!";
        for (int i = 1; i <= 3; i++)
        {
            Assert.Empty(engine.SwitchedOff);
            Assert.Empty(Timed(engine, clock, line, 0));
        }
        Assert.Equal(new[] { "ab12cd34" }, Off(engine));
        Assert.Equal(1, errors.Count);
        Assert.Contains("Custom alert rule custom:ab12cd34 was switched off (timeout)", Log());
    }

    /// <summary>T6-I1 by the clock: a rule at the 3.6 ms a line a reviewer measured for
    /// (?&lt;!no )(?:\w+\s?){1,6}cyno. 55 lines count 198 ms, and the 56th makes 201.6 ms: more than a hundred lines
    /// may cost, and the rule is off by its average. The pattern here is a plain word, because the count is to the
    /// line: a match that really takes long can really be given up by .NET, whatever the handed-in clock says.</summary>
    [Fact]
    public void ARuleThatIsSlowOnEveryLine_IsSwitchedOffByItsAverage_OnThe56thLine()
    {
        var clock = new FakeClock();
        var errors = Errors();
        var engine = CustomAlertEngine.Build(new[] { Rule("cyno", regex: true, name: "Secret rule name") }, errors, clock.Read)!;
        int lines = 0;
        while (engine.SwitchedOff.Count == 0 && lines < 300) Timed(engine, clock, Stamp + "(notify) " + Words(lines++, 40), Ms(3.6));

        Assert.Equal(56, lines);
        Assert.Equal(1, errors.Count);
        Assert.Contains("Custom alert rule custom:ab12cd34 was switched off (average)", Log());
        Assert.DoesNotContain("Secret rule name", Log());
        Assert.DoesNotContain("cyno", Log());
        Assert.DoesNotContain("Fixture", Log());
        Assert.Equal(2 * 56, clock.Reads);
        Timed(engine, clock, Stamp + "(notify) " + Words(0, 40), Ms(3.6));
        Assert.Equal(2 * 56, clock.Reads);                                   // off: not asked again
    }

    /// <summary>T5-I1 by the clock: fifty rules at the 41 ms each a reviewer measured for (?=x)|(.*){34}y. The pattern
    /// here is a plain word (a match that really takes long can really be given up by .NET, whatever the handed-in
    /// clock says), so no rule is ever given up and the first bound never speaks. The second lets two of them run on a
    /// line (82 ms), and the third switches those two off on their third line (three lines of 82 ms are 246 ms, more
    /// than the 200 ms a hundred lines may cost): 75 lines for all fifty.</summary>
    [Fact]
    public void FiftyRulesOf41MsEach_NeverCostALineMoreThanTwoOfThem_AndAreAllOffAfter75Lines()
    {
        var clock = new FakeClock();
        var errors = Errors();
        var rules = Enumerable.Range(0, 50).Select(i => Rule("cyno", regex: true, name: "Secret rule name", id: $"slow{i:0000}")).ToList();
        var engine = CustomAlertEngine.Build(rules, errors, clock.Read)!;
        const string line = Stamp + "ab";

        int lines = 0;
        long worst = 0;
        while (engine.SwitchedOff.Count < 50 && lines < 500)
        {
            lines++;
            long before = clock.Now;
            Timed(engine, clock, line, Ms(41));
            worst = Math.Max(worst, clock.Now - before);
            Assert.Equal(lines / 3 * 2, engine.SwitchedOff.Count);           // two more on every third line
        }

        Assert.Equal((50, 75), (engine.SwitchedOff.Count, lines));
        Assert.Equal(Ms(82), worst);                                         // two of them: the second began inside the line's 50 ms
        Assert.Equal(50, errors.Count);
        var log = Log();
        for (int i = 0; i < 50; i++) Assert.Single(Regex.Matches(log, $@"Custom alert rule custom:slow{i:0000} was switched off \(average\)"));
        Assert.DoesNotContain("(timeout)", log);
        Assert.DoesNotContain("Secret rule name", log);
        Assert.DoesNotContain("cyno", log);
    }

    private static List<CustomAlertRule> FiftyHealthyRules()
    {
        var words = PoolWords.Value.Where(w => w.Length > 3 && w.All(char.IsAsciiLetter)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var rules = new List<CustomAlertRule>();
        for (int i = 0; i < 15; i++) rules.Add(Rule(words[i], id: $"word{i:0000}"));                                                 // plain words
        for (int i = 0; i < 18; i++) rules.Add(Rule($@"\b({words[i]}|{words[i + 7]}|form up)\b", regex: true, id: $"either{i:00}")); // simple alternations
        for (int i = 0; i < 17; i++) rules.Add(Rule($@"[A-Z][a-z]+ {words[i + 3]}[a-z]*|\d+ from|\[[A-Z0-9.\- ]{{2,5}}\]", regex: true, id: $"class{i:000}"));
        return rules;
    }

    /// <summary>A line of the fixtures, or ordinary text made of the pool's names: the same for the same turn.</summary>
    private static string FixtureLine(int turn) => turn % 2 == 0
        ? LogFixtures.English[turn / 2 % LogFixtures.English.Count].Line
        : Stamp + "(notify) " + Words(turn, 80 + turn % 160);

    /// <summary>T6-I1: fifty healthy rules (plain words, simple alternations, a character class) over 20,000 lines
    /// are never switched off. By the real clock; and by a clock that says every match takes 10 microseconds and one
    /// of them 200 ms: that one is a strike for its rule and the slowest match of its hundred lines, which is left
    /// out, so it costs no rule anything.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FiftyHealthyRules_AreNeverSwitchedOff_AlsoWhenOneMatchTakes200Ms(bool byAHandedInClock)
    {
        var clock = new FakeClock();
        clock.NextLine(Ms(0.01));
        clock.Once(123_456, Ms(200));
        var errors = Errors();
        var rules = FiftyHealthyRules();
        Assert.Equal((50, 35), (rules.Count, rules.Count(r => r.IsRegex)));
        var engine = CustomAlertEngine.Build(rules, errors, byAHandedInClock ? clock.Read : null)!;
        Assert.Equal(50, engine.Count);

        var raised = new HashSet<string>();
        for (int i = 0; i < 20_000; i++) engine.MatchGame(FixtureLine(i), "Fixture Listener", (rule, _) => raised.Add(rule.Id[..4]));

        Assert.Empty(engine.SwitchedOff);
        Assert.Equal(0, errors.Count);
        Assert.Equal(new[] { "clas", "eith", "word" }, raised.OrderBy(r => r, StringComparer.Ordinal));   // every kind of rule matched something
        if (byAHandedInClock) Assert.True(clock.Reads / 2 > 123_456, "the slow match never came: the test proves nothing");
    }

    // ── an ordinary regular expression, with the time limit (T5-C1) ──

    [Theory]
    [InlineData(@"(a+)+$", false)]
    [InlineData(@"(a|aa)+$", true)]
    [InlineData(@"\b(ping|form up|cta)\b", false)]
    [InlineData(@"cyno(?= up)", true)]
    public void EveryRegularExpression_IsAnOrdinaryOne_WithTheTimeLimit(string pattern, bool caseSensitive)
    {
        var regex = CustomRulePatterns.Get(pattern, caseSensitive)!;
        Assert.Equal(RegexOptions.CultureInvariant | (caseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase), regex.Options);
        Assert.Equal(TimeSpan.FromMilliseconds(50), regex.MatchTimeout);
        Assert.Equal(TimeSpan.FromMilliseconds(50), CustomRules.MatchTimeout);
        Assert.True(CustomRuleMatcher.Create(Rule(pattern, regex: true))!.IsRegex);
        Assert.False(CustomRuleMatcher.Create(Rule(pattern))!.IsRegex);      // the same characters as plain text
    }

    /// <summary>The rules' code builds a regular expression in one place, and never with the engine that was bounded in
    /// neither time nor memory.</summary>
    [Fact]
    public void ARegularExpression_IsBuiltInOnePlace_AndNeverWithNonBacktracking()
    {
        var lines = File.ReadAllLines(RepoPaths.File("Services", "CustomAlertRules.cs"));
        var built = Assert.Single(lines, l => l.Contains("new Regex("));
        Assert.Contains("new Regex(pattern, RegexOptions.CultureInvariant | (caseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase), CustomRules.MatchTimeout)", built);
        Assert.All(lines.Where(l => l.Contains("NonBacktracking")), l => Assert.StartsWith("///", l.TrimStart()));   // only where it says why not
    }

    /// <summary>What an ordinary regular expression can do.</summary>
    [Theory]
    [InlineData(@"cyno(?= up)", "a cyno up", true)]                          // a lookahead
    [InlineData(@"(?<!no )cyno", "no cyno", false)]                          // a lookbehind
    [InlineData(@"(\w+) \1", "ping ping", true)]                             // a backreference
    [InlineData(@"(?>a+)b", "aaab", true)]                                   // an atomic group
    public void ALookaroundABackreferenceAndAnAtomicGroup_Match(string pattern, string text, bool matches)
    {
        var matcher = CustomRuleMatcher.Create(Rule(pattern, regex: true))!;
        Assert.Equal(matches, matcher.Matches(text, out bool timedOut));
        Assert.False(timedOut);
    }

    /// <summary>Review Focus: a slow pattern gets 50 ms a line; after three lines that ran out of time the rule is
    /// off, and the error log says so once: by the rule's id, never its name, its pattern or the line. (By the real
    /// clock: on a PC that kept the reader waiting inside the first two matches, the average can be the bound that
    /// says so, a line earlier.)</summary>
    [Fact]
    public void ASlowPattern_IsStoppedAfter50Ms_AndSwitchedOffAfterThreeLines()
    {
        var slow = Rule(@"(?<!x)^\(notify\) (a+)+$", regex: true, name: "Secret rule name");
        var errors = Errors();
        var engine = CustomAlertEngine.Build(new[] { slow, Rule("cyno", id: "ef56ab78") }, errors)!;
        string line = Stamp + "(notify) " + new string('a', 60) + "! cyno";

        var clock = Stopwatch.StartNew();
        for (int i = 0; i < 50; i++)
            Assert.Equal(new[] { "ef56ab78" }, Game(engine, line).Select(r => r.Split('|')[0]));   // the other rule goes on working
        clock.Stop();

        // Three lines of 50 ms, then nothing: 50 lines never cost 50 time limits. The upper bound is for a slow runner:
        // it fails a limit that is not applied or is far too long, and that the rule goes off is the log check below.
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), $"50 lines took {clock.Elapsed}");
        Assert.True(clock.Elapsed >= TimeSpan.FromMilliseconds(100), "the slow rule never ran out of time: the test proves nothing");
        Assert.Equal(1, errors.Count);
        var log = File.ReadAllText(_t.File("error_log.txt"));
        Assert.Matches(@"Custom alert rule custom:ab12cd34 was switched off \((timeout|average)\)", log);
        Assert.DoesNotContain("Secret rule name", log);
        Assert.DoesNotContain("(a+)+", log);
        Assert.DoesNotContain("aaaa", log);
    }

    /// <summary>A matcher only matches. A match that is given up says so and counts as none; what a rule may cost,
    /// and when it is switched off, is the engine's to count.</summary>
    [Fact]
    public void AMatchThatIsGivenUp_SaysSo_AndCountsAsNoMatch()
    {
        var matcher = CustomRuleMatcher.Create(Rule(@"(?<!x)^(a+)+$", regex: true))!;
        string text = new string('a', 60) + "!";
        for (int i = 0; i < 4; i++)
        {
            Assert.False(matcher.Matches(text, out bool timedOut));
            Assert.True(timedOut);
            Assert.False(matcher.Off);
        }
        Assert.True(matcher.Matches("aaa", out bool again));
        Assert.False(again);
    }

    // ── the three bounds, by a clock the test hands in (T5-I1, T6-I1) ──

    /// <summary>Stopwatch ticks, as the engine's clock counts them.</summary>
    private static long Ms(double ms) => (long)(ms * Stopwatch.Frequency / 1000);

    /// <summary>The clock a test hands to the engine in place of Stopwatch.GetTimestamp. The engine reads it directly
    /// before and directly after each match of a regular expression, so every second read ends a match, and the
    /// clock then moves on by what the test says that match took. No test waits, and none depends on the PC.</summary>
    private sealed class FakeClock
    {
        private long[] _costs = { 0 };
        private int _match;
        private int _onceAt = -1;
        private long _onceCost;

        public long Now { get; private set; }
        public int Reads { get; private set; }

        /// <summary>What the matches of the next line take, in the order they run; the last one repeats.</summary>
        public void NextLine(params long[] costs)
        {
            _costs = costs;
            _match = 0;
        }

        /// <summary>One match, counted from the first the engine ever makes, takes this long instead.</summary>
        public void Once(int match, long cost)
        {
            _onceAt = match;
            _onceCost = cost;
        }

        public long Read()
        {
            if (++Reads % 2 != 0) return Now;
            long cost = _costs[Math.Min(_match++, _costs.Length - 1)];
            return Now += Reads / 2 == _onceAt ? _onceCost : cost;
        }
    }

    /// <summary>One game-log line through the engine. Each regular expression that runs on it takes what
    /// <paramref name="costs"/> says, in the order they run.</summary>
    private static string[] Timed(CustomAlertEngine engine, FakeClock clock, string line, params long[] costs)
    {
        clock.NextLine(costs);
        return Ids(Game(engine, line));
    }

    /// <summary>One line through the engine as Timed does, and what it must raise: for the tests that run a line
    /// hundreds or thousands of times. A handed-in clock does not keep .NET from giving a match up for real: a PC
    /// that keeps this thread waiting for the time limit in the very middle of a match does it, also to a plain
    /// word, and that rule then raises nothing on that line (N2: seen once in 370,000 matches, with 8 processes
    /// spinning beside the tests on 4 CPUs). That is the PC, not the engine. So a line that really took 30 ms or
    /// more by the wall clock (no match is given up sooner) may raise less than is expected, and still nothing that
    /// is not; every other line raises exactly what is expected.</summary>
    private static void Raises(IReadOnlyCollection<string> expected, CustomAlertEngine engine, FakeClock clock, string line, params long[] costs)
    {
        long before = Stopwatch.GetTimestamp();
        var raised = Timed(engine, clock, line, costs);
        if (Stopwatch.GetElapsedTime(before) < TimeSpan.FromMilliseconds(30)) Assert.Equal(expected, raised);
        else Assert.Subset(expected.ToHashSet(), raised.ToHashSet());
    }

    private const string CynoUp = Stamp + "(notify) cyno up";

    /// <summary>The first bound, and T5-m8: a match that came back by itself after 50 ms counts like one that was
    /// given up. Two such lines cost a rule nothing; the third switches it off. Three: not two, and not four.</summary>
    [Fact]
    public void ARuleThatTakes50MsOnThreeLines_IsSwitchedOff_AlsoWhenNoMatchWasGivenUp()
    {
        var clock = new FakeClock();
        var errors = Errors();
        var engine = CustomAlertEngine.Build(new[] { Rule("cyno", regex: true, name: "Secret rule name"), Rule("cyno", id: "ef56ab78") }, errors, clock.Read)!;
        var both = new[] { "ab12cd34", "ef56ab78" };

        Assert.Equal(both, Timed(engine, clock, CynoUp, Ms(50)));            // one
        Assert.Equal(both, Timed(engine, clock, CynoUp, Ms(50)));            // two
        Assert.Empty(engine.SwitchedOff);
        Assert.Equal(0, errors.Count);
        Assert.Equal(both, Timed(engine, clock, CynoUp, Ms(50)));            // three: this line it still matched
        Assert.Equal(new[] { "ab12cd34" }, Off(engine));
        for (int i = 0; i < 10; i++) Assert.Equal(new[] { "ef56ab78" }, Timed(engine, clock, CynoUp, Ms(50)));   // the plain-text rule goes on
        Assert.Equal(6, clock.Reads);                                        // a rule that is off costs no clock

        Assert.Equal(1, errors.Count);                                       // said once
        Assert.Contains("Custom alert rule custom:ab12cd34 was switched off (timeout): it took 50 ms or more to match a line, 3 times in 100 lines.", Log());
        Assert.DoesNotContain("Secret rule name", Log());
        Assert.DoesNotContain("cyno", Log());
        Assert.Equal(3, CustomRules.TimeoutsBeforeOff);
    }

    /// <summary>N1: a strike is counted by the wall clock, and a reader that is kept off the CPU in the middle of a
    /// match earns one for a rule that did nothing wrong. So the strikes are forgotten whenever a hundred lines start
    /// anew: a rule goes off for three strikes in one hundred lines, never for three that a busy PC spread over a
    /// session. And one tick under 50 ms is no strike, however often.</summary>
    [Fact]
    public void AMatchJustUnder50Ms_IsNoStrike_AndStrikesAreForgottenWhenAHundredLinesStartAnew()
    {
        var clock = new FakeClock();
        var errors = Errors();
        var engine = CustomAlertEngine.Build(new[] { Rule("cyno", regex: true) }, errors, clock.Read)!;
        // A hundred lines; the lines named take what is said, the others 10 microseconds.
        void AHundredLines(long cost, params int[] slow)
        {
            for (int i = 1; i <= 100; i++) Timed(engine, clock, CynoUp, slow.Contains(i) ? cost : Ms(0.01));
        }

        for (int i = 0; i < 10; i++) AHundredLines(Ms(50) - 1, 1, 41, 81);   // one tick under 50 ms, three times in every hundred
        Assert.Empty(Off(engine));
        for (int i = 0; i < 10; i++) AHundredLines(Ms(50), 1, 51);           // two strikes in every hundred, for a thousand lines
        Assert.Empty(Off(engine));
        AHundredLines(Ms(50), 99, 100);                                      // the last two lines of a hundred ...
        Timed(engine, clock, CynoUp, Ms(50));
        Timed(engine, clock, CynoUp, Ms(50));                                // ... and the first two of the next: four in a row
        Assert.Empty(Off(engine));
        Assert.Equal(0, errors.Count);

        Assert.Equal(new[] { "ab12cd34" }, Timed(engine, clock, CynoUp, Ms(50)));   // the third in this hundred: this line it still matched
        Assert.Equal(new[] { "ab12cd34" }, Off(engine));
        Assert.Equal(1, errors.Count);
        Assert.Contains("(timeout)", Log());

        // Three in one hundred count wherever they stand in it: here on its first, its fiftieth and its last line.
        engine = CustomAlertEngine.Build(new[] { Rule("cyno", regex: true) }, errors, clock.Read)!;
        AHundredLines(Ms(50), 1, 50);
        Assert.Empty(Off(engine));
        engine = CustomAlertEngine.Build(new[] { Rule("cyno", regex: true) }, errors, clock.Read)!;
        AHundredLines(Ms(50), 1, 50, 100);
        Assert.Equal(new[] { "ab12cd34" }, Off(engine));
    }

    /// <summary>The second bound: when the regular expressions have used 50 ms of a line, the rest of them skip it.
    /// Plain-text rules are never skipped, and the next line has its own 50 ms.</summary>
    [Fact]
    public void WhenTheRegularExpressionsHaveUsed50MsOfALine_TheRestOfThemSkipIt_AndPlainTextStillRuns()
    {
        var clock = new FakeClock();
        var errors = Errors();
        var engine = CustomAlertEngine.Build(new[]
        {
            Rule("cyno", regex: true, id: "regex001"), Rule("cyno", id: "plain001"), Rule("cyno", regex: true, id: "regex002"),
            Rule("cyno", regex: true, id: "regex003"), Rule("cyno", id: "plain002"),
        }, errors, clock.Read)!;

        // 30 ms and 20 ms: the line has had its 50, and the third regular expression is not asked.
        Assert.Equal(new[] { "regex001", "plain001", "regex002", "plain002" }, Timed(engine, clock, CynoUp, Ms(30), Ms(20)));
        Assert.Equal(4, clock.Reads);
        // One tick less, and it is asked.
        Assert.Equal(new[] { "regex001", "plain001", "regex002", "regex003", "plain002" }, Timed(engine, clock, CynoUp, Ms(30), Ms(20) - 1, Ms(1)));
        Assert.Equal(10, clock.Reads);
        // One match that takes it all.
        Assert.Equal(new[] { "regex001", "plain001", "plain002" }, Timed(engine, clock, CynoUp, Ms(50)));
        Assert.Equal(12, clock.Reads);
        // The next line starts at nothing.
        Assert.Equal(new[] { "regex001", "plain001", "regex002", "regex003", "plain002" }, Timed(engine, clock, CynoUp, Ms(1)));
        Assert.Empty(engine.SwitchedOff);
        Assert.Equal(0, errors.Count);
        Assert.Equal(TimeSpan.FromMilliseconds(50), CustomRules.LineBudget);
    }

    /// <summary>With only plain-text rules no clock is read, and a regular expression costs its two reads only on a
    /// line it is asked about: not for another character's line, and not for a line its listener wrote.</summary>
    [Fact]
    public void PlainTextRules_ReadNoClock_AndARegularExpressionOnlyWhereItRuns()
    {
        var clock = new FakeClock();
        var plain = CustomAlertEngine.Build(new[] { Rule("cyno", id: "plain001"), Rule("up", id: "plain002"), Rule("up", channel: "Fleet", id: "plain003") }, Errors(), clock.Read)!;
        for (int i = 0; i < 300; i++) Assert.Equal(new[] { "plain001", "plain002" }, Ids(Game(plain, CynoUp)));
        Assert.Single(Chat(plain, Stamp + "Fixture Alpha > cyno up"));
        Assert.Equal(0, clock.Reads);

        var forAlpha = Rule("cyno", regex: true, id: "regex001");
        forAlpha.Characters.Add("Fixture Alpha");
        var engine = CustomAlertEngine.Build(new[] { Rule("cyno", id: "plain001"), forAlpha, Rule("cyno", regex: true, channel: "Fleet", id: "regex002") }, Errors(), clock.Read)!;
        Assert.Equal(new[] { "plain001" }, Ids(Game(engine, CynoUp)));                                  // another character's line
        Assert.Empty(Chat(engine, Stamp + "Fixture Listener > cyno up", listener: "Fixture Listener")); // its own line
        Assert.Empty(Game(engine, "no line of a log"));
        Assert.Equal(0, clock.Reads);
        Assert.Equal(new[] { "plain001", "regex001" }, Ids(Game(engine, CynoUp, "Fixture Alpha")));
        Assert.Equal(2, clock.Reads);
        Assert.Single(Chat(engine, Stamp + "Fixture Alpha > cyno up"));
        Assert.Equal(4, clock.Reads);
    }

    /// <summary>The third bound. A rule at 3 ms a line beside one at 10 microseconds: 66 lines count 198.66 ms, and
    /// the 67th makes 201.67 ms: more than a hundred lines may cost at 2 ms each. The verdict is given at once, the
    /// slow rule is off, and the one beside it stays for good.</summary>
    [Fact]
    public void ARuleThatCostsMoreThan2MsALine_IsSwitchedOff_AndTheRulesBesideItStay()
    {
        var clock = new FakeClock();
        var errors = Errors();
        var engine = CustomAlertEngine.Build(new[]
        {
            Rule("cyno", regex: true, name: "Secret rule name", id: "slow0001"), Rule("up", regex: true, id: "fine0001"), Rule("cyno", id: "plain001"),
        }, errors, clock.Read)!;
        var all = new[] { "slow0001", "fine0001", "plain001" };

        for (int i = 1; i <= 66; i++) Raises(all, engine, clock, CynoUp, Ms(3), Ms(0.01));
        Assert.Empty(Off(engine));
        Assert.Equal(all, Timed(engine, clock, CynoUp, Ms(3), Ms(0.01)));
        Assert.Equal(new[] { "slow0001" }, Off(engine));
        Assert.Equal(1, errors.Count);
        Assert.Contains("Custom alert rule custom:slow0001 was switched off (average): the regular-expression rules took more than 2 ms a line on average", Log());
        Assert.DoesNotContain("Secret rule name", Log());
        Assert.DoesNotContain("cyno", Log());

        var theTwoThatStay = new[] { "fine0001", "plain001" };
        for (int i = 0; i < 1000; i++) Raises(theTwoThatStay, engine, clock, CynoUp, Ms(0.01));
        Assert.Equal(new[] { "slow0001" }, Off(engine));
        Assert.Equal(1, errors.Count);
    }

    /// <summary>What a rule took leaves the count with it when it is switched off. A rule that takes 99 ms a line is
    /// off on its third line by the first bound, with 297 ms of the hundred lines' count its own. Were that left in
    /// the count, one of the rules beside it would be switched off at the end of that very line (as the costliest
    /// rule left, or for the left-out matches' allowance), for a cost that was never its own.</summary>
    [Fact]
    public void WhenARuleIsSwitchedOff_TheRulesBesideItDontAnswerForWhatItTook()
    {
        var clock = new FakeClock();
        var errors = Errors();
        var engine = CustomAlertEngine.Build(new[]
        {
            Rule("up", regex: true, id: "fine0001"), Rule("notify", regex: true, id: "fine0002"), Rule("cyno", regex: true, id: "slow0001"),
        }, errors, clock.Read)!;

        for (int i = 0; i < 3; i++) Assert.Equal(new[] { "fine0001", "fine0002", "slow0001" }, Timed(engine, clock, CynoUp, Ms(0.01), Ms(0.01), Ms(99)));
        Assert.Equal(new[] { "slow0001" }, Off(engine));
        Assert.Contains("custom:slow0001 was switched off (timeout)", Log());

        var theTwoThatStay = new[] { "fine0001", "fine0002" };
        for (int i = 0; i < 500; i++) Raises(theTwoThatStay, engine, clock, CynoUp, Ms(0.01));
        Assert.Equal(new[] { "slow0001" }, Off(engine));
        Assert.Equal(1, errors.Count);
    }

    /// <summary>The third bound when no rule is slow by itself: five rules of 0.8 to 1.4 ms make 5.4 ms a line. The
    /// costliest goes, then the next, until what is left costs no more than 2 ms a line; those stay.</summary>
    [Fact]
    public void WhenNoRuleCostsMoreThan2MsByItself_TheCostliestGoes_UntilALineCostsNoMoreThan2Ms()
    {
        var clock = new FakeClock();
        var errors = Errors();
        var costs = new (string Id, long Cost)[] { ("rule0001", Ms(1.0)), ("rule0002", Ms(1.0)), ("rule0003", Ms(1.4)), ("rule0004", Ms(1.2)), ("rule0005", Ms(0.8)) };
        var engine = CustomAlertEngine.Build(costs.Select(c => Rule("cyno", regex: true, id: c.Id)).ToArray(), errors, clock.Read)!;

        var wentOff = new List<string>();
        for (int i = 0; i < 2000; i++)
        {
            var on = costs.Where(c => !wentOff.Contains(c.Id)).ToArray();
            Raises(on.Select(c => c.Id).ToArray(), engine, clock, CynoUp, on.Select(c => c.Cost).ToArray());
            wentOff.AddRange(Off(engine).Except(wentOff));
        }

        Assert.Equal(new[] { "rule0003", "rule0004", "rule0001" }, wentOff);   // by cost; of two that cost the same, the first
        Assert.Equal(3, errors.Count);                                         // rule0002 and rule0005: 1.8 ms a line together
        Assert.Equal(3, Regex.Matches(Log(), @"was switched off \(average\)").Count);
    }

    /// <summary>The numbers of the third bound. 1.99 ms a line is under it: a hundred lines are 199 ms, and every
    /// hundred lines the count starts anew, so the rule stays however long it runs. 2.01 ms a line is over it: the
    /// hundredth line makes 201 ms.</summary>
    [Fact]
    public void ARuleJustUnder2MsALine_Stays_AndOneJustOver_GoesOnItsHundredthLine()
    {
        var clock = new FakeClock();
        var errors = Errors();
        var engine = CustomAlertEngine.Build(new[] { Rule("cyno", regex: true) }, errors, clock.Read)!;
        for (int i = 0; i < 1000; i++) Timed(engine, clock, CynoUp, Ms(1.99));
        Assert.Empty(Off(engine));
        Assert.Equal(0, errors.Count);

        engine = CustomAlertEngine.Build(new[] { Rule("cyno", regex: true) }, errors, clock.Read)!;
        for (int i = 1; i <= 99; i++) Timed(engine, clock, CynoUp, Ms(2.01));
        Assert.Empty(Off(engine));
        Timed(engine, clock, CynoUp, Ms(2.01));
        Assert.Equal(new[] { "ab12cd34" }, Off(engine));
        Assert.Contains("(average)", Log());
        Assert.Equal((100, TimeSpan.FromMilliseconds(2)), (CustomRules.WindowLines, CustomRules.AverageBudget));
    }

    /// <summary>What a hundred lines count for a rule is its ordinary cost: the average of its matches without the
    /// slowest, for every match it made. Two rules beside each other at 2.02 and 2.01 ms a match: 49 lines count
    /// 197.47 ms, the 50th makes 201.5 ms. Each of the two took more than 2 ms a match by itself (its 49 matches
    /// beside its slowest), so both go at this one verdict, and not just the costlier of them.</summary>
    [Fact]
    public void TwoRulesThatEachCostJustOver2MsAMatch_BothGoAtTheSameVerdict()
    {
        var clock = new FakeClock();
        var errors = Errors();
        var engine = CustomAlertEngine.Build(new[] { Rule("cyno", regex: true, id: "rule0001"), Rule("up", regex: true, id: "rule0002") }, errors, clock.Read)!;

        for (int i = 1; i <= 49; i++) Timed(engine, clock, CynoUp, Ms(2.02), Ms(2.01));
        Assert.Empty(Off(engine));
        Timed(engine, clock, CynoUp, Ms(2.02), Ms(2.01));
        Assert.Equal(new[] { "rule0001", "rule0002" }, Off(engine));
        Assert.Equal(2, Regex.Matches(Log(), @"was switched off \(average\)").Count);
    }

    /// <summary>A hundred lines are a hundred on which a regular expression ran. A rule for one character at 2.5 ms
    /// a line, while every other line is another character's, which only a plain-text rule reads: it is off on its
    /// own 81st line (81 lines at 2.5 ms are 202.5 ms). Were the other character's lines counted too, each hundred
    /// would hold fifty of its lines, 125 ms, and it would stay for ever.</summary>
    [Fact]
    public void OnlyLinesOnWhichARegularExpressionRan_CountTowardTheHundred()
    {
        var clock = new FakeClock();
        var errors = Errors();
        var forAlpha = Rule("cyno", regex: true, id: "regex001");
        forAlpha.Characters.Add("Fixture Alpha");
        var engine = CustomAlertEngine.Build(new[] { Rule("cyno", id: "plain001"), forAlpha }, errors, clock.Read)!;

        int own = 0;
        while (Off(engine).Length == 0 && own < 500)
        {
            own++;
            clock.NextLine(Ms(2.5));
            Assert.Equal(new[] { "plain001", "regex001" }, Ids(Game(engine, CynoUp, "Fixture Alpha")));
            Assert.Equal(new[] { "plain001" }, Ids(Game(engine, CynoUp, "Fixture Bravo Two")));
        }
        Assert.Equal(81, own);
        Assert.Equal(2 * 81, clock.Reads);
        Assert.Contains("custom:regex001 was switched off (average)", Log());
    }

    /// <summary>A clock that goes backwards (it never should: the engine's is Stopwatch.GetTimestamp) says a match
    /// took less than nothing. It counts as nothing: nothing throws, nothing is switched off, the line's 50 ms are
    /// not stretched by it, and what the rule costs afterwards is counted as if it had not happened.</summary>
    [Fact]
    public void AClockThatGoesBackwards_CountsAsNoTimeAtAll()
    {
        var clock = new FakeClock();
        var errors = Errors();
        var engine = CustomAlertEngine.Build(new[]
        {
            Rule("cyno", regex: true, id: "regex001"), Rule("cyno", regex: true, id: "regex002"), Rule("cyno", regex: true, id: "regex003"),
        }, errors, clock.Read)!;
        // The first match "took" a second less than nothing, the second the line's whole 50 ms: the third is not asked.
        Assert.Equal(new[] { "regex001", "regex002" }, Timed(engine, clock, CynoUp, -Ms(1000), Ms(50)));
        Assert.Equal(4, clock.Reads);
        Assert.Empty(Off(engine));
        Assert.Equal(0, errors.Count);

        // And a rule's count is not a second in credit: at 2.5 ms a line it is off on its 81st line all the same.
        engine = CustomAlertEngine.Build(new[] { Rule("cyno", regex: true) }, errors, clock.Read)!;
        Timed(engine, clock, CynoUp, -Ms(1000));
        Assert.Empty(Off(engine));
        int lines = 1;
        while (Off(engine).Length == 0 && lines < 500)
        {
            lines++;
            Timed(engine, clock, CynoUp, Ms(2.5));
        }
        Assert.Equal(82, lines);
        Assert.Equal(1, errors.Count);
    }

    /// <summary>m-4: when raising an alert throws (a listener of the log monitor did), the line is still a line of
    /// the hundred: what it cost is in the count, so the line is too. A rule at 1.99 ms a line stays for ever (a
    /// hundred lines are 199 ms). Were the line that threw left out, its hundred would hold 101 matches, 200.99 ms,
    /// and the rule would go.</summary>
    [Fact]
    public void WhenRaisingAnAlertThrows_TheLineIsStillCounted()
    {
        var clock = new FakeClock();
        var errors = Errors();
        var engine = CustomAlertEngine.Build(new[] { Rule("cyno", regex: true) }, errors, clock.Read)!;

        for (int i = 0; i < 36; i++) Timed(engine, clock, CynoUp, Ms(1.99));
        clock.NextLine(Ms(1.99));
        Assert.Throws<InvalidOperationException>(() => engine.MatchGame(CynoUp, "Fixture Listener", (_, _) => throw new InvalidOperationException("a listener threw")));
        var theRule = new[] { "ab12cd34" };
        for (int i = 0; i < 963; i++) Raises(theRule, engine, clock, CynoUp, Ms(1.99));

        Assert.Empty(Off(engine));
        Assert.Equal(0, errors.Count);
        Assert.Equal(2 * 1000, clock.Reads);
    }

    // ── the left-out matches have a bound of their own (N3) ──

    /// <summary>Fifty regular expressions as cheap as can be, by the clock.</summary>
    private static List<CustomAlertRule> FiftyCheapRules(string id = "rule") =>
        Enumerable.Range(0, 50).Select(i => Rule("cyno", regex: true, name: "Secret rule name", id: $"{id}{i:0000}")).ToList();

    /// <summary>N3. Fifty rules that are each slow on a line of their own: 49 ms, once in a hundred lines, and 10
    /// microseconds on every other. To the average each of those is its rule's one slowest match, a hiccup; together
    /// they cost 24.5 ms a line. So what the average leaves out has a bound of its own: without the largest of them
    /// (that one is the hiccup), the left-out matches of a hundred lines may take 200 ms. Six of these are 245 ms
    /// beyond the largest, so on the sixth slow line a rule is named, and the count starts anew. A rule goes when it
    /// is named a second time (W-5: once can happen to a healthy rule on a busy PC): the first on line 104, and so
    /// on, until five are left, whose slow lines fit (196 ms beyond the largest). Those stay: 2.5 ms a line, where
    /// it was 24.5. Naming each rule twice takes half as many lines again as switching it off at once did (the last
    /// goes on line 1,848, where it was 1,241).</summary>
    [Fact]
    public void RulesThatAreEachSlowOnALineOfTheirOwn_GoUntilTheirSlowLinesFitTheAllowance()
    {
        var clock = new FakeClock();
        var errors = Errors();
        var rules = FiftyCheapRules();
        var engine = CustomAlertEngine.Build(rules, errors, clock.Read)!;

        var wentOffOn = new List<int>();
        long worst = 0;
        void Lines(int from, int to)
        {
            for (int line = from; line <= to; line++)
            {
                var off = Off(engine);
                // Rule number n is slow on line n + 1 of every hundred; the rules that are off make no match.
                var costs = rules.Select((rule, n) => (rule.Id, Cost: (line - 1) % 100 == n ? Ms(49) : Ms(0.01))).Where(r => !off.Contains(r.Id)).Select(r => r.Cost).ToArray();
                long before = clock.Now;
                Timed(engine, clock, CynoUp, costs);
                worst = Math.Max(worst, clock.Now - before);
                for (int gone = off.Length; gone < Off(engine).Length; gone++) wentOffOn.Add(line);
            }
        }

        Lines(1, 5);
        Assert.Empty(Off(engine));                                           // five slow lines: 196 ms beyond the largest
        Lines(6, 103);
        Assert.Empty(Off(engine));                                           // eight verdicts, each on a sixth slow line, each naming another rule: none goes
        Lines(104, 104);
        Assert.Equal(new[] { "rule0001" }, Off(engine));                     // the largest is forgiven (the first of them); the next was named on line 6, and goes now
        Lines(105, 1848);
        Assert.Equal(45, Off(engine).Length);
        Assert.Equal(1848, wentOffOn[^1]);
        Assert.Equal(new[] { 104, 350, 407, 508, 514, 520, 526, 532, 538 }, wentOffOn.Take(9));   // one rule at a verdict, at its second
        Assert.Equal(wentOffOn.Distinct(), wentOffOn);

        long at = clock.Now;
        Lines(1849, 3648);                                                   // eighteen hundred lines more: the five stay
        Assert.Equal(45, Off(engine).Length);
        Assert.Equal(18 * (5 * Ms(49) + 495 * Ms(0.01)), clock.Now - at);    // 2.5 ms a line
        Assert.Equal(Ms(49) + 49 * Ms(0.01), worst);                         // and no line ever cost more than one slow match

        Assert.Equal(45, errors.Count);
        var log = Log();
        Assert.Equal(45, Regex.Matches(log, @"Custom alert rule custom:rule\d{4} was switched off \(peaks\): ").Count);
        Assert.Contains("was switched off (peaks): the slowest matches of the regular-expression rules, one for each rule and the longest of them left out, took more than 200 ms in 100 lines, and this rule's was the longest of those.", log);
        Assert.DoesNotContain("(average)", log);
        Assert.DoesNotContain("(timeout)", log);
        Assert.DoesNotContain("Secret rule name", log);
        Assert.DoesNotContain("cyno", log);
    }

    /// <summary>N3: the largest left-out match of a hundred lines is always forgiven. A rule at 1.5 ms a line that
    /// stalls for 200 ms once in every hundred lines (a strike each time, and one a hundred is no verdict) stays for
    /// good, and so does the rule beside it. And a rule's slowest match is left out of its own hundred lines only:
    /// were the first stall remembered as "the slowest" in the next hundred, the stall there would be counted, 348.5
    /// ms, and the rule would go.</summary>
    [Fact]
    public void ARuleThatStallsOnceInEveryHundredLines_IsNeverSwitchedOff()
    {
        var clock = new FakeClock();
        var errors = Errors();
        var engine = CustomAlertEngine.Build(new[] { Rule("cyno", regex: true, id: "stall001"), Rule("up", regex: true, id: "fine0001") }, errors, clock.Read)!;

        string[] theOneThatStalls = { "stall001" }, both = { "stall001", "fine0001" };
        for (int line = 1; line <= 3000; line++)
        {
            if (line % 100 == 8) Raises(theOneThatStalls, engine, clock, CynoUp, Ms(200));   // the rule behind it skips this line
            else Raises(both, engine, clock, CynoUp, Ms(1.5), Ms(0.01));
        }
        Assert.Empty(Off(engine));
        Assert.Equal(0, errors.Count);
    }

    /// <summary>N3: two rules that each stall once in the same hundred lines. The larger stall is forgiven, whichever
    /// came first; the smaller one counts, and nothing happens unless it alone is more than the 200 ms a hundred
    /// lines allow. When it is, its rule is named on that very line (the verdict does not wait for the hundredth),
    /// and the second time that happens the rule goes, on that very line too (W-5).</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OfTwoRulesThatStallInTheSameHundredLines_TheSmallerStallMustFitTheAllowance(bool theSmallerFirst)
    {
        var clock = new FakeClock();
        var errors = Errors();
        CustomAlertEngine ThreeRules() => CustomAlertEngine.Build(new[]
        {
            Rule("cyno", regex: true, id: "rule0001"), Rule("cyno", regex: true, name: "Secret rule name", id: "rule0002"), Rule("cyno", regex: true, id: "rule0003"),
        }, errors, clock.Read)!;
        // A stall takes the line's 50 ms, so the rules behind it skip that line: the first rule stalls on one line,
        // the second on another.
        void TwoStalls(CustomAlertEngine engine, long larger, long smaller)
        {
            if (theSmallerFirst)
            {
                Timed(engine, clock, CynoUp, 0, smaller);
                Timed(engine, clock, CynoUp, larger);
            }
            else
            {
                Timed(engine, clock, CynoUp, larger);
                Timed(engine, clock, CynoUp, 0, smaller);
            }
        }

        var fits = ThreeRules();
        for (int hundred = 0; hundred < 3; hundred++)                        // however often: it fits each time
        {
            TwoStalls(fits, Ms(300), Ms(200));
            Assert.Empty(Off(fits));
            for (int i = 0; i < 98; i++) Timed(fits, clock, CynoUp, 0);
        }
        Assert.Empty(Off(fits));
        Assert.Equal(0, errors.Count);

        var tooMuch = ThreeRules();
        TwoStalls(tooMuch, Ms(300), Ms(200) + 1);
        Assert.Empty(Off(tooMuch));                                          // named, and the hundred lines end with that: nothing goes
        Assert.Equal(0, errors.Count);
        TwoStalls(tooMuch, Ms(300), Ms(200) + 1);
        Assert.Equal(new[] { "rule0002" }, Off(tooMuch));
        Assert.Equal(1, errors.Count);
        Assert.Contains("Custom alert rule custom:rule0002 was switched off (peaks)", Log());
        Assert.DoesNotContain("Secret rule name", Log());
        for (int i = 0; i < 500; i++) Timed(tooMuch, clock, CynoUp, 0);
        Assert.Equal(new[] { "rule0002" }, Off(tooMuch));                    // the rule with the larger stall stays
    }

    /// <summary>W-5. The fourth bound cost a healthy rule on a PC that was short of CPU: the reader was kept waiting
    /// twice in a hundred lines, and the smaller wait fell into that rule's match (2 of 38 test runs under load). So
    /// a rule answers for it only the second time. Its first such verdict switches nothing off, and is a verdict all
    /// the same: the hundred lines end with it, and every count starts anew. It is remembered until the rules
    /// change or ten clean windows forgive it, however many hundred lines lie between, and for that rule alone. Its second switches the rule off,
    /// and the error log says so once.</summary>
    [Fact]
    public void TheAllowanceForSlowMatches_SwitchesARuleOffOnlyTheSecondTimeItIsNamed()
    {
        var clock = new FakeClock();
        var errors = Errors();
        CustomAlertEngine ThreeRules() => CustomAlertEngine.Build(new[]
        {
            Rule("cyno", regex: true, id: "rule0001"), Rule("cyno", regex: true, id: "rule0002"), Rule("cyno", regex: true, id: "rule0003"),
        }, errors, clock.Read)!;
        // The first rule waits 300 ms on one line (the larger wait: forgiven); on the next line the rule named takes
        // 250 ms, which is more than the 200 ms a hundred lines allow. The rules between the two take nothing.
        void TwoWaits(CustomAlertEngine engine, string theSecondIs)
        {
            Timed(engine, clock, CynoUp, Ms(300));
            var before = new[] { "rule0001", "rule0002", "rule0003" }.TakeWhile(id => id != theSecondIs).Where(id => !Off(engine).Contains(id));
            Timed(engine, clock, CynoUp, before.Select(_ => 0L).Append(Ms(250)).ToArray());
        }

        var engine = ThreeRules();
        TwoWaits(engine, "rule0002");
        Assert.Empty(Off(engine));                                           // named once: nothing goes
        // And the hundred lines ended there. Had they gone on, the very next line would have found the same two
        // waits in its count, and named the rule a second time.
        for (int i = 0; i < 98; i++) Timed(engine, clock, CynoUp, 0);
        Assert.Empty(Off(engine));
        for (int i = 0; i < 700; i++) Timed(engine, clock, CynoUp, Ms(0.01));    // seven hundred lines with nothing in them: fewer than the ten that forgive
        TwoWaits(engine, "rule0003");
        Assert.Empty(Off(engine));                                           // another rule's first time is its own
        Assert.Equal(0, errors.Count);

        TwoWaits(engine, "rule0002");                                        // remembered over all those lines: this is its second
        Assert.Equal(new[] { "rule0002" }, Off(engine));
        Assert.Equal(1, errors.Count);
        Assert.Contains("Custom alert rule custom:rule0002 was switched off (peaks)", Log());
        TwoWaits(engine, "rule0003");
        Assert.Equal(new[] { "rule0002", "rule0003" }, Off(engine));
        Assert.Equal(2, errors.Count);
        Assert.Equal(2, Regex.Matches(Log(), @"was switched off \(peaks\)").Count);
        Assert.DoesNotContain("(timeout)", Log());                           // the first rule's waits were one in each hundred lines: no verdict
        Assert.DoesNotContain("(average)", Log());

        // The rules change: MultiPreview builds the engine anew, and nothing is remembered.
        var changed = ThreeRules();
        TwoWaits(changed, "rule0002");
        Assert.Empty(Off(changed));
        Assert.Equal(2, errors.Count);
    }

    /// <summary>P68. The mark "named once" is not for good: ten hundred-line windows in a row without a verdict
    /// forgive it (CustomRules.CleanWindowsToForgive), so two unlucky verdicts hours apart no longer cost a healthy
    /// rule. Nine are not enough, and a window with a verdict in it (of any rule) starts the count anew: a rule that
    /// is slow on rare lines keeps naming itself and never gets there.</summary>
    [Fact]
    public void ARulesSlowMark_IsForgivenAfterTenCleanWindowsInARow_AndASlowWindowStartsTheCountAnew()
    {
        var clock = new FakeClock();
        var errors = Errors();
        CustomAlertEngine ThreeRules() => CustomAlertEngine.Build(new[]
        {
            Rule("cyno", regex: true, id: "rule0001"), Rule("cyno", regex: true, id: "rule0002"), Rule("cyno", regex: true, id: "rule0003"),
        }, errors, clock.Read)!;
        void TwoWaits(CustomAlertEngine engine, string theSecondIs)          // as above: the verdict ends the window on its second line
        {
            Timed(engine, clock, CynoUp, Ms(300));
            var before = new[] { "rule0001", "rule0002", "rule0003" }.TakeWhile(id => id != theSecondIs).Where(id => !Off(engine).Contains(id));
            Timed(engine, clock, CynoUp, before.Select(_ => 0L).Append(Ms(250)).ToArray());
        }
        void CleanLines(CustomAlertEngine engine, int lines) { for (int i = 0; i < lines; i++) Timed(engine, clock, CynoUp, Ms(0.01)); }

        Assert.Equal(10, CustomRules.CleanWindowsToForgive);

        var forgiven = ThreeRules();
        TwoWaits(forgiven, "rule0002");                                      // named once; the window ends with that verdict
        CleanLines(forgiven, 1000);                                          // ten windows of a hundred lines, none with a verdict
        TwoWaits(forgiven, "rule0002");                                      // named anew: the first time again
        Assert.Empty(Off(forgiven));
        TwoWaits(forgiven, "rule0002");                                      // and that mark is as good as ever
        Assert.Equal(new[] { "rule0002" }, Off(forgiven));

        var tooSoon = ThreeRules();
        TwoWaits(tooSoon, "rule0002");
        CleanLines(tooSoon, 900);                                            // nine windows
        TwoWaits(tooSoon, "rule0002");
        Assert.Equal(new[] { "rule0002" }, Off(tooSoon));

        var interrupted = ThreeRules();
        TwoWaits(interrupted, "rule0002");
        CleanLines(interrupted, 600);                                        // six windows
        TwoWaits(interrupted, "rule0003");                                   // a window with a verdict: the count starts anew
        Assert.Empty(Off(interrupted));
        CleanLines(interrupted, 900);                                        // nine more: fifteen in all, never ten in a row
        TwoWaits(interrupted, "rule0002");
        Assert.Equal(new[] { "rule0002" }, Off(interrupted));
    }

    /// <summary>P68 (review). A window in which a named rule was given up on (a strike) is not a clean one: two strikes a
    /// window never switch a rule off by themselves, but they must not forgive its mark either.</summary>
    [Fact]
    public void ANamedRuleThatKeepsTimingOut_IsNotForgiven_WhileItDoesSo()
    {
        var clock = new FakeClock();
        var errors = Errors();
        CustomAlertEngine ThreeRules() => CustomAlertEngine.Build(new[]
        {
            Rule("cyno", regex: true, id: "rule0001"), Rule("cyno", regex: true, id: "rule0002"), Rule("cyno", regex: true, id: "rule0003"),
        }, errors, clock.Read)!;
        void TwoWaits(CustomAlertEngine engine, string theSecondIs)
        {
            Timed(engine, clock, CynoUp, Ms(300));
            var before = new[] { "rule0001", "rule0002", "rule0003" }.TakeWhile(id => id != theSecondIs).Where(id => !Off(engine).Contains(id));
            Timed(engine, clock, CynoUp, before.Select(_ => 0L).Append(Ms(250)).ToArray());
        }
        var e = ThreeRules();
        TwoWaits(e, "rule0002");                       // named once
        for (int w = 0; w < 12; w++)
        {
            Timed(e, clock, CynoUp, 0, Ms(60), 0);     // strike 1 of rule0002
            Timed(e, clock, CynoUp, 0, Ms(60), 0);     // strike 2
            for (int i = 0; i < 98; i++) Timed(e, clock, CynoUp, Ms(0.01));
            Assert.Empty(Off(e));                      // no verdict, no switch-off: 2 strikes a window
        }
        TwoWaits(e, "rule0002");
        Assert.Equal(new[] { "rule0002" }, Off(e));                    // the mark is as good as ever: the strikes were windows that were not clean
    }

    /// <summary>A PC that stalls the reader for 200 ms on every hundredth line, each time inside the match of another
    /// rule, in turn over 35 rules. Under the rule "three strikes, never forgotten" all 35 were off after 10,500
    /// lines. Now each hundred lines hold one stall: one strike, forgotten when the hundred ends, and the hundred's
    /// largest left-out match, which is forgiven. Nothing goes. The same with two stalls in every hundred, on two
    /// different rules: the larger is forgiven and the other, 200 ms, fits the allowance.</summary>
    [Theory]
    [InlineData(100)]
    [InlineData(50)]
    public void AStallOnEveryHundredthLine_InTurnOver35Rules_SwitchesNoRuleOff(int everyNthLine)
    {
        var clock = new FakeClock();
        var errors = Errors();
        var rules = Enumerable.Range(0, 35).Select(i => Rule("cyno", regex: true, id: $"rule{i:0000}")).ToArray();
        var engine = CustomAlertEngine.Build(rules, errors, clock.Read)!;

        var ids = rules.Select(r => r.Id).ToArray();
        int stalls = 0;
        for (int line = 1; line <= 10_500; line++)
        {
            if (line % everyNthLine != 0)
            {
                Raises(ids, engine, clock, CynoUp, Ms(0.01));
                continue;
            }
            int stalled = stalls++ % 35;                                     // the rules before it take 10 microseconds, it takes 200 ms
            var costs = Enumerable.Repeat(Ms(0.01), stalled).Append(Ms(200)).ToArray();
            Raises(ids[..(stalled + 1)], engine, clock, CynoUp, costs);      // the rules behind it skip the line
        }
        Assert.Equal(10_500 / everyNthLine, stalls);
        Assert.Empty(Off(engine));
        Assert.Equal(0, errors.Count);
    }

    /// <summary>W-6 (round B3's choice 2). What the fourth bound counts for a rule is its slowest match beyond an
    /// ordinary one of its own, not the whole of it: the ordinary part is in the average already, and counted a
    /// second time it would use up the allowance that is there for hiccups. Fifty characters with a rule each, at a
    /// legitimate 1.9 ms a match: their slowest matches alone are 95 ms in every hundred lines. With two hiccups in
    /// every hundred (300 ms, the largest, which is forgiven; and 150 ms) all fifty stay for good: beyond their
    /// ordinary matches the rules took 148.1 ms of the 200. Counted whole it would be 241.2 ms: a rule would be
    /// named in the first hundred lines, and go in the second. And to the tick: a second hiccup of 200 ms beyond
    /// its rule's ordinary 1.9 ms fits the allowance; one tick more does not, and its rule goes the second time.</summary>
    [Fact]
    public void TheAllowanceForSlowMatches_CountsOnlyWhatAMatchTookBeyondAnOrdinaryOne()
    {
        var clock = new FakeClock();
        var errors = Errors();
        CustomAlertEngine ARuleForEachOfFifty() => CustomAlertEngine.Build(Enumerable.Range(0, 50).Select(i =>
        {
            var rule = Rule("cyno", regex: true, name: "Secret rule name", id: $"rule{i:0000}");
            rule.Characters.Add($"Fixture Pilot {i:00}");
            return rule;
        }).ToList(), errors, clock.Read)!;
        // A hundred lines of the fifty characters in turn, so every rule makes two matches of 1.9 ms; the last two
        // lines (the second match of rule 48 and of rule 49) take what is said.
        void AHundredLines(CustomAlertEngine engine, long line99, long line100)
        {
            for (int line = 1; line <= 100; line++)
            {
                clock.NextLine(line == 99 ? line99 : line == 100 ? line100 : Ms(1.9));
                Game(engine, CynoUp, $"Fixture Pilot {(line - 1) % 50:00}");
            }
        }

        var healthy = ARuleForEachOfFifty();
        for (int hundred = 1; hundred <= 20; hundred++) AHundredLines(healthy, Ms(300), Ms(150));
        Assert.Empty(Off(healthy));
        Assert.Equal(0, errors.Count);
        Assert.Equal(2 * 2000, clock.Reads);                                 // every line was matched: nothing went off and came back

        long beyondAnOrdinaryMatch = Ms(1.9);
        var fits = ARuleForEachOfFifty();
        AHundredLines(fits, Ms(300), Ms(200) + beyondAnOrdinaryMatch);
        Assert.Empty(Off(fits));
        Assert.Equal(0, errors.Count);

        var tooMuch = ARuleForEachOfFifty();
        AHundredLines(tooMuch, Ms(300), Ms(200) + beyondAnOrdinaryMatch + 1);
        Assert.Empty(Off(tooMuch));                                          // named once (W-5): the second time it goes
        AHundredLines(tooMuch, Ms(300), Ms(200) + beyondAnOrdinaryMatch + 1);
        Assert.Equal(new[] { "rule0049" }, Off(tooMuch));                    // the rule with the larger hiccup is forgiven and stays
        Assert.Equal(1, errors.Count);
        Assert.Contains("Custom alert rule custom:rule0049 was switched off (peaks)", Log());
        Assert.DoesNotContain("Secret rule name", Log());
    }

    // ── rules for different characters (m-2) ──

    /// <summary>m-2. What a hundred lines count must not depend on whose lines they are. Fifty characters with a
    /// rule each, their lines coming in turn: every rule makes two matches in a hundred lines. When each rule's
    /// slowest match was simply left out, that was half of all they cost, and at 1.5 times the allowance nothing was
    /// ever switched off. A rule's slowest match now counts as one of its ordinary ones, so at 3 ms a match the
    /// hundred lines are over their 200 ms on line 84 (34 rules have made two matches: 204 ms), and those 34 go; the
    /// other sixteen follow. At 1.9 ms a match a line costs 1.9 ms, whoever it belongs to: all stay.</summary>
    [Fact]
    public void RulesForDifferentCharacters_ComeUnderTheAverage_LikeRulesForOne()
    {
        var clock = new FakeClock();
        var errors = Errors();
        List<CustomAlertRule> ARuleForEachOfFifty() => Enumerable.Range(0, 50).Select(i =>
        {
            var rule = Rule("cyno", regex: true, id: $"rule{i:0000}");
            rule.Characters.Add($"Fixture Pilot {i:00}");
            return rule;
        }).ToList();
        // Lines of the fifty characters in turn; each match takes what is said. The line on which the last rule went off.
        int AllOffOn(CustomAlertEngine engine, long cost, int lines)
        {
            int last = 0;
            for (int line = 1; line <= lines; line++)
            {
                int off = engine.SwitchedOff.Count;
                clock.NextLine(cost);
                Game(engine, CynoUp, $"Fixture Pilot {(line - 1) % 50:00}");
                if (engine.SwitchedOff.Count > off) last = line;
                if (line == 83) Assert.Empty(Off(engine));
                if (line == 84 && cost == Ms(3)) Assert.Equal(34, Off(engine).Length);
            }
            return last;
        }

        var costly = CustomAlertEngine.Build(ARuleForEachOfFifty(), errors, clock.Read)!;
        Assert.Equal(287, AllOffOn(costly, Ms(3), 1000));
        Assert.Equal(50, Off(costly).Length);
        Assert.Equal(50, Regex.Matches(Log(), @"was switched off \(average\)").Count);
        Assert.Equal(50, errors.Count);

        var cheap = CustomAlertEngine.Build(ARuleForEachOfFifty(), errors, clock.Read)!;
        Assert.Equal(0, AllOffOn(cheap, Ms(1.9), 20_000));
        Assert.Empty(Off(cheap));
        Assert.Equal(50, errors.Count);

        // Fifty rules for one character at 3 ms a match: seventeen of them run on a line (51 ms), and all are off by
        // their average too, within 13 lines.
        var forOne = CustomAlertEngine.Build(FiftyCheapRules("solo"), errors, clock.Read)!;
        int lines = 0;
        while (Off(forOne).Length < 50 && lines < 100)
        {
            lines++;
            Timed(forOne, clock, CynoUp, Ms(3));
        }
        Assert.Equal(13, lines);
        Assert.Equal(50, Regex.Matches(Log(), @"custom:solo\d{4} was switched off \(average\)").Count);
    }

    /// <summary>m-2, as a reviewer measured it: fifty characters with a rule each at 45 ms a match held the reader
    /// for 22.2 seconds over 949 lines before the last of them was off. A match of 45 ms is its rule's only one in
    /// most hundred lines, so it is the left-out matches' own bound that speaks: on every sixth line a rule is
    /// named (five of 45 ms are 225 ms beyond the largest), and a rule that is named a second time goes (W-5). The
    /// last five are off by their average. 553 lines on which a rule ran, 24.9 seconds (283 lines and 12.7 seconds
    /// while a rule went the first time it was named); and no line ever waits for more than one match.</summary>
    [Fact]
    public void FiftyCharactersWithACostlyRuleEach_AreAllOffAfter553OfTheirLines()
    {
        var clock = new FakeClock();
        var errors = Errors();
        var rules = Enumerable.Range(0, 50).Select(i =>
        {
            var rule = Rule("cyno", regex: true, id: $"rule{i:0000}");
            rule.Characters.Add($"Fixture Pilot {i:00}");
            return rule;
        }).ToList();
        var engine = CustomAlertEngine.Build(rules, errors, clock.Read)!;

        int line = 0;
        while (engine.SwitchedOff.Count < 50 && line < 5000)
        {
            clock.NextLine(Ms(45));
            Game(engine, CynoUp, $"Fixture Pilot {line++ % 50:00}");
        }
        Assert.Equal((50, 1147), (engine.SwitchedOff.Count, line));
        Assert.Equal(2 * 553, clock.Reads);
        Assert.Equal(553 * Ms(45), clock.Now);
        Assert.Equal((45, 5), (Regex.Matches(Log(), @"was switched off \(peaks\)").Count, Regex.Matches(Log(), @"was switched off \(average\)").Count));
    }

    // ── which rules are switched off, for anyone who asks (SO-1) ──

    /// <summary>SO-1: the settings page is to say which rules are switched off, and why. The engine hands out a
    /// snapshot: the rules that are off by alert type ("custom:" + id), each with the word of the bound that did it.
    /// A snapshot never changes, so any thread may read one while the reader works; when another rule goes off the
    /// engine holds a new one. One engine, and each of the three bounds in turn.</summary>
    [Fact]
    public void TheRulesThatAreSwitchedOff_AreASnapshot_ByAlertType_WithTheWordOfTheBound()
    {
        var clock = new FakeClock();
        var errors = Errors();
        var engine = CustomAlertEngine.Build(new[]
        {
            Rule("cyno", regex: true, id: "rule0001"), Rule("cyno", regex: true, id: "rule0002"), Rule("cyno", regex: true, id: "rule0003"), Rule("cyno", id: "plain001"),
        }, errors, clock.Read)!;
        var none = engine.SwitchedOff;
        Assert.Empty(none);
        Assert.Same(CustomAlertEngine.NoneSwitchedOff, none);
        Assert.Same(none, engine.SwitchedOff);                               // reading it makes nothing

        // The left-out matches: the first rule waits 300 ms on one line, the second 250 ms on the next. The larger
        // wait is forgiven; the other is more than the 200 ms a hundred lines allow. The second time that happens,
        // its rule goes.
        for (int time = 1; time <= 2; time++)
        {
            Assert.Same(none, engine.SwitchedOff);
            Timed(engine, clock, CynoUp, Ms(300));
            Timed(engine, clock, CynoUp, 0, Ms(250));
        }
        var one = engine.SwitchedOff;
        Assert.Equal(new[] { KeyValuePair.Create("custom:rule0002", "peaks") }, one);

        // The time limit: the first rule takes 50 ms on three lines.
        for (int i = 0; i < 3; i++) Timed(engine, clock, CynoUp, Ms(50));
        var two = engine.SwitchedOff;
        Assert.Equal(new[] { ("custom:rule0001", "timeout"), ("custom:rule0002", "peaks") }, two.OrderBy(r => r.Key, StringComparer.Ordinal).Select(r => (r.Key, r.Value)));

        // The average: the third rule takes 41 ms a line, and five lines of that are more than the 200 ms.
        for (int i = 0; i < 4; i++) Timed(engine, clock, CynoUp, Ms(41));
        Assert.Same(two, engine.SwitchedOff);
        Timed(engine, clock, CynoUp, Ms(41));
        var three = engine.SwitchedOff;
        Assert.Equal(new[] { ("custom:rule0001", "timeout"), ("custom:rule0002", "peaks"), ("custom:rule0003", "average") },
            three.OrderBy(r => r.Key, StringComparer.Ordinal).Select(r => (r.Key, r.Value)));
        Assert.Equal(("timeout", "average", "peaks"), (CustomAlertEngine.OffByTimeout, CustomAlertEngine.OffByAverage, CustomAlertEngine.OffByPeaks));
        Assert.Equal("peaks", three["custom:rule0002"]);
        Assert.False(three.ContainsKey("custom:plain001") || three.ContainsKey("rule0002"));
        Assert.Equal(3, errors.Count);

        // What was handed out before is as it was: each time a rule went off, a new snapshot took its place.
        Assert.Empty(none);
        Assert.Single(one);
        Assert.Equal(2, two.Count);
        Assert.Equal(4, new object[] { none, one, two, three }.Distinct().Count());
        // And nobody can change one: not by taking it for the dictionary it may be underneath.
        Assert.IsAssignableFrom<System.Collections.Immutable.IImmutableDictionary<string, string>>(three);
        Assert.IsNotType<Dictionary<string, string>>(three);
        if (three is IDictionary<string, string> writable)
        {
            Assert.Throws<NotSupportedException>(() => writable["custom:rule0009"] = "timeout");
            Assert.Throws<NotSupportedException>(() => writable.Remove("custom:rule0001"));
        }
        Assert.Equal(3, engine.SwitchedOff.Count);

        // The engine's code takes no lock and uses no Interlocked: the snapshot is one volatile reference.
        var code = File.ReadAllText(RepoPaths.File("Services", "CustomAlertRules.cs")).Replace("\r\n", "\n");
        int from = code.IndexOf("public sealed class CustomAlertEngine", StringComparison.Ordinal);
        var engineCode = code[from..code.IndexOf("public static class CustomAlertTypes", from, StringComparison.Ordinal)];
        Assert.DoesNotContain("lock (", engineCode);
        Assert.DoesNotContain("Interlocked", engineCode);
        Assert.Contains("private volatile ImmutableDictionary<string, string> _switchedOff", engineCode);
        Assert.Single(Regex.Matches(engineCode, @"\b_switchedOff = _switchedOff\."));   // replaced in one place: where a rule goes off
    }

    /// <summary>SO-1: the log monitor hands out the snapshot of the engine it reads with, and an empty one while it
    /// has none. Another thread asks while the reader switches rules off and takes new rules on: every answer is a
    /// whole snapshot.</summary>
    [Fact]
    public void TheLogMonitor_HandsOutItsEnginesSnapshot_ToAnyThread()
    {
        var clock = new FakeClock();
        var errors = Errors();
        using var golden = new GoldenLog();
        var monitor = golden.Monitor;
        Assert.Same(CustomAlertEngine.NoneSwitchedOff, monitor.CustomRulesSwitchedOff);
        Assert.Empty(monitor.CustomRulesSwitchedOff);

        var engine = CustomAlertEngine.Build(new[] { Rule("cyno", regex: true) }, errors, clock.Read)!;
        monitor.SetCustomRules(engine);                                      // not started: taken at once
        Assert.Same(engine.SwitchedOff, monitor.CustomRulesSwitchedOff);
        Assert.Empty(monitor.CustomRulesSwitchedOff);
        for (int i = 0; i < 3; i++) Timed(engine, clock, CynoUp, Ms(50));
        Assert.Equal(new[] { KeyValuePair.Create("custom:ab12cd34", "timeout") }, monitor.CustomRulesSwitchedOff);
        Assert.Same(engine.SwitchedOff, monitor.CustomRulesSwitchedOff);

        // The rules change: the new engine tries every rule again.
        monitor.SetCustomRules(CustomAlertEngine.Build(new[] { Rule("cyno", regex: true) }, errors, clock.Read));
        Assert.Empty(monitor.CustomRulesSwitchedOff);
        monitor.SetCustomRules(null);
        Assert.Same(CustomAlertEngine.NoneSwitchedOff, monitor.CustomRulesSwitchedOff);

        // Another thread asks, over and over, while this one is the reader: 200 times fifty rules that go off two at
        // a time, each time in a new engine.
        var problems = new System.Collections.Concurrent.ConcurrentQueue<string>();
        using var asking = new System.Threading.ManualResetEventSlim();
        bool done = false;
        int asked = 0;
        var asker = new System.Threading.Thread(() =>
        {
            try
            {
                while (!System.Threading.Volatile.Read(ref done))
                {
                    var snapshot = monitor.CustomRulesSwitchedOff;
                    int count = 0;
                    foreach (var (type, word) in snapshot)
                    {
                        count++;
                        if (!type.StartsWith("custom:rule", StringComparison.Ordinal) || word != CustomAlertEngine.OffByAverage) problems.Enqueue($"{type}: {word}");
                    }
                    if (count != snapshot.Count || count > 50) problems.Enqueue($"a snapshot of {snapshot.Count} held {count}");
                    asked++;
                    asking.Set();
                }
            }
            catch (Exception ex) { problems.Enqueue(ex.GetType().Name); }
        });
        asker.Start();
        Assert.True(asking.Wait(TimeSpan.FromSeconds(30)), "the asking thread never ran");
        for (int round = 0; round < 200; round++)
        {
            var rules = CustomAlertEngine.Build(FiftyCheapRules(), errors, clock.Read)!;
            monitor.SetCustomRules(rules);
            for (int line = 0; line < 75; line++) Timed(rules, clock, CynoUp, Ms(41));
            Assert.Equal(50, monitor.CustomRulesSwitchedOff.Count);
        }
        System.Threading.Volatile.Write(ref done, true);
        Assert.True(asker.Join(TimeSpan.FromSeconds(30)), "the asking thread never ended");
        Assert.Empty(problems);
        Assert.True(asked > 0);

        // The property is one read of the engine the reader holds, made the way another thread may make it; nothing
        // else in the monitor names it, so no line, read or scan does anything for it.
        var code = File.ReadAllText(RepoPaths.File("Services", "LogMonitorService.cs")).Replace("\r\n", "\n");
        Assert.Contains("    public IReadOnlyDictionary<string, string> CustomRulesSwitchedOff =>\n        Volatile.Read(ref _customRules)?.SwitchedOff ?? CustomAlertEngine.NoneSwitchedOff;\n", code);
        Assert.Single(Regex.Matches(code, "CustomRulesSwitchedOff"));
        Assert.Single(Regex.Matches(code, @"\bSwitchedOff\b"));
    }

    // ── a pattern is built once (T5-m7) ──

    [Fact]
    public void APattern_IsBuiltOnce_WhoeverAsksForIt()
    {
        string unique = Guid.NewGuid().ToString("N");                        // patterns no other test has asked for
        var rule = Rule(@"cyno\s+" + unique, regex: true);
        CustomRulePatterns.Clear();                                          // or what other tests left could fill the 256 on the way
        int before = CustomRulePatterns.Built;
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(CustomRuleProblem.None, CustomRuleCheck.Problem(rule));
            Assert.Equal(CustomRuleTestOutcome.NoMatch, CustomAlertEngine.Test(rule, "nothing").Outcome);
            Assert.NotNull(CustomAlertEngine.Build(new[] { rule }, Errors()));
            Assert.NotNull(CustomRuleMatcher.Create(rule));
        }
        Assert.Equal(before + 1, CustomRulePatterns.Built);

        rule.CaseSensitive = true;                                           // another regular expression
        Assert.Equal(CustomRuleProblem.None, CustomRuleCheck.Problem(rule));
        Assert.NotNull(CustomAlertEngine.Build(new[] { rule }, Errors()));
        Assert.Equal(before + 2, CustomRulePatterns.Built);

        var plain = Rule("(" + unique);                                      // plain text is no pattern: nothing is built
        Assert.Equal(CustomRuleProblem.None, CustomRuleCheck.Problem(plain));
        Assert.NotNull(CustomAlertEngine.Build(new[] { plain }, Errors()));
        Assert.Equal(before + 2, CustomRulePatterns.Built);

        var broken = Rule("(" + unique, regex: true);                        // one .NET can't read is tried once, and the answer kept
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(CustomRuleProblem.PatternInvalid, CustomRuleCheck.Problem(broken));
            Assert.Equal(CustomRuleProblem.PatternInvalid, CustomAlertEngine.Test(broken, "nothing").Problem);
            Assert.Null(CustomAlertEngine.Build(new[] { broken }, Errors()));
            Assert.Null(CustomRuleMatcher.Create(broken));
        }
        Assert.Equal(before + 3, CustomRulePatterns.Built);
    }

    [Fact]
    public void NoMoreThan256PatternsAreKept()
    {
        string unique = Guid.NewGuid().ToString("N");
        CustomRulePatterns.Clear();
        var first = CustomRulePatterns.Get("a" + unique, false);
        for (int i = 1; i < CustomRulePatterns.MaxKept; i++) CustomRulePatterns.Get(unique + i, false);
        int before = CustomRulePatterns.Built;
        Assert.Same(first, CustomRulePatterns.Get("a" + unique, false));     // 256 patterns, and every one is kept
        Assert.Same(CustomRulePatterns.Get(unique + 255, false), CustomRulePatterns.Get(unique + 255, false));
        Assert.Equal(before, CustomRulePatterns.Built);

        CustomRulePatterns.Get(unique + "one more", false);                  // the 257th: all are dropped to make room
        Assert.Equal(before + 1, CustomRulePatterns.Built);
        Assert.NotSame(first, CustomRulePatterns.Get("a" + unique, false));  // and built again when they are asked for
        Assert.Equal(before + 2, CustomRulePatterns.Built);
        Assert.Equal(256, CustomRulePatterns.MaxKept);

        CustomRulePatterns.Clear();                                          // forgets them all
        Assert.NotNull(CustomRulePatterns.Get(unique + "one more", false));
        Assert.Equal(before + 3, CustomRulePatterns.Built);
    }

    /// <summary>The settings window's thread and whoever builds the engine ask at the same time. A thread that the PC
    /// kept waiting for 50 ms in the middle of a match has that match given up by .NET: that says nothing about the
    /// patterns that are kept, and is no failure here (N2).</summary>
    [Fact]
    public void ThePatterns_CanBeAskedForBySeveralThreadsAtOnce()
    {
        string unique = Guid.NewGuid().ToString("N");
        var failures = new System.Collections.Concurrent.ConcurrentQueue<Exception>();
        Parallel.For(0, 8, _ =>
        {
            try
            {
                for (int i = 0; i < 3000; i++)
                {
                    string pattern = unique + i % 300;                       // 600 patterns in turn: more than are kept
                    var regex = CustomRulePatterns.Get(pattern, i % 2 == 0)!;
                    bool matches;
                    try { matches = regex.IsMatch("x" + pattern); }
                    catch (RegexMatchTimeoutException) { matches = true; }   // a busy PC: nothing was said about the pattern
                    if (!matches || regex.ToString() != pattern) throw new InvalidOperationException("another pattern's regular expression");
                    if (CustomRulePatterns.Get("(" + pattern, false) != null) throw new InvalidOperationException("a broken pattern was read");
                }
            }
            catch (Exception ex) { failures.Enqueue(ex); }
        });
        Assert.Empty(failures);
    }

    /// <summary>A pattern is kept as it is written. Two patterns that differ only in the case of a letter are two
    /// regular expressions: when the rule minds case ("Cyno" is not "cyno"), and also when it doesn't, because in a
    /// pattern a letter's case can be its meaning (\S is anything but a space, \s is a space).</summary>
    [Fact]
    public void PatternsThatDifferOnlyInCase_AreTwoRegularExpressions()
    {
        string unique = Guid.NewGuid().ToString("N");
        CustomRulePatterns.Clear();
        int before = CustomRulePatterns.Built;

        var upper = CustomRulePatterns.Get("Cyno" + unique, true)!;
        var lower = CustomRulePatterns.Get("cyno" + unique, true)!;
        Assert.NotSame(upper, lower);
        Assert.Equal(("Cyno" + unique, "cyno" + unique), (upper.ToString(), lower.ToString()));
        Assert.True(upper.IsMatch("a Cyno" + unique) && !upper.IsMatch("a cyno" + unique));
        Assert.True(lower.IsMatch("a cyno" + unique) && !lower.IsMatch("a Cyno" + unique));

        var notASpace = CustomRulePatterns.Get(@"\S" + unique, false)!;
        var aSpace = CustomRulePatterns.Get(@"\s" + unique, false)!;
        Assert.NotSame(notASpace, aSpace);
        Assert.True(notASpace.IsMatch("x" + unique) && !notASpace.IsMatch(" " + unique));
        Assert.True(aSpace.IsMatch(" " + unique) && !aSpace.IsMatch("x" + unique));
        Assert.Equal(before + 4, CustomRulePatterns.Built);

        // And through the engine: each of two such rules answers for its own spelling.
        var forUpper = Rule("Cyno", regex: true, id: "upper001");
        var forLower = Rule("cyno", regex: true, id: "lower001");
        forUpper.CaseSensitive = forLower.CaseSensitive = true;
        var engine = CustomAlertEngine.Build(new[] { forUpper, forLower }, Errors())!;
        Assert.Equal(new[] { "upper001" }, Ids(Game(engine, Stamp + "(notify) a Cyno is up")));
        Assert.Equal(new[] { "lower001" }, Ids(Game(engine, Stamp + "(notify) a cyno is up")));
    }

    // ── a rule that can't run for a reason outside its pattern (T9-m5) ──

    /// <summary>A rule on an eleventh channel is never read, whatever its pattern. Given the rules it is one of, the
    /// test says so instead of "Matches"; the page hands them in.</summary>
    [Fact]
    public void TheTest_SaysWhatKeepsARuleFromRunning_AlsoWhenItIsNotItsPattern()
    {
        var rules = Enumerable.Range(1, 11).Select(i => Rule("cyno", channel: "Channel " + i, id: $"chan{i:0000}")).ToList();
        const string line = Stamp + "Fixture Alpha > cyno up";

        var tenth = CustomAlertEngine.Test(rules[9], line, rules);
        Assert.Equal((CustomRuleTestOutcome.Matches, CustomRuleProblem.None), (tenth.Outcome, tenth.Problem));
        var eleventh = CustomAlertEngine.Test(rules[10], line, rules);
        Assert.Equal((CustomRuleTestOutcome.Broken, CustomRuleProblem.TooManyChannels, ""), (eleventh.Outcome, eleventh.Problem, eleventh.Seen));
        Assert.Equal(CustomRuleTestOutcome.Matches, CustomAlertEngine.Test(rules[10], line).Outcome);   // by itself it is a rule that could run

        var page = File.ReadAllText(RepoPaths.File("SettingsUi", "Pages", "Alerts", "CustomRulesEditor.cs"));
        Assert.Contains("CustomAlertEngine.Test(rule, pasted ?? \"\", Model.Rules)", page);
    }

    // ── which rules run, and for whom ──

    [Fact]
    public void WithNoRuleOnAndAbleToRun_ThereIsNoEngine()
    {
        Assert.Null(CustomAlertEngine.Build(Array.Empty<CustomAlertRule>(), Errors()));
        var off = Rule("cyno");
        off.Enabled = false;
        Assert.Null(CustomAlertEngine.Build(new[] { off, Rule("(", regex: true), Rule("") }, Errors()));
    }

    [Fact]
    public void AGameRule_ReadsGameLogs_AChatRule_ItsChannel()
    {
        var engine = CustomAlertEngine.Build(new[]
        {
            Rule("cyno", id: "game0001"), Rule("cyno", channel: "Fleet", id: "fleet001"), Rule("cyno", channel: "corp", id: "corp0001"),
        }, Errors())!;
        Assert.Equal(3, engine.Count);
        Assert.Equal(new[] { "Fleet", "corp" }, engine.Channels);
        Assert.True(engine.Reads("FLEET") && engine.Reads("Corp") && !engine.Reads("Local"));

        Assert.Equal(new[] { "game0001|(notify) cyno up" }, Game(engine, Stamp + "(notify) cyno up"));
        Assert.Equal(new[] { "fleet001|Fixture Alpha > cyno up" }, Chat(engine, Stamp + "Fixture Alpha > cyno up", "Fleet"));
        Assert.Equal(new[] { "corp0001|Fixture Alpha > cyno up" }, Chat(engine, Stamp + "Fixture Alpha > cyno up", "CORP"));
        Assert.Empty(Chat(engine, Stamp + "Fixture Alpha > cyno up", "Local"));
        // A chat rule never reads a game log, and a game rule never a chat line.
        Assert.Empty(Chat(engine, Stamp + "(notify) cyno up", "Fleet"));
    }

    [Fact]
    public void ARule_ReadsOnlyTheCharactersItNames()
    {
        var mine = Rule("cyno");
        mine.Characters = new List<string> { "Fixture Alpha", "golden delta" };
        var engine = CustomAlertEngine.Build(new[] { mine }, Errors())!;
        Assert.Single(Game(engine, Stamp + "(notify) cyno", "fixture alpha"));
        Assert.Single(Game(engine, Stamp + "(notify) cyno", "golden delta"));
        Assert.Empty(Game(engine, Stamp + "(notify) cyno", "Fixture Bravo Two"));
    }

    [Fact]
    public void AChatRule_SkipsWhatTheListenerWroteItself_UnlessToldNotTo()
    {
        var rule = Rule("cyno", channel: "Fleet");
        var engine = CustomAlertEngine.Build(new[] { rule }, Errors())!;
        Assert.Empty(Chat(engine, Stamp + "Fixture Listener > cyno up", listener: "Fixture Listener"));
        Assert.Empty(Chat(engine, Stamp + "fixture listener > cyno up", listener: "Fixture Listener"));
        Assert.Single(Chat(engine, Stamp + "Fixture Alpha > cyno up", listener: "Fixture Listener"));
        // The text of a message can't pass for its speaker: only the name before the first ">" counts.
        Assert.Single(Chat(engine, Stamp + "Fixture Alpha > Fixture Listener > cyno up", listener: "Fixture Listener"));

        rule.IgnoreOwn = false;
        engine = CustomAlertEngine.Build(new[] { rule }, Errors())!;
        Assert.Single(Chat(engine, Stamp + "Fixture Listener > cyno up", listener: "Fixture Listener"));
    }

    /// <summary>P67: the engine keeps no memory of lines. A rule with "one alert per line" still raises for every
    /// listener that hears the line, and hands the rule over with the setting, so the log monitor (which has all the
    /// listeners' logs) is the one place that drops the repeat.</summary>
    [Fact]
    public void ARuleWithOnce_StillRaisesForEveryListener_AndTheEngineKeepsTheSetting()
    {
        var rule = Rule("cyno", channel: "Fleet");
        rule.Once = true;
        var engine = CustomAlertEngine.Build(new[] { rule }, Errors())!;
        var raised = new List<bool>();
        foreach (var listener in new[] { "Fixture Listener", "Fixture Bravo Two" })
            engine.MatchChat(Stamp + "Fixture Alpha > cyno up", "Fleet", listener, (r, _) => raised.Add(r.Once));
        Assert.Equal(new[] { true, true }, raised);
        Assert.True(rule.Clone().Once);
        rule.Once = false;                                                   // an engine keeps its own copy of the rule
        raised.Clear();
        engine.MatchChat(Stamp + "Fixture Alpha > cyno up", "Fleet", "Fixture Listener", (r, _) => raised.Add(r.Once));
        Assert.Equal(new[] { true }, raised);
    }

    [Fact]
    public void OneLine_CanRaiseSeveralRules_EachOnce()
    {
        var engine = CustomAlertEngine.Build(new[] { Rule("cyno", id: "rule0001"), Rule("up", id: "rule0002"), Rule("nothing", id: "rule0003") }, Errors())!;
        Assert.Equal(new[] { "rule0001", "rule0002" }, Game(engine, Stamp + "(notify) cyno up, cyno up").Select(r => r.Split('|')[0]));
    }

    /// <summary>The engine keeps its own copy: a rule edited afterwards (the settings window's object) changes nothing
    /// until the rules are built again.</summary>
    [Fact]
    public void TheEngine_HoldsItsOwnCopyOfEachRule()
    {
        var rule = Rule("cyno");
        var engine = CustomAlertEngine.Build(new[] { rule }, Errors())!;
        rule.Pattern = "something else";
        rule.Characters.Add("Fixture Alpha");
        Assert.Single(Game(engine, Stamp + "(notify) cyno"));
    }

    // ── what can't be switched on ──

    [Fact]
    public void ARule_SaysWhatIsWrongWithIt()
    {
        CustomRuleProblem Of(Action<CustomAlertRule> change)
        {
            var rule = Rule("cyno", regex: true, channel: "Fleet");
            change(rule);
            return CustomRuleCheck.Problem(rule);
        }
        Assert.Equal(CustomRuleProblem.None, Of(_ => { }));
        Assert.Equal(CustomRuleProblem.NameEmpty, Of(r => r.Name = "  "));
        // T7-4: nor is a name of nothing that shows (a zero-width space, a mark that turns the text round, a line separator).
        Assert.Equal(CustomRuleProblem.NameEmpty, Of(r => r.Name = " " + (char)0x200B + (char)0x202E + (char)0x2028));
        Assert.Equal(CustomRuleProblem.None, Of(r => r.Name = (char)0x200B + "x"));
        Assert.Equal(CustomRuleProblem.PatternEmpty, Of(r => r.Pattern = ""));
        Assert.Equal(CustomRuleProblem.PatternTooLong, Of(r => r.Pattern = new string('a', CustomRules.MaxPattern + 1)));
        Assert.Equal(CustomRuleProblem.None, Of(r => r.Pattern = new string('a', CustomRules.MaxPattern)));
        Assert.Equal(CustomRuleProblem.PatternInvalid, Of(r => r.Pattern = "(unclosed"));
        Assert.Equal(CustomRuleProblem.PatternInvalid, Of(r => r.Pattern = "[a-"));
        Assert.Equal(CustomRuleProblem.None, Of(r => { r.Kind = CustomRules.KindText; r.Pattern = "(unclosed"; }));   // plain text can be anything
        Assert.Equal(CustomRuleProblem.KindUnknown, Of(r => r.Kind = "glob"));
        Assert.Equal(CustomRuleProblem.SourceUnknown, Of(r => r.Source = "voice"));
        Assert.Equal(CustomRuleProblem.ChannelEmpty, Of(r => r.Channel = " "));
        Assert.Equal(CustomRuleProblem.None, Of(r => { r.Source = CustomRules.SourceGame; r.Channel = ""; }));       // a game rule needs none
        Assert.Equal(CustomRuleProblem.SeverityUnknown, Of(r => r.Severity = "urgent"));
        foreach (var bad in new[] { "Fleet*", "Fle?t", @"..\Gamelogs\x", "a/b", "a:b", "a|b", "Fleet.", new string('c', CustomRules.MaxChannel + 1) })
            Assert.Equal(CustomRuleProblem.ChannelInvalid, Of(r => r.Channel = bad));
        Assert.Equal(CustomRuleProblem.None, Of(r => r.Channel = "My Intel - North (2)"));
    }

    [Fact]
    public void OnlyTenChatChannelsAreRead()
    {
        var rules = Enumerable.Range(1, 12).Select(i => Rule("cyno", channel: "Channel " + i, id: $"chan{i:0000}")).ToList();
        rules.Add(Rule("ping", channel: "channel 3", id: "chan0003b"));     // a second rule on a channel already read
        rules[1].Enabled = false;                                           // off, but it keeps its channel's place
        Assert.Equal(Enumerable.Range(1, 10).Select(i => "Channel " + i), CustomRuleCheck.ChannelsRead(rules));
        Assert.Equal(CustomRuleProblem.None, CustomRuleCheck.Problem(rules[9], rules));
        Assert.Equal(CustomRuleProblem.TooManyChannels, CustomRuleCheck.Problem(rules[10], rules));
        Assert.Equal(CustomRuleProblem.None, CustomRuleCheck.Problem(rules[12], rules));

        var engine = CustomAlertEngine.Build(rules, Errors())!;
        Assert.Equal(9, engine.Channels.Count);                              // ten read, one of them only by a rule that is off
        Assert.False(engine.Reads("Channel 11") || engine.Reads("Channel 2"));
        Assert.Equal(2, Chat(engine, Stamp + "Fixture Alpha > cyno ping", "Channel 3").Count);
    }

    /// <summary>M-1: Local is none of the ten. The log monitor reads Local's logs anyway, for the system, so a rule
    /// there costs no listing of the chat log folder; and the help says "ten channels beside Local". Ten channels
    /// and a rule on Local are all read, wherever among them the Local rule stands, and the store keeps all eleven
    /// rules switched on. An eleventh channel that is not Local is still one too many.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    [InlineData(10)]
    public void LocalIsNoneOfTheTenChannels(int whereTheLocalRuleStands)
    {
        var rules = Enumerable.Range(1, 10).Select(i => Rule("cyno", channel: "Channel " + i, id: $"chan{i:0000}")).ToList();
        rules.Insert(whereTheLocalRuleStands, Rule("cyno", channel: "local", id: "local001"));   // as a player may type it
        Assert.Equal(11, CustomRuleCheck.ChannelsRead(rules).Count);
        Assert.All(rules, r => Assert.Equal(CustomRuleProblem.None, CustomRuleCheck.Problem(r, rules)));

        var engine = CustomAlertEngine.Build(rules, Errors())!;
        Assert.Equal(11, engine.Count);
        Assert.True(engine.Reads(LogMonitorService.LocalChannel));
        const string said = Stamp + "Fixture Alpha > cyno up";
        Assert.Equal(new[] { "local001" }, Ids(Chat(engine, said, LogMonitorService.LocalChannel)));
        for (int i = 1; i <= 10; i++) Assert.Equal(new[] { $"chan{i:0000}" }, Ids(Chat(engine, said, "Channel " + i)));

        var store = new CustomAlertStore(_t.File("rules " + whereTheLocalRuleStands), Errors());
        Assert.True(store.Save(rules));
        Assert.Equal(11, store.Rules.Count(r => r.Enabled));

        // Ten is still ten: one channel more, and its rule can't run. The rules that could, still can.
        rules.Add(Rule("cyno", channel: "Channel 11", id: "chan0011"));
        Assert.Equal(CustomRuleProblem.TooManyChannels, CustomRuleCheck.Problem(rules[^1], rules));
        Assert.All(rules.Take(11), r => Assert.Equal(CustomRuleProblem.None, CustomRuleCheck.Problem(r, rules)));
        Assert.Equal(Enumerable.Range(1, 10).Select(i => "Channel " + i),
            CustomRuleCheck.ChannelsRead(rules).Where(c => !string.Equals(c, LogMonitorService.LocalChannel, StringComparison.OrdinalIgnoreCase)));
        Assert.Equal(11, CustomAlertEngine.Build(rules, Errors())!.Count);
    }

    [Fact]
    public void NoMoreThanFiftyRulesRun()
    {
        var rules = Enumerable.Range(0, 60).Select(i => Rule("cyno", id: $"rule{i:0000}")).ToList();
        Assert.Equal(CustomRules.MaxRules, CustomAlertEngine.Build(rules, Errors())!.Count);
    }

    // ── the Test box ──

    [Fact]
    public void TheTest_SaysMatchesNoMatchOrWhatIsWrong_AndWhatTheRuleSaw()
    {
        var rule = Rule("cloak deactivates");
        rule.Enabled = false;                                                // a rule needn't be on to be tried
        rule.Characters.Add("Nobody");                                       // and its character list isn't asked
        var hit = CustomAlertEngine.Test(rule, Stamp + "(notify) Your <b>cloak</b> deactivates");
        Assert.Equal((CustomRuleTestOutcome.Matches, "(notify) Your cloak deactivates", CustomRuleProblem.None), (hit.Outcome, hit.Seen, hit.Problem));
        Assert.True(hit.Took >= TimeSpan.Zero && hit.Took < TimeSpan.FromSeconds(1));
        Assert.Equal(CustomRuleTestOutcome.Matches, CustomAlertEngine.Test(rule, "Your cloak deactivates").Outcome);   // pasted from the game
        Assert.Equal(CustomRuleTestOutcome.NoMatch, CustomAlertEngine.Test(rule, "You are jammed").Outcome);
        Assert.Equal(CustomRuleTestOutcome.NotALine, CustomAlertEngine.Test(rule, "   ").Outcome);

        var chat = Rule("cyno", channel: "Fleet");
        Assert.Equal((CustomRuleTestOutcome.Matches, "Fixture Alpha > cyno up"),
            (CustomAlertEngine.Test(chat, Stamp + "Fixture Alpha > cyno up").Outcome, CustomAlertEngine.Test(chat, "Fixture Alpha > cyno up").Seen));
        Assert.Equal(CustomRuleTestOutcome.NotALine, CustomAlertEngine.Test(chat, "cyno up").Outcome);                 // no speaker: not a chat line

        var broken = CustomAlertEngine.Test(Rule("(unclosed", regex: true), "anything");
        Assert.Equal((CustomRuleTestOutcome.Broken, CustomRuleProblem.PatternInvalid), (broken.Outcome, broken.Problem));
        Assert.Equal(CustomRuleProblem.PatternEmpty, CustomAlertEngine.Test(Rule(""), "anything").Problem);

        var slow = CustomAlertEngine.Test(Rule(@"(?<!x)^(a+)+$", regex: true), new string('a', 60) + "!");
        Assert.Equal(CustomRuleTestOutcome.TimedOut, slow.Outcome);
        Assert.True(slow.Took >= TimeSpan.FromMilliseconds(30));
    }

    /// <summary>The Test box and the reader give the same text to the same matcher.</summary>
    [Theory]
    [InlineData("(notify) <b>Cyno</b>  field   lit", "cyno field")]
    [InlineData("(combat) <color=0xffcc0000><b>55</b> from Sansha's Minion", @"^\(combat\) \d+ from")]
    public void WhatTheTestSays_IsWhatTheReaderDoes(string body, string pattern)
    {
        var rule = Rule(pattern, regex: true);
        var test = CustomAlertEngine.Test(rule, Stamp + body);
        var read = Game(CustomAlertEngine.Build(new[] { rule }, Errors())!, Stamp + body);
        Assert.Equal(CustomRuleTestOutcome.Matches, test.Outcome);
        Assert.Equal(new[] { "ab12cd34|" + test.Seen }, read);
    }

    // ── the rules by alert type ──

    [Fact]
    public void ACustomAlertType_LeadsToItsRule()
    {
        var rule = Rule("cyno", name: "Cyno watch");
        Assert.Equal("custom:ab12cd34", rule.AlertType);
        Assert.True(CustomAlertTypes.IsCustom("custom:ab12cd34"));
        Assert.False(CustomAlertTypes.IsCustom("attack") || CustomAlertTypes.IsCustom(null) || CustomAlertTypes.IsCustom("Custom:x"));
        Assert.Null(CustomAlertTypes.Find("custom:ab12cd34"));              // nothing published yet

        var off = Rule("ping", name: "Off rule", id: "ef56ab78");
        off.Enabled = false;
        CustomAlertTypes.Publish(new[] { rule, off });
        Assert.Equal("Cyno watch", CustomAlertTypes.Find("custom:ab12cd34")!.Name);
        Assert.Equal("Off rule", CustomAlertTypes.Find("custom:ef56ab78")!.Name);   // a rule that is off still has its name
        Assert.Null(CustomAlertTypes.Find("custom:00000000"));
        Assert.Null(CustomAlertTypes.Find("attack"));
        Assert.Null(CustomAlertTypes.Find(null));

        rule.Name = "Changed afterwards";                                    // what was published is a copy
        Assert.Equal("Cyno watch", CustomAlertTypes.Find("custom:ab12cd34")!.Name);
        CustomAlertTypes.Publish(Array.Empty<CustomAlertRule>());
        Assert.Null(CustomAlertTypes.Find("custom:ab12cd34"));
    }
}
