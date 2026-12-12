using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #4: "Capacitor neutralized" and "Jammed", two events read from the two (combat) lines of a real
/// English log that the fixtures hold (shapes combat.neut.in and combat.jammed). Both are off until switched on. The
/// lines of the fixtures are real wording with pool names; every other line here is built from the real shape with
/// one thing changed, and is invented where it says so (no real log was at hand for a player as the source, for a
/// nosferatu or for the player's own neutralizer).</summary>
public class EwarEventsTests
{
    private static readonly string[] Languages = { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" };

    private static Dictionary<string, bool> BothOn => new() { [EwarLines.Neutralized] = true, [EwarLines.Jammed] = true };

    private static string Stamp => $"[ {LogFixtures.Timestamp} ] ";

    private static GoldenLog Log(bool pveMode, Dictionary<string, bool>? on)
    {
        var golden = new GoldenLog(pveMode);
        if (on != null) golden.Monitor.SetEnabledAlertTypes(on);
        return golden;
    }

    /// <summary>The fixtures' own line of a shape: real wording, pool names.</summary>
    private static string Real(string shape) => LogFixtures.English.First(l => l.Shape == shape).Line;

    private static string Shape(string id) => LogFixtures.Shapes.Single(s => s.Id == id).Template.Replace("{ts}", LogFixtures.Timestamp);

    private const string NpcInNeut = "<b><color=0xffffffff>{npc}</b>";
    private const string NpcInJam = "<color=0xffffffff><b>{npc}</b>";

    /// <summary>The real neutralizer line with another amount and another source.</summary>
    private static string Neut(string amount, string source) =>
        Shape("combat.neut.in").Replace("{n}", amount).Replace(NpcInNeut, source).Replace("{module}", LogFixtures.Pool["module"][5]);

    /// <summary>The real jam line with another source.</summary>
    private static string Jam(string source) =>
        Shape("combat.jammed").Replace(NpcInJam, source).Replace("{module}", LogFixtures.Pool["module"][5]);

    /// <summary>A source as the line names it. An NPC is the real shape's. A player is INVENTED: the name, ticker and
    /// ship type in the markup that real repair and tackle lines give a player; "bare" is a player whose label shows
    /// the name alone, as an overview without tickers and ship types names one; "noticker" is a player whose label
    /// shows the name and the ship type, and no ticker.</summary>
    private static string Source(string kind, bool jam)
    {
        string bare = $"<font size=12><color=0xFFFFFFFF><b>{LogFixtures.Pool["char"][0]}</b> </color></font>";
        string ship = $"<font size=12><color=0xFFFFFFFF><b>{LogFixtures.Pool["ship"][1]}</b></color></font>";
        string player = bare + $"<font size=12>[{LogFixtures.Pool["corp"][0]}]</font> " + ship;
        string name = kind switch { "npc" => LogFixtures.Pool["npc"][0], "player" => player, "bare" => bare, "noticker" => bare + ship, _ => "" };
        return jam ? $"<color=0xffffffff><b>{name}</b>" : $"<b><color=0xffffffff>{name}</b>";
    }

    private static string Show(IEnumerable<string> events) => "[" + string.Join(", ", events) + "]";

    // ── the real lines ───────────────────────────────────────────────────────

    /// <summary>Review Focus 5: with both events on, every line of the English fixtures raises what its shape says,
    /// and the two real shapes raise their event besides. Nothing else in 119 real-worded lines is taken for one of
    /// them. Both fixture lines name an NPC, so in PvE mode they raise nothing.</summary>
    [Fact]
    public void WithBothOn_EveryEnglishLineRaisesWhatItsShapeSays_AndOnlyTheTwoRealShapesRaiseTheNewEvents()
    {
        var theirs = new Dictionary<string, string> { ["combat.neut.in"] = "alert:neutralized:critical", ["combat.jammed"] = "alert:jammed:warning" };
        var shapes = LogFixtures.Shapes.ToDictionary(s => s.Id);
        var wrong = new List<string>();
        var raisedBy = new HashSet<string>();
        foreach (var entry in LogFixtures.English)
        {
            if (!shapes.TryGetValue(entry.Shape, out var shape)) continue;
            var slots = LogFixtures.Slots(shape.Template, entry.Line);
            if (slots == null) continue;
            foreach (bool pveMode in new[] { false, true })
            {
                var expected = LogFixtures.Resolve(shape.Expected(pveMode), slots).ToList();
                if (!pveMode && theirs.TryGetValue(shape.Id, out var alert))
                {
                    expected.Add(alert);
                    raisedBy.Add(shape.Id);
                }
                using var golden = Log(pveMode, BothOn);
                var raised = shape.Log == "chat" ? golden.Chat(entry.Line) : golden.Game(entry.Line);
                if (!expected.SequenceEqual(raised))
                    wrong.Add($"{shape.Id}{(pveMode ? " in PvE mode" : "")}: expected {LogFixtures.Hide(Show(expected), slots)}, raised {LogFixtures.Hide(Show(raised), slots)}");
            }
        }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong.Distinct()));
        Assert.Equal(new[] { "combat.jammed", "combat.neut.in" }, raisedBy.OrderBy(id => id, StringComparer.Ordinal));
    }

    [Fact]
    public void BothAreOff_UntilSwitchedOn_EachByItsOwnSwitch_AndASwitchIsFollowedWhileTheMonitorRuns()
    {
        var both = new[] { Real("combat.neut.in"), Real("combat.jammed") };
        foreach (var on in new Dictionary<string, bool>?[]
                 {
                     null, new(), new() { ["attack"] = true },
                     new() { [EwarLines.Neutralized] = false, [EwarLines.Jammed] = false },
                 })
        {
            using var off = Log(false, on);
            Assert.Empty(off.Game(both));
        }
        using (var neut = Log(false, new() { [EwarLines.Neutralized] = true }))
            Assert.Equal(new[] { "alert:neutralized:critical" }, neut.Game(both));
        using (var jam = Log(false, new() { [EwarLines.Jammed] = true }))
            Assert.Equal(new[] { "alert:jammed:warning" }, jam.Game(both));

        // A switch is followed while the monitor runs. Each event keeps quiet for a while after its alert (see "how
        // often" below), so that time passes between the steps.
        using var live = Log(false, BothOn);
        var clock = new ReaderClock(live);
        Assert.Equal(new[] { "alert:neutralized:critical", "alert:jammed:warning" }, live.Game(both));
        live.Monitor.SetEnabledAlertTypes(new Dictionary<string, bool> { [EwarLines.Jammed] = true });
        clock.Pass(EwarLines.QuietSeconds);
        Assert.Equal(new[] { "alert:jammed:warning" }, live.Game(both));
        live.Monitor.SetEnabledAlertTypes(new Dictionary<string, bool>());
        clock.Pass(EwarLines.QuietSeconds);
        Assert.Empty(live.Game(both));
        live.Monitor.SetEnabledAlertTypes(BothOn);
        Assert.Equal(new[] { "alert:neutralized:critical", "alert:jammed:warning" }, live.Game(both));
    }

    // ── how often: a neutralizer and a jam are states, not hits ──────────────
    //
    // Time passes for the reader's quiet times by a clock that is handed in (ReaderClock, LogMonitorService.AlertClock):
    // it stands still until a test moves it, so every answer here is exact, and the PC's own clock is never read.

    /// <summary>A game log of another character beside the GoldenLog's own, begun as a client begins one and taken
    /// on by the monitor. What the monitor raises from it comes back with " for 'name'" behind it.</summary>
    private static string LogOf(GoldenLog golden, string character)
    {
        var path = Path.Combine(golden.GameFolder, "20260101_000100_9900000002.txt");
        File.WriteAllText(path,
            "------------------------------------------------------------\r\n" +
            "  Gamelog\r\n" +
            $"  Listener: {character}\r\n" +
            "  Session Started: 2026.01.01 00:01:00\r\n" +
            "------------------------------------------------------------\r\n", new UTF8Encoding(false));
        Assert.Empty(golden.Poll());
        return path;
    }

    /// <summary>T9-M1: a neutralizer takes capacitor at every cycle of its module, and the log has a line each time;
    /// a jam is applied again when it ends. The player is told when it starts and then at most every
    /// EwarLines.QuietSeconds, for that character and that event: one small neutralizer for a minute is three
    /// alerts, not eleven. Another event on the same character and the same event on another character are not
    /// held by it. The quiet time of Settings is 0 here (GoldenLog: every line of every other event alerts).</summary>
    [Fact]
    public void ALineEverySixSeconds_IsOneAlertWhenItStarts_AndTheNextNotBeforeThirtySeconds_ForThatCharacterAndThatEvent()
    {
        Assert.Equal(30, EwarLines.QuietSeconds);
        const string other = "Fixture Bravo Two";
        string neut = Neut("12", Source("npc", jam: false)), jam = Jam(Source("npc", jam: true));
        using var golden = Log(false, BothOn);
        var clock = new ReaderClock(golden);
        var second = LogOf(golden, other);

        // The neutralizer is on the log's own character from the start, the jam from 12 s on, and a neutralizer is
        // on the other character from 18 s on: a line each, every six seconds.
        var told = new List<string>();
        for (int at = 0; at <= 60; at += 6)
        {
            if (at > 0) clock.Pass(6);
            if (at >= 18) File.AppendAllText(second, neut + "\r\n", new UTF8Encoding(false));
            var raised = at >= 12 ? golden.Game(neut, jam) : golden.Game(neut);
            if (raised.Count > 0) told.Add($"{at} s: {string.Join(", ", raised.OrderBy(e => e, StringComparer.Ordinal))}");
        }
        Assert.Equal(new[]
        {
            "0 s: alert:neutralized:critical",
            "12 s: alert:jammed:warning",
            $"18 s: alert:neutralized:critical for '{other}'",
            "30 s: alert:neutralized:critical",
            "42 s: alert:jammed:warning",
            $"48 s: alert:neutralized:critical for '{other}'",
            "60 s: alert:neutralized:critical",
        }, told);
    }

    /// <summary>The longer of the two counts: the events' own thirty seconds where the quiet time of Settings is
    /// shorter (5 s on a new install), and the quiet time of Settings where the player set a longer one. To the
    /// moment: silent a thousandth of a second before the time is over, told when it is.</summary>
    [Theory]
    [InlineData(0, 30)]
    [InlineData(5, 30)]
    [InlineData(30, 30)]
    [InlineData(36, 36)]
    [InlineData(60, 60)]
    public void TheQuietTimeOfSettings_CountsForTheTwoEvents_WhereItIsTheLonger(int ofSettings, int quiet)
    {
        string neut = Neut("12", Source("npc", jam: false)), jam = Jam(Source("npc", jam: true));
        using var golden = Log(false, BothOn);
        var clock = new ReaderClock(golden);
        golden.Monitor.SetCooldown(ofSettings);
        Assert.Equal(new[] { "alert:neutralized:critical", "alert:jammed:warning" }, golden.Game(neut, jam));
        clock.Pass(quiet - 6);
        Assert.Empty(golden.Game(neut, jam));
        clock.Pass(5.999);
        Assert.Empty(golden.Game(neut, jam));
        clock.Pass(0.001);
        Assert.Equal(new[] { "alert:neutralized:critical", "alert:jammed:warning" }, golden.Game(neut, jam));
    }

    /// <summary>With Quiet time per severity on, each event has the longer of its severity's time and its own:
    /// critical alerts set to "no quiet time" still leave thirty seconds between two alerts of a neutralizer.</summary>
    [Fact]
    public void WithAQuietTimePerSeverity_EachEventHasTheLongerOfItsSeveritysAndItsOwn()
    {
        string neut = Neut("12", Source("npc", jam: false)), jam = Jam(Source("npc", jam: true));
        using var golden = Log(false, BothOn);
        var clock = new ReaderClock(golden);
        golden.Monitor.SetSeverityCooldowns(new Dictionary<string, int> { ["critical"] = 0, ["warning"] = 120, ["info"] = 0 });
        Assert.Equal(new[] { "alert:neutralized:critical", "alert:jammed:warning" }, golden.Game(neut, jam));
        Assert.Empty(golden.Game(neut, jam));                                              // at once: both are held
        clock.Pass(24);
        Assert.Empty(golden.Game(neut, jam));
        clock.Pass(6);
        Assert.Equal(new[] { "alert:neutralized:critical" }, golden.Game(neut, jam));      // 30 s: the jam waits for its 120
        clock.Pass(84);
        Assert.Empty(golden.Game(jam));                                                    // 114 s
        clock.Pass(6);
        Assert.Equal(new[] { "alert:jammed:warning" }, golden.Game(jam));                  // 120 s
    }

    /// <summary>The raise itself, read from the source: the reader notes the moment of the event (which keeps it
    /// reading fast for a while) and hands the events' own quiet time to its raise. Nothing else of the reader's
    /// path is this feature's; WhileBothAreOff_... holds the rest.</summary>
    [Fact]
    public void TheReader_NotesTheEvent_AndRaisesItWithTheEventsOwnQuietTime()
    {
        var monitor = File.ReadAllText(RepoPaths.File("Services", "LogMonitorService.cs")).Replace("\r\n", "\n");
        int start = monitor.IndexOf("    private void EwarFromCombatLine(string line, string character)\n", StringComparison.Ordinal);
        Assert.True(start > 0, "the reader has no EwarFromCombatLine");
        var body = monitor[start..monitor.IndexOf("\n    }\n", start, StringComparison.Ordinal)];
        Assert.EndsWith("        int quiet = Math.Max(EwarLines.QuietSeconds, CooldownFor(type, severity, _severityCooldowns, _eventCooldowns, _defaultCooldownSeconds));\n"
            + "        _lastEventTime = Environment.TickCount64;\n"
            + "        TriggerAlert(character, type, severity, quiet);", body);
        Assert.Equal(1, body.Split("TriggerAlert(").Length - 1);
    }

    // ── who the source is (PvE mode) ─────────────────────────────────────────

    /// <summary>T9-M2 and RF-I2: in PvE mode a source that the line names without a corporation or alliance TICKER
    /// raises nothing. That is every NPC, and it is also a player whose label shows no ticker: the bare name, and
    /// the name with a ship type. The reader goes by the ticker's bracket alone here: in these two lines a ship
    /// type stands behind the name without a mark of its own, so it does not tell a player from an NPC. (The help,
    /// the PVE-mode card and the README said "without a ticker and without a ship type", which promised an alert
    /// for a player named with a ship type alone.) A player named with a ticker still raises its alert, and so does
    /// a source that can't be read. The player rows are built on an INVENTED line (see Source).</summary>
    [Theory]
    [InlineData(false, "npc", true)]
    [InlineData(true, "npc", false)]
    [InlineData(false, "player", true)]
    [InlineData(true, "player", true)]
    [InlineData(false, "bare", true)]
    [InlineData(true, "bare", false)]
    [InlineData(false, "noticker", true)]
    [InlineData(true, "noticker", false)]
    [InlineData(false, "", true)]
    [InlineData(true, "", true)]
    public void InPveMode_ASourceNamedWithoutATicker_RaisesNothing_WhoeverItIs_AlsoWhenItsShipTypeIsShown(bool pveMode, string source, bool alert)
    {
        Assert.Contains(NpcInNeut, Shape("combat.neut.in"));              // the two builders change what they think they change
        Assert.Contains(NpcInJam, Shape("combat.jammed"));
        using var golden = Log(pveMode, BothOn);
        Assert.Equal(alert ? new[] { "alert:neutralized:critical" } : Array.Empty<string>(), golden.Game(Neut("12", Source(source, jam: false))));
        Assert.Equal(alert ? new[] { "alert:jammed:warning" } : Array.Empty<string>(), golden.Game(Jam(Source(source, jam: true))));
    }

    [Fact]
    public void TheSource_IsReadWithoutItsModuleAndItsMarkup()
    {
        var shape = LogFixtures.Shapes.Single(s => s.Id == "combat.neut.in");
        var slots = LogFixtures.Slots(shape.Template, Real("combat.neut.in"))!;
        Assert.True(EwarLines.TryRead(Real("combat.neut.in"), EwarLines.NeutralizedBit, out var key, out var severity, out var source));
        Assert.Equal((EwarLines.Neutralized, "critical"), (key, severity));
        Assert.Equal(slots["npc"], EwarLines.SourceName(source));

        Assert.True(EwarLines.TryRead(Real("combat.jammed"), EwarLines.JammedBit, out key, out severity, out source));
        Assert.Equal((EwarLines.Jammed, "warning"), (key, severity));
        Assert.False(EwarLines.SourceName(source).Contains('<') || EwarLines.SourceName(source).Contains(" - "), "the source still holds markup or the module");

        // Each line is read only while its own event is on.
        Assert.False(EwarLines.TryRead(Real("combat.neut.in"), EwarLines.JammedBit, out _, out _, out _));
        Assert.False(EwarLines.TryRead(Real("combat.jammed"), EwarLines.NeutralizedBit, out _, out _, out _));
        Assert.False(EwarLines.TryRead(Real("combat.jammed"), 0, out _, out _, out _));

        // The invented player: name, ticker and ship type, which is how the log monitor knows a player.
        Assert.True(EwarLines.TryRead(Neut("12", Source("player", jam: false)), 3, out _, out _, out source));
        Assert.Equal($"{LogFixtures.Pool["char"][0]} [{LogFixtures.Pool["corp"][0]}] {LogFixtures.Pool["ship"][1]}", EwarLines.SourceName(source));
        Assert.Equal("", EwarLines.SourceName(default));

        // T9-M3, on invented sources. The module is what stands behind the LAST " - " in small type: a name that
        // holds such a piece itself keeps it. The marker is found in capitals too.
        Assert.Equal("Some Rat - Mark II", EwarLines.SourceName("<b>Some Rat<font size=10> - Mark II</font></b><font size=10> - Some Module</font>"));
        Assert.Equal("Some Rat", EwarLines.SourceName("<b>Some Rat</b><FONT SIZE=10> - Some Module</font>"));
        Assert.Equal("Some Rat", EwarLines.SourceName("<b>Some Rat</b>"));                           // no module at all
        // What is left of the markup is trimmed: a bare player label ends in a space, and a source of nothing but
        // white space is no name (it then counts as a player's, and the alert is raised).
        Assert.Equal("Fixture Alpha", EwarLines.SourceName("<font size=12><b>Fixture Alpha</b> </font><font size=10> - Some Module</font>"));
        Assert.Equal("", EwarLines.SourceName("<b> </b> <font size=10> - Some Module</font>"));
    }

    /// <summary>T9-M3: EVE writes its colour codes in capitals in some lines and in small letters in others, so the
    /// markup of the two lines is compared without regard to case: the opening of the neutralizer line, the phrase
    /// behind its amount, and the opening of the jam line. Each row is the real-shaped line with that piece in
    /// capitals, and still raises its event.</summary>
    [Theory]
    [InlineData("neut-opening", "<color=0xffe57f7f><b>")]
    [InlineData("neut-phrase", " GJ</b><color=0x77ffffff><font size=10> energy neutralized </font>")]
    [InlineData("jam-opening", "<color=0x77ffffff><font size=10>You're</font> <color=0xffffffff><b>jammed</b> <color=0x77ffffff><font size=10>by</font> ")]
    public void TheMarkupOfTheTwoLines_IsReadInCapitalsToo(string row, string piece)
    {
        bool isNeut = row.StartsWith("neut", StringComparison.Ordinal);
        string real = isNeut ? Neut("12", Source("npc", jam: false)) : Jam(Source("npc", jam: true));
        string line = real.Replace(piece, piece.ToUpperInvariant());
        Assert.True(line != real && line.Length == real.Length, $"row {row}: the piece is not in the line");
        var expected = new[] { isNeut ? "alert:neutralized:critical" : "alert:jammed:warning" };
        using var golden = Log(false, BothOn);
        var raised = golden.Game(line);
        Assert.True(expected.SequenceEqual(raised), $"row {row}: raised {Show(raised)}");
        Assert.True(EwarLines.TryRead(line, 3, out var key, out _, out _) && key == (isNeut ? EwarLines.Neutralized : EwarLines.Jammed), $"row {row}: not read");
    }

    /// <summary>T9-M3: TryRead asked directly, as any caller may. The reader asks it only about a line whose own tag
    /// it has read as (combat); a direct caller gets the same answer, because TryRead looks for the line's own tag
    /// itself: behind the bracket that closes the timestamp, exactly as EVE writes it.</summary>
    [Fact]
    public void AskedDirectly_OnlyALineWithItsOwnCombatTagBehindItsTimestamp_IsRead()
    {
        string neut = Neut("12", Source("npc", jam: false));
        string body = neut[(Stamp + "(combat) ").Length..];
        bool Read(string? line) => EwarLines.TryRead(line!, 3, out _, out _, out _);

        Assert.True(Read(neut));
        Assert.True(Read("   " + neut), "white space in front of the timestamp, which the reader's own tag reading allows too");
        Assert.False(Read(null));
        Assert.False(Read(""));
        Assert.False(Read("   "));
        Assert.False(Read("["), "a timestamp that never closes");
        Assert.False(Read("x ] (combat) " + body), "a bracket that closes no timestamp");
        Assert.False(Read(Stamp + "(COMBAT) " + body), "the tag is EVE's own and is compared exactly");
        Assert.False(Read(Stamp.TrimEnd() + "(combat) " + body), "no space between the timestamp and the tag");
        Assert.False(Read(Stamp + "(combat)" + body), "no space behind the tag");
        Assert.False(Read(Stamp + "(notify) " + body));
    }

    // ── what only looks like one of the two lines ────────────────────────────

    /// <summary>Only EVE's own line counts: its own (combat) tag, and directly behind it the opening of the real line
    /// with its markup and its colour. Every row is the real line with one thing changed, and raises neither event.</summary>
    [Theory]
    [InlineData("neut-in-another-colour")]          // by IDEAS #4 the player's own neutralizer on somebody else: INVENTED colour
    [InlineData("neut-without-markup")]
    [InlineData("neut-without-an-amount")]
    [InlineData("neut-amount-is-a-word")]
    [InlineData("neut-amount-too-long")]
    [InlineData("neut-amount-in-other-digits")]     // T9-M3: a full-width digit is no digit of an amount
    [InlineData("neut-drained")]                    // a nosferatu's wording by IDEAS #4: INVENTED line, not read
    [InlineData("neut-behind-other-text")]
    [InlineData("neut-in-a-notify-line")]
    [InlineData("neut-without-a-timestamp")]
    [InlineData("jam-without-markup")]
    [InlineData("jam-other-opening")]
    [InlineData("jam-behind-other-text")]
    [InlineData("jam-in-a-notify-line")]
    [InlineData("jam-without-a-timestamp")]
    public void ALineThatOnlyLooksLikeOne_RaisesNeither(string row)
    {
        string npc = LogFixtures.Pool["npc"][0];
        string neut = Neut("12", Source("npc", jam: false)), jam = Jam(Source("npc", jam: true));
        string neutBody = neut[(Stamp + "(combat) ").Length..], jamBody = jam[(Stamp + "(combat) ").Length..];
        Assert.StartsWith(Stamp + "(combat) ", neut);
        string line = row switch
        {
            "neut-in-another-colour" => neut.Replace("<color=0xffe57f7f>", "<color=0xff7fffff>"),
            "neut-without-markup" => Stamp + $"(combat) 12 GJ energy neutralized {npc} - x",
            "neut-without-an-amount" => Neut("", Source("npc", jam: false)),
            "neut-amount-is-a-word" => Neut("many", Source("npc", jam: false)),
            "neut-amount-too-long" => Neut(new string('1', EwarLines.MaxAmountLength + 1), Source("npc", jam: false)),
            "neut-amount-in-other-digits" => Neut("1" + (char)0xFF12, Source("npc", jam: false)),
            "neut-drained" => neut.Replace(" energy neutralized ", " energy drained to "),
            "neut-behind-other-text" => Stamp + "(combat) x " + neutBody,
            "neut-in-a-notify-line" => Stamp + "(notify) " + neutBody,
            "neut-without-a-timestamp" => "(combat) " + neutBody,
            "jam-without-markup" => Stamp + $"(combat) You're jammed by {npc}",
            "jam-other-opening" => jam.Replace("You're", "You are"),
            "jam-behind-other-text" => Stamp + "(combat) x " + jamBody,
            "jam-in-a-notify-line" => Stamp + "(notify) " + jamBody,
            _ => "(combat) " + jamBody,
        };
        Assert.NotEqual(row.StartsWith("neut", StringComparison.Ordinal) ? neut : jam, line);      // the row changed something
        foreach (bool pveMode in new[] { false, true })
        {
            using var golden = Log(pveMode, BothOn);
            var raised = golden.Game(line);
            Assert.True(raised.Count == 0, $"row {row}{(pveMode ? " in PvE mode" : "")}: raised {Show(raised)}");
            Assert.Equal(new[] { "alert:neutralized:critical", "alert:jammed:warning" }.Take(pveMode ? 0 : 2), golden.Game(neut, jam));   // and the reader reads on
        }
        Assert.False(EwarLines.TryRead(line, 3, out _, out _, out _));
    }

    /// <summary>A ship's name stands in the bubble line of whoever flies into its bubble, and another player chooses
    /// it. A ship named like the whole neutralizer line raises Warp scrambled, as every bubble does, and nothing else.</summary>
    [Fact]
    public void AShipNamedLikeTheLine_InABubbleLine_RaisesOnlyWarpScrambled()
    {
        string neut = Neut("12", Source("npc", jam: false));
        string body = neut[(Stamp + "(combat) ").Length..];
        using var golden = Log(false, BothOn);
        Assert.Equal(new[] { "alert:warp_scramble:critical" },
            golden.Game(Stamp + "(notify) You are within a warp disruption zone. Get 1,234 meters from Fixture Alpha's (combat) " + body + " to warp."));
    }

    [Theory]
    [InlineData("7")]
    [InlineData("1234567")]
    [InlineData("1,234")]
    [InlineData("12.5")]
    [InlineData("1.234,5")]
    public void TheAmount_IsDigits_WithOrWithoutSeparators(string amount)
    {
        using var golden = Log(false, BothOn);
        Assert.Equal(new[] { "alert:neutralized:critical" }, golden.Game(Neut(amount, Source("npc", jam: false))));
    }

    // ── the reader's path ────────────────────────────────────────────────────

    /// <summary>What a player who switches neither on pays: one read of one field for a combat line, before anything
    /// else of this feature. And the reading itself uses no pattern. Read from the source, because the cost of a
    /// line can't be measured here without loading the PC (see the plan's header).</summary>
    [Fact]
    public void WhileBothAreOff_ACombatLineCostsOneReadOfOneField_AndTheLinesAreReadWithoutAPattern()
    {
        var monitor = File.ReadAllText(RepoPaths.File("Services", "LogMonitorService.cs")).Replace("\r\n", "\n");
        Assert.Contains("    private volatile int _ewarOn;\n", monitor);
        Assert.Contains("            SkipCombat:\n"
            + "            if (_ewarOn != 0 && own == OwnTag.Combat) EwarFromCombatLine(line, character);\n"
            + "            ParseCombatLine(line, character);\n", monitor);
        Assert.Equal(2, monitor.Split("EwarFromCombatLine(").Length - 1);               // that call, and the method
        Assert.Equal(4, monitor.Split("_ewarOn").Length - 1);                           // the field, where it is set, the test, the read
        Assert.Contains("        _ewarOn = EwarLines.Bits(_enabledAlertTypes);\n", monitor);

        var lines = File.ReadAllText(RepoPaths.File("Services", "EwarLines.cs"));
        Assert.DoesNotContain("Regex", lines);
        Assert.DoesNotContain("Substring", lines);
        Assert.DoesNotContain("Split(", lines);
    }

    // ── the two events, wherever events are listed ───────────────────────────

    [Fact]
    public void TheTwoEvents_AreListedWithTheOthers_AndTheLogMonitorsTwelveAreAsTheyWere()
    {
        Assert.Equal(12, AlertEvents.All.Count);
        Assert.Equal(new[] { new AlertEventDef("neutralized", "critical", "combat"), new AlertEventDef("jammed", "warning", "combat"), new AlertEventDef("dps_high", "critical", "combat"), new AlertEventDef("reps_stopped", "critical", "combat"), new AlertEventDef("drones_returning", "info", "combat"), new AlertEventDef("logi_idle", "warning", "combat") }, AlertEvents.OptIn);
        Assert.True(AlertEvents.IsOptIn("neutralized") && AlertEvents.IsOptIn("jammed"));
        Assert.False(AlertEvents.IsOptIn("attack") || AlertEvents.IsOptIn(StragglerWatch.EventKey) || AlertEvents.IsOptIn("custom:ab12cd34"));
        Assert.Equal(new[]
        {
            "attack", "warp_scramble", "decloak", "neutralized", "jammed", "dps_high", "reps_stopped", "drones_returning", "logi_idle", "stopped_shooting", "fleet_invite", "convo_request", "follow_warp", "regroup",
            "system_change", "straggler", "mine_cargo_full", "mine_asteroid_depleted", "mine_crystal_broken", "mine_module_stopped",
            "client_memory",                        // IDEAS #45 added the second derived event
            "client_hung", "client_closed",         // IDEAS #22 added two derived events, Client not responding and Client closed unexpectedly
            "char_idle",                            // IDEAS #7 added the fifth derived event, Character idle
            "client_ready",                         // batch 13 added the sixth derived event, Client ready
        }, AlertEvents.Listed.Select(e => e.Key));
        Assert.Equal("neutralized", AlertEvents.Find("neutralized").Key);

        Assert.Equal(("Capacitor neutralized", "Jammed"), (AlertHub.EventDisplayName("neutralized"), AlertHub.EventDisplayName("jammed")));
        var en = TestStrings.English();
        Assert.Equal(("Capacitor neutralized", "Jammed"), (en["L.AlertEvt.neutralized"], en["L.AlertEvt.jammed"]));
        foreach (var language in Languages.Skip(1))
        {
            var strings = TestStrings.Load(language);
            Assert.False(string.IsNullOrWhiteSpace(strings["L.AlertEvt.neutralized"]) || string.IsNullOrWhiteSpace(strings["L.AlertEvt.jammed"]), language);
            Assert.NotEqual(strings["L.AlertEvt.neutralized"], strings["L.AlertEvt.jammed"]);
        }

        // The old settings window (the fallback) has a list of its own: its event rows and its sound rows read it.
        var old = File.ReadAllText(RepoPaths.File("Views", "SettingsWindow.Panels2.cs"));
        Assert.Contains("(@neutralized@,@Capacitor Neutralized@,@critical@,char.ConvertFromUtf32(0x1F534)), (@jammed@,@Jammed@,@warning@,char.ConvertFromUtf32(0x1F7E0)),".Replace('@', '"'), old);
        Assert.Contains("var isEnabled = SettingsUi.AlertFields.IsOn(S, evt.id);", old);
    }

    [Fact]
    public void BothAreOff_UntilSwitchedOn_ForTheSettingsWindow_TheLogMonitor_TheRepeats_AndAGroup()
    {
        var s = new AppSettings();
        foreach (var key in new[] { EwarLines.Neutralized, EwarLines.Jammed })
        {
            Assert.False(s.EnabledAlertTypes.ContainsKey(key));
            Assert.False(AlertFields.IsOn(s, key));
            Assert.False(AlertEscalation.EventOn(s, key));
            Assert.DoesNotContain(key, SettingsService.Canonical(new AppSettings()));      // no key in a new file, as in every older one
        }
        Assert.Equal(0, EwarLines.Bits(s.EnabledAlertTypes));
        Assert.Equal(0, EwarLines.Bits(null));
        // T9-M3: a key that is there and switched off is off, each by itself (the reader then reads no line for it).
        Assert.Equal(0, EwarLines.Bits(new Dictionary<string, bool> { [EwarLines.Neutralized] = false, [EwarLines.Jammed] = false }));
        Assert.Equal(EwarLines.JammedBit, EwarLines.Bits(new Dictionary<string, bool> { [EwarLines.Neutralized] = false, [EwarLines.Jammed] = true }));
        Assert.Equal(EwarLines.NeutralizedBit, EwarLines.Bits(new Dictionary<string, bool> { [EwarLines.Neutralized] = true, [EwarLines.Jammed] = false }));
        Assert.True(AlertFields.IsOn(s, "regroup"));                                       // every other event reads as before

        AlertFields.SetOn(s, EwarLines.Jammed, true);
        Assert.True(AlertFields.IsOn(s, EwarLines.Jammed) && AlertEscalation.EventOn(s, EwarLines.Jammed));
        Assert.Equal(EwarLines.JammedBit, EwarLines.Bits(s.EnabledAlertTypes));
        AlertFields.SetOn(s, EwarLines.Neutralized, true);
        Assert.Equal(EwarLines.NeutralizedBit | EwarLines.JammedBit, EwarLines.Bits(s.EnabledAlertTypes));
        AlertFields.SetOn(s, EwarLines.Jammed, false);
        Assert.Equal(EwarLines.NeutralizedBit, EwarLines.Bits(s.EnabledAlertTypes));

        // IDEAS #31: a group switches one on for its members while it is off for everyone. The log monitor is then
        // told to read the line, and the gate lets the alert through for the members only.
        var g = new AppSettings();
        g.ThumbnailGroups.Add(new ThumbnailGroup { Name = "Pack", Color = "#00FF00", Members = new List<string> { "Fixture Alpha" } });
        Assert.Null(AlertProfiles.MonitorSet(g));
        g.GroupAlertProfiles = GroupAlertChoices.Set("", "Pack", EwarLines.Neutralized, true);
        Assert.Equal(EwarLines.NeutralizedBit, EwarLines.Bits(AlertProfiles.MonitorSet(g)));
        var gate = new AlertProfiles();
        gate.Publish(g);
        Assert.True(gate.IsOn("Fixture Alpha", EwarLines.Neutralized));
        Assert.False(gate.IsOn("Fixture Delta", EwarLines.Neutralized));
        Assert.False(gate.IsOn("Fixture Alpha", EwarLines.Jammed));
    }

    /// <summary>From the log line to what the player gets: an alert like any other, by its key and its severity.</summary>
    [Fact]
    public void FromTheLine_ThroughTheDispatcher_ItIsAnAlertLikeAnyOther()
    {
        var done = new List<string>();
        var targets = new AlertTargets
        {
            ActiveCharacters = () => new[] { GoldenLog.Listener },
            Flash = (who, severity, type) => done.Add($"flash:{severity}:{type}"),
            Badge = (who, severity, type) => done.Add("badge"),
            Unseen = (who, type, severity) => done.Add("unseen"),
            Toast = (who, type, severity, _) => done.Add("toast"),
            Sound = (who, type, severity) => done.Add($"sound:{type}"),
        };
        var s = new AppSettings { AlertHubEnabled = true };
        s.SeverityTrayNotify["critical"] = true;
        var outcomes = new List<AlertOutcome>();
        using var golden = Log(false, BothOn);
        golden.Monitor.AlertTriggered += (who, type, severity) => outcomes.Add(AlertDispatcher.Dispatch(s, targets, who, type, severity));
        golden.Game(Real("combat.neut.in"));
        Assert.Equal(new[] { AlertOutcome.Shown }, outcomes);
        Assert.Equal(new[] { "flash:critical:neutralized", "unseen", "badge", "toast", "sound:neutralized" }, done);
        Assert.Equal(GoldenLog.Listener + " · Capacitor neutralized", AlertHubVisuals.ToastText(GoldenLog.Listener, "neutralized", "Jita").Item1);
    }

    /// <summary>What a player must know before relying on them stands on the page, under the table, whether or not
    /// they are on (a line can't follow a switch inside the table), and in the help: off until switched on, and read
    /// from an English game client only. Every language names both events as its event table does.</summary>
    [Fact]
    public void TheLineUnderTheTable_AndTheHelp_NameBothEvents_InEveryLanguage()
    {
        var note = SettingsRegistry.Items.OfType<InfoItem>().Single(i => i.Id == "alerts.events.ewarNote");
        Assert.Null(note.ShowIf);
        Assert.Equal(AlertsPages.EventsId, SettingsRegistry.PageOf(note.Id)!.Id);
        var topic = HelpTopics.ForSetting(note.Id)!;
        Assert.Equal("ewar", topic.Id);
        foreach (var language in Languages)
        {
            var strings = language == "en" ? TestStrings.English() : TestStrings.Load(language);
            foreach (var key in new[] { "L.AlertEvt.neutralized", "L.AlertEvt.jammed" })
            {
                Assert.True(strings[note.TextKey].Contains(strings[key], StringComparison.Ordinal), $"{language}: the line under the table does not name {key}");
                Assert.True(strings[topic.TitleKey].Contains(strings[key], StringComparison.Ordinal), $"{language}: the help's title does not name {key}");
                Assert.True(strings[topic.BodyKey].Contains("**" + strings[key] + "**", StringComparison.Ordinal), $"{language}: the help does not name {key} in bold");
            }
            Assert.True(strings[topic.BodyKey].Contains("**" + strings["L.S.alerts.events.pve"] + "**", StringComparison.Ordinal), $"{language}: the help does not name PVE mode as its card does");
        }
        Assert.Contains("English game client", TestStrings.English()[note.TextKey]);

        // T9-M3: the English help keeps saying which game client the two are read from and that a nosferatu is not
        // covered. Held by a key word each; the sentences are the owner's.
        var help = TestStrings.English()[topic.BodyKey];
        Assert.Contains("English", help);
        Assert.Contains("nosferatu", help, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>T9-M2: the help no longer says that in PvE mode "a player still does". RF-I2: and it no longer says
    /// that a player is silent only "without a ticker and without a ship type": the reader goes by the ticker, so a
    /// player whose line shows no corporation or alliance ticker is not told, ship type or not. Each language lost
    /// its own words for the old promise and no longer names the ship type in this help; and the help and the
    /// PVE-mode card (which said "players still do" and nothing more) both name the ticker, by each language's own
    /// word for it. Key words only: the sentences are the owner's.</summary>
    [Fact]
    public void InPveMode_TheHelpAndTheCard_SayThatAPlayerWithoutATickerIsNotTold_InEveryLanguage()
    {
        var topic = HelpTopics.ForSetting("alerts.events.ewarNote")!;
        var promised = new Dictionary<string, string>
        {
            ["en"] = "a player still does", ["zh"] = "玩家仍然会", ["ru"] = "игрок по-прежнему вызывает", ["de"] = "ein Spieler weiterhin",
            ["fr"] = "un joueur, si", ["es"] = "un jugador sí", ["ja"] = "プレイヤーによるものは発生します", ["ko"] = "플레이어가 하면 생겨요",
            ["it"] = "un giocatore sì",
        };
        var ticker = new Dictionary<string, string>
        {
            ["en"] = "ticker", ["zh"] = "代号", ["ru"] = "тикер", ["de"] = "Kürzel", ["fr"] = "ticker", ["es"] = "ticker", ["ja"] = "ティッカー",
            ["ko"] = "티커", ["it"] = "ticker",
        };
        var shipType = new Dictionary<string, string>
        {
            ["en"] = "ship type", ["zh"] = "舰船类型", ["ru"] = "типа корабля", ["de"] = "Schiffstyp", ["fr"] = "type de vaisseau", ["es"] = "tipo de nave",
            ["ja"] = "艦種", ["ko"] = "함선 종류", ["it"] = "tipo di nave",
        };
        foreach (var words in new[] { promised, ticker, shipType })
            Assert.Equal(Languages.OrderBy(l => l, StringComparer.Ordinal), words.Keys.OrderBy(l => l, StringComparer.Ordinal));
        foreach (var language in Languages)
        {
            var strings = language == "en" ? TestStrings.English() : TestStrings.Load(language);
            var body = strings[topic.BodyKey];
            Assert.False(body.Contains(promised[language], StringComparison.Ordinal), $"{language}: the help still says that a player is told in PvE mode");
            Assert.True(body.Contains(ticker[language], StringComparison.Ordinal), $"{language}: the help does not name the ticker");
            Assert.False(body.Contains(shipType[language], StringComparison.Ordinal), $"{language}: the help still names the ship type, which the reader does not go by");
            var card = strings["L.S.alerts.events.pve.Desc"];
            Assert.True(card.Contains(ticker[language], StringComparison.Ordinal), $"{language}: the PVE-mode card does not say that a player without a ticker is not told");
            Assert.False(card.Contains(shipType[language], StringComparison.Ordinal), $"{language}: the PVE-mode card names the ship type");
        }
    }

    /// <summary>Round F's concern: the quiet-time card said "0 = never quiet", and for the two events that is not
    /// so: they keep their own seconds whatever the card is set to. The card says so in every language: it names
    /// both events as the event table does, and gives the reader's own number.</summary>
    [Fact]
    public void TheQuietTimeCard_SaysThatTheTwoEventsKeepTheirOwnSeconds_InEveryLanguage()
    {
        string seconds = EwarLines.QuietSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal("alerts.events.repeatWait", SettingsRegistry.Settings.Single(d => d.Binds.Contains("AppSettings.AlertCooldown")).Id);
        foreach (var language in Languages)
        {
            var strings = language == "en" ? TestStrings.English() : TestStrings.Load(language);
            var card = strings["L.S.alerts.events.repeatWait.Desc"];
            foreach (var key in new[] { "L.AlertEvt.neutralized", "L.AlertEvt.jammed" })
                Assert.True(card.Contains(strings[key], StringComparison.Ordinal), $"{language}: the quiet-time card does not name {key}");
            Assert.True(System.Text.RegularExpressions.Regex.IsMatch(card, $@"(?<!\d){seconds}(?!\d)"), $"{language}: the quiet-time card does not give the {seconds} seconds");
        }
    }

    /// <summary>The help says how often an alert comes: once when it starts, then at most every
    /// EwarLines.QuietSeconds. The number is the reader's own, in every language; the sentence is the owner's.</summary>
    [Fact]
    public void TheHelp_GivesTheSecondsBetweenTwoAlerts_AsTheReaderHasThem_InEveryLanguage()
    {
        var topic = HelpTopics.ForSetting("alerts.events.ewarNote")!;
        string seconds = EwarLines.QuietSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
        foreach (var language in Languages)
        {
            var body = (language == "en" ? TestStrings.English() : TestStrings.Load(language))[topic.BodyKey];
            Assert.True(System.Text.RegularExpressions.Regex.IsMatch(body, $@"(?<!\d){seconds}(?!\d)"), $"{language}: the help does not give the {seconds} seconds");
        }
    }

    // ── Plan 40 (Task 1): the jam clock behind the live-state reply's j= line ──

    private static long JamLeft(GoldenLog golden) => golden.Monitor.JamRemainingMs(GoldenLog.Listener);

    [Fact]
    public void JamClock_StartsAtTwentySecondsWhenTheLineArrives_AndRunsDownToZero()
    {
        string jam = Jam(Source("npc", jam: true));
        using var golden = Log(false, BothOn);
        var clock = new ReaderClock(golden);
        Assert.Equal(0, JamLeft(golden));                                  // never jammed
        golden.Game(jam);
        Assert.Equal(20000, JamLeft(golden));
        clock.Pass(5);
        Assert.Equal(15000, JamLeft(golden));
        clock.Pass(14.999);
        Assert.Equal(1, JamLeft(golden));                                  // the last millisecond
        clock.Pass(0.001);
        Assert.Equal(0, JamLeft(golden));                                  // exactly twenty seconds: over
        clock.Pass(60);
        Assert.Equal(0, JamLeft(golden));
    }

    [Fact]
    public void JamClock_EveryNewJamLineRestartsTheTwentySeconds_EvenWhileTheAlertIsInItsQuietTime()
    {
        string jam = Jam(Source("npc", jam: true));
        using var golden = Log(false, BothOn);
        var clock = new ReaderClock(golden);
        Assert.Equal(new[] { "alert:jammed:warning" }, golden.Game(jam));
        clock.Pass(12);
        Assert.Empty(golden.Game(jam));                                    // 12 s: held by the event's 30 s quiet time, no alert
        Assert.Equal(20000, JamLeft(golden));                              // but the clock restarted
        clock.Pass(8);
        Assert.Equal(12000, JamLeft(golden));                              // counted from the second line, not the first
    }

    [Fact]
    public void JamClock_OnlyWhileTheJammedEventIsOn_AndOnlyForAJamLine()
    {
        string jam = Jam(Source("npc", jam: true)), neut = Neut("12", Source("npc", jam: false));
        foreach (var on in new Dictionary<string, bool>?[] { null, new() { [EwarLines.Neutralized] = true }, new() { [EwarLines.Jammed] = false } })
        {
            using var golden = Log(false, on);
            golden.Game(jam);
            Assert.Equal(0, JamLeft(golden));                              // the Jammed event is off: the line is not read at all
        }
        using var jamOnly = Log(false, new Dictionary<string, bool> { [EwarLines.Jammed] = true });
        _ = new ReaderClock(jamOnly);
        jamOnly.Game(neut);
        Assert.Equal(0, JamLeft(jamOnly));                                 // a neutralizer line is no jam
        jamOnly.Game(jam);
        Assert.Equal(20000, JamLeft(jamOnly));
    }

    [Fact]
    public void JamClock_IsPerCharacter_AndAsksWithoutCase()
    {
        using var golden = Log(false, BothOn);
        _ = new ReaderClock(golden);
        golden.Game(Jam(Source("npc", jam: true)));
        Assert.Equal(20000, golden.Monitor.JamRemainingMs(GoldenLog.Listener.ToUpperInvariant()));
        Assert.Equal(0, golden.Monitor.JamRemainingMs("Fixture Somebody Else"));
        Assert.Equal(0, golden.Monitor.JamRemainingMs(""));
    }

    /// <summary>The clock is the reader's UTC clock. If the PC's clock is set back, a jam that now lies in the future is over, so a
    /// clock can never be shown for longer than 20 s.</summary>
    [Fact]
    public void JamClock_AClockSetBack_EndsTheJam()
    {
        using var golden = Log(false, BothOn);
        var clock = new ReaderClock(golden);
        golden.Game(Jam(Source("npc", jam: true)));
        clock.SetBy(-3600);
        Assert.Equal(0, JamLeft(golden));
    }

    /// <summary>The clock starts only where the Jammed alert would be raised: in PvE mode an NPC's jam raises no alert, so it starts no
    /// clock either (a player's jam in PvE mode does).</summary>
    [Fact]
    public void JamClock_InPveMode_AnNpcsJamStartsNoClock_AsItRaisesNoAlert()
    {
        using var golden = Log(true, BothOn);
        _ = new ReaderClock(golden);
        Assert.Empty(golden.Game(Jam(Source("npc", jam: true))));
        Assert.Equal(0, JamLeft(golden));
        Assert.Equal(new[] { "alert:jammed:warning" }, golden.Game(Jam(Source("player", jam: true))));
        Assert.Equal(20000, JamLeft(golden));
    }

    /// <summary>A group that has Jammed off (IsOnFor) gets no alert and so no clock; one that has it on gets both.</summary>
    [Fact]
    public void JamClock_ForAGroupWithJammedOff_StartsNoClock()
    {
        string jam = Jam(Source("npc", jam: true));
        using var off = Log(false, BothOn);
        _ = new ReaderClock(off);
        off.Monitor.IsOnFor = (_, type) => type != EwarLines.Jammed;
        Assert.Empty(off.Game(jam));
        Assert.Equal(0, JamLeft(off));

        using var on = Log(false, BothOn);
        _ = new ReaderClock(on);
        on.Monitor.IsOnFor = (_, _) => true;
        Assert.Equal(new[] { "alert:jammed:warning" }, on.Game(jam));
        Assert.Equal(20000, JamLeft(on));
    }

    /// <summary>The quiet time is not part of the gate: with a group gate in place, a jam held by the quiet time still restarts the clock.</summary>
    [Fact]
    public void JamClock_WithAGroupGate_AJamInTheQuietTimeStillRestartsTheClock()
    {
        string jam = Jam(Source("npc", jam: true));
        using var golden = Log(false, BothOn);
        var clock = new ReaderClock(golden);
        golden.Monitor.IsOnFor = (_, _) => true;
        Assert.Equal(new[] { "alert:jammed:warning" }, golden.Game(jam));
        clock.Pass(12);
        Assert.Empty(golden.Game(jam));                                    // held by the 30 s quiet time
        Assert.Equal(20000, JamLeft(golden));                              // the clock restarted all the same
    }
}
