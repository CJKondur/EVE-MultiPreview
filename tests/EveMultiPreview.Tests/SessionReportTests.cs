using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using EveMultiPreview.Services;
using EveMultiPreview.Views;
using Button = System.Windows.Controls.Button;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #20 (Plan 23, Task 5): session reports from the stat logs. The reader on garbage, half-written and huge files,
/// the numbers (known sums, the gap rule), the folder reader on temp folders (a link, a missing folder, a locked file, the 30-day
/// window), the pure model, the window shown off-screen (streamer mask, the hint, the strip), and the tray and App wiring. Every
/// character is "Fixture ..."; every file is in a temp folder; nothing is logged with a name in it.</summary>
public class SessionReportTests : IDisposable
{
    private const string A = "Fixture Alpha", B = "Fixture Bravo";
    private static readonly DateOnly Today = new(2026, 10, 20);
    private static readonly DateTime T0 = new(2026, 10, 20, 12, 0, 0, DateTimeKind.Utc);

    private readonly TempDir _t = new();
    public void Dispose() => _t.Dispose();

    // ── helpers ──────────────────────────────────────────────

    private static string Line(DateTime time, string type, double amount) =>
        FormattableString.Invariant($"{time:O},{type},{amount:F0}");

    private static IReadOnlyList<StatRow> Parse(params string[] lines) =>
        StatLogReader.Parse(new StringReader(string.Join("\n", lines) + "\n"));

    private string WriteLog(string character, DateOnly day, params string[] lines)
    {
        var path = _t.File($"StatLog_{character}_{day:yyyy-MM-dd}.csv");
        File.WriteAllText(path, "Timestamp,Type,Amount\r\n" + string.Join("\r\n", lines) + "\r\n");
        return path;
    }

    private static StatRow Row(double minutes, StatKind kind = StatKind.Bounty, double amount = 1) =>
        new(T0.AddMinutes(minutes), kind, amount);

    private static IReadOnlyList<StatDay> DaysOf(IReadOnlyList<CharacterReport> report, string name) =>
        report.Single(r => r.Name == name).Days;

    /// <summary>A reader that never ends and counts what it served; it throws past a limit so a missing cap fails instead of hanging.</summary>
    private sealed class Endless : TextReader
    {
        private readonly string _unit;
        private int _at;
        public long Served;
        public Endless(string unit) => _unit = unit;
        public override int Read(char[] buffer, int index, int count)
        {
            if (Served > 400_000_000) throw new InvalidOperationException("read far past every cap");
            for (int i = 0; i < count; i++) buffer[index + i] = _unit[_at++ % _unit.Length];
            Served += count;
            return count;
        }
    }

    private sealed class Invariant : IDisposable
    {
        private readonly CultureInfo _before = CultureInfo.CurrentCulture;
        public Invariant() => CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        public void Dispose() => CultureInfo.CurrentCulture = _before;
    }

    private sealed class Mode : IDisposable
    {
        public bool On;
        public Mode(bool on = false) { StreamerMask.Reset(); On = on; StreamerMask.Follow(() => On); }
        public void Dispose() => StreamerMask.Reset();
    }

    // ── the reader ───────────────────────────────────────────

    [Fact]
    public void TheReader_KnowsEveryTypeTheWriterMakes()
    {
        var rows = Parse(
            Line(T0, "BOUNTY", 1500), Line(T0, "MINE_ORE", 40), Line(T0, "MINE_GAS", 3), Line(T0, "MINE_ICE", 2),
            Line(T0, "DMG_OUT", 200), Line(T0, "DMG_IN", 50),
            Line(T0, "REP_ARMOR_OUT", 1), Line(T0, "REP_ARMOR_IN", 2), Line(T0, "REP_SHIELD_OUT", 3), Line(T0, "REP_SHIELD_IN", 4),
            Line(T0, "REP_CAPACITOR_OUT", 5), Line(T0, "REP_CAP_IN", 6), Line(T0, "REP_HULL_OUT", 7), Line(T0, "REP_SOMETHING_IN", 8),
            Line(T0, "SOMETHING_ELSE", 9));
        Assert.Equal(new[]
        {
            StatKind.Bounty, StatKind.MineOre, StatKind.MineGas, StatKind.MineIce, StatKind.DamageOut, StatKind.DamageIn,
            StatKind.RepArmorOut, StatKind.RepArmorIn, StatKind.RepShieldOut, StatKind.RepShieldIn,
            StatKind.RepCapOut, StatKind.RepCapIn, StatKind.RepOtherOut, StatKind.RepOtherIn, StatKind.Other,
        }, rows.Select(r => r.Kind));
        Assert.Equal(1500, rows[0].Amount);
        Assert.Equal(T0, rows[0].TimeUtc);
        Assert.Equal(DateTimeKind.Utc, rows[0].TimeUtc.Kind);
        Assert.All(new[] { "REP_OUT", "REP_IN", "REP_", "REP__OUT" }, t =>
            Assert.True(StatLogReader.KindOf(t) is StatKind.Other or StatKind.RepOtherOut));      // a type with nothing between the parts never throws
    }

    [Fact]
    public void TheReader_SkipsTheHeader_AndEveryLineThatIsNotExactlyOneRow()
    {
        var good = Line(T0, "BOUNTY", 10);
        var rows = StatLogReader.Parse(new StringReader(string.Join("\r\n", new[]
        {
            "Timestamp,Type,Amount",                       // the header
            "",                                            // empty
            "this is not a log line",
            "2026-10-20T12:00:00.0000000Z,BOUNTY",         // two fields
            T0.ToString("O") + ",BOUNTY,1,2",              // four fields
            "yesterday,BOUNTY,5",                          // no timestamp
            "2026-10-20T12:00:00.0000000,BOUNTY,5",        // no zone: not what the writer wrote
            "2026-10-20T12:00:00.0000000+02:00,BOUNTY,5",  // another zone
            T0.ToString("O") + ",bounty,5",                // not the writer's capitals
            T0.ToString("O") + ",BOUNTY !,5",
            T0.ToString("O") + ",,5",                      // no type
            T0.ToString("O") + ",BOUNTY,-5",               // negative
            T0.ToString("O") + ",BOUNTY,NaN",
            T0.ToString("O") + ",BOUNTY,1e99",
            T0.ToString("O") + ",BOUNTY,99999999999999999999",
            T0.ToString("O") + ",BOUNTY,",                 // no amount
            T0.ToString("O") + "," + new string('A', 60) + ",5",   // a type too long
            good,                                          // the one good line
        }) + "\r\n"));
        Assert.Equal(new[] { 10d }, rows.Select(r => r.Amount));
    }

    [Fact]
    public void TheReader_DropsAHalfWrittenLastLine_AndTwoLinesRunTogether()
    {
        // A crash cut the last write short: "...,BOUNTY,12" could have been "...,BOUNTY,12000", so it is not counted.
        var cut = StatLogReader.Parse(new StringReader(Line(T0, "BOUNTY", 5) + "\n" + T0.AddMinutes(1).ToString("O") + ",BOUNTY,12"));
        Assert.Equal(new[] { 5d }, cut.Select(r => r.Amount));
        var ended = StatLogReader.Parse(new StringReader(Line(T0, "BOUNTY", 5) + "\n" + T0.AddMinutes(1).ToString("O") + ",BOUNTY,12\n"));
        Assert.Equal(new[] { 5d, 12d }, ended.Select(r => r.Amount));                       // the same line with its break is a row
        // After the crash the writer appends to the same file: the cut line and the next one are one line of four fields.
        var joined = Parse(T0.ToString("O") + ",BOU" + Line(T0.AddMinutes(1), "BOUNTY", 7), Line(T0.AddMinutes(2), "BOUNTY", 9));
        Assert.Equal(new[] { 9d }, joined.Select(r => r.Amount));
    }

    [Fact]
    public void TheReader_ReadsLinesWithEitherLineBreak_AndSkipsALineTooLongToBeOne()
    {
        var lf = StatLogReader.Parse(new StringReader(Line(T0, "BOUNTY", 1) + "\n" + Line(T0, "BOUNTY", 2) + "\n"));
        var crlf = StatLogReader.Parse(new StringReader(Line(T0, "BOUNTY", 1) + "\r\n" + Line(T0, "BOUNTY", 2) + "\r\n"));
        Assert.Equal(2, lf.Count);
        Assert.Equal(2, crlf.Count);
        var longLine = Line(T0, "BOUNTY", 3) + new string(' ', StatLogReader.MaxLineChars);
        Assert.Empty(Parse(longLine));
        Assert.Single(Parse(longLine, Line(T0, "BOUNTY", 4)));                              // and the next line is read as usual
    }

    [Fact]
    public void TheReader_ReadsAtMostAMillionLines_AndIgnoresTheRest()
    {
        var reader = new Endless(Line(T0, "BOUNTY", 1) + "\n");
        var rows = StatLogReader.Parse(reader);
        Assert.Equal(StatLogReader.MaxLines, rows.Count);
        Assert.True(reader.Served < StatLogReader.MaxChars, "it stopped on the line count");
    }

    [Fact]
    public void TheReader_StopsAtItsCharacterCap_OnAFileThatIsOneEndlessLine()
    {
        var reader = new Endless("x");
        Assert.Empty(StatLogReader.Parse(reader));
        Assert.True(reader.Served is >= StatLogReader.MaxChars and <= StatLogReader.MaxChars + 8192);
    }

    // ── the numbers ──────────────────────────────────────────

    [Fact]
    public void ADay_AddsUpEveryKind_WithKnownNumbers()
    {
        var day = StatReport.Summarise(Today, new[]
        {
            Row(0, StatKind.Bounty, 1000), Row(1, StatKind.Bounty, 500),
            Row(2, StatKind.MineOre, 400), Row(3, StatKind.MineGas, 30), Row(4, StatKind.MineIce, 7),
            Row(5, StatKind.DamageOut, 200), Row(6, StatKind.DamageOut, 100), Row(7, StatKind.DamageIn, 50),
            Row(8, StatKind.RepArmorOut, 1), Row(9, StatKind.RepShieldOut, 2), Row(10, StatKind.RepCapOut, 4), Row(11, StatKind.RepOtherOut, 8),
            Row(12, StatKind.RepArmorIn, 16), Row(13, StatKind.RepShieldIn, 32), Row(14, StatKind.RepCapIn, 64), Row(15, StatKind.RepOtherIn, 128),
            Row(16, StatKind.Other, 999),
        });
        Assert.Equal(Today, day.Day);
        Assert.Equal(1500, day.Bounty);
        Assert.Equal(437, day.Mined);                                   // ore, gas and ice, in units
        Assert.Equal(300, day.DamageOut);
        Assert.Equal(50, day.DamageIn);
        Assert.Equal(new RepTotals(1, 2, 4, 8), day.RepsOut);
        Assert.Equal(new RepTotals(16, 32, 64, 128), day.RepsIn);
        Assert.Equal(15, day.RepsOut.Total);
        Assert.Equal(240, day.RepsIn.Total);
        Assert.Equal(300, day.Value(StatMetric.DamageOut));
        Assert.Equal(437, day.Value(StatMetric.Mined));
        Assert.Equal(TimeSpan.FromMinutes(16), day.Active);              // a line a minute for sixteen minutes
    }

    [Fact]
    public void TheActiveSpan_IsTheSumOfGapsOfAtMostFiveMinutes()
    {
        // 0 -> 4:59 counts, 4:59 -> 9:59 is exactly five minutes and counts, 9:59 -> 15:00 is 5:01 and does not, 15:00 -> 15:30 counts.
        var rows = new[]
        {
            new StatRow(T0, StatKind.Bounty, 1), new StatRow(T0.AddSeconds(299), StatKind.Bounty, 1),
            new StatRow(T0.AddSeconds(599), StatKind.Bounty, 1), new StatRow(T0.AddSeconds(900), StatKind.Bounty, 1),
            new StatRow(T0.AddSeconds(930), StatKind.Bounty, 1),
        };
        Assert.Equal(TimeSpan.FromSeconds(299 + 300 + 30), StatReport.Summarise(Today, rows).Active);
        Assert.Equal(TimeSpan.FromMinutes(5), StatReport.ActiveGap);
        // Out of order in the file (the clock was set back): the gaps are taken in time order.
        Assert.Equal(TimeSpan.FromSeconds(299 + 300 + 30), StatReport.Summarise(Today, rows.Reverse().ToArray()).Active);
        // One line is no time; the same instant twice is no time; no line is no day.
        Assert.Equal(TimeSpan.Zero, StatReport.Summarise(Today, new[] { Row(0) }).Active);
        Assert.Equal(TimeSpan.Zero, StatReport.Summarise(Today, new[] { Row(0), Row(0) }).Active);
        Assert.Equal(TimeSpan.Zero, StatReport.Summarise(Today, Array.Empty<StatRow>()).Active);
        // Two silent hours between two bursts add nothing.
        Assert.Equal(TimeSpan.FromMinutes(2 + 3), StatReport.Summarise(Today, new[] { Row(0), Row(2), Row(122), Row(125) }).Active);
    }

    [Fact]
    public void Aggregate_GroupsByCharacterAndDay_FromTheFile_NotFromTheRows()
    {
        var onTheNextDay = new StatRow(T0.AddDays(1), StatKind.Bounty, 100);                 // a row stamped after midnight UTC...
        var report = StatReport.Aggregate(new[]
        {
            new StatLogFile(B, Today, new[] { Row(0, StatKind.Bounty, 7) }),
            new StatLogFile(A, Today, new[] { Row(0, StatKind.Bounty, 10), onTheNextDay }),         // ...is still the file's day
            new StatLogFile(A, Today.AddDays(-2), new[] { Row(0, StatKind.DamageOut, 3) }),
            new StatLogFile("fixture alpha", Today, new[] { Row(1, StatKind.Bounty, 5) }),         // the same character in another case: added in
            new StatLogFile("Fixture Empty", Today, Array.Empty<StatRow>()),                        // a file with no usable line makes no day
        });
        Assert.Equal(new[] { A, B }, report.Select(r => r.Name));                          // by name, first spelling kept
        var alpha = DaysOf(report, A);
        Assert.Equal(new[] { Today.AddDays(-2), Today }, alpha.Select(d => d.Day));       // oldest first
        Assert.Equal(115, alpha[1].Bounty);
        Assert.Equal(3, alpha[0].DamageOut);
        Assert.Equal(7, DaysOf(report, B).Single().Bounty);
    }

    // ── the folder ───────────────────────────────────────────

    [Theory]
    [InlineData("StatLog_Fixture Alpha_2026-10-20.csv", "Fixture Alpha", "2026-10-20")]
    [InlineData("statlog_Fixture Alpha_2026-10-20.CSV", "Fixture Alpha", "2026-10-20")]
    [InlineData("StatLog_Fixture_Under_2026-01-05.csv", "Fixture_Under", "2026-01-05")]        // an underscore stays: the writer's "_" can't be undone
    [InlineData("StatLog_O'Fixture-Two_2026-10-20.csv", "O'Fixture-Two", "2026-10-20")]
    public void ANameSaysTheCharacterAndTheDay(string file, string character, string day)
    {
        Assert.True(StatReportFolder.TryParseName(file, out var c, out var d));
        Assert.Equal(character, c);
        Assert.Equal(DateOnly.ParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture), d);
    }

    [Theory]
    [InlineData("StatLog__2026-10-20.csv")]
    [InlineData("StatLog_ _2026-10-20.csv")]
    [InlineData("StatLog_Fixture_2026-13-40.csv")]
    [InlineData("StatLog_Fixture_2026-10-20.csv.bak")]
    [InlineData("StatLog_Fixture_2026-10-20.csvx")]
    [InlineData("StatLog_Fixture.csv")]
    [InlineData("Other_Fixture_2026-10-20.csv")]
    [InlineData("")]
    public void ANameThatIsNotAStatLog_IsNotOne(string file) => Assert.False(StatReportFolder.TryParseName(file, out _, out _));

    [Fact]
    public void ANameOfOver100Characters_IsNotOne() =>
        Assert.False(StatReportFolder.TryParseName($"StatLog_{new string('a', 101)}_2026-10-20.csv", out _, out _));

    [Fact]
    public void TheFolder_ReportsTheLastThirtyDays_AndNothingOutsideThem()
    {
        WriteLog(A, Today, Line(T0, "BOUNTY", 100), Line(T0.AddMinutes(1), "BOUNTY", 50));
        WriteLog(A, Today.AddDays(-29), Line(T0, "BOUNTY", 7));                      // the 30th day: today and 29 back
        WriteLog(A, Today.AddDays(-30), Line(T0, "BOUNTY", 1000));                   // the 31st: out
        WriteLog(A, Today.AddDays(1), Line(T0, "BOUNTY", 1000));                     // a day that hasn't come: out
        WriteLog(B, Today.AddDays(-1), Line(T0, "DMG_OUT", 30));
        File.WriteAllText(_t.File("notes.csv"), Line(T0, "BOUNTY", 1000));            // not a stat log
        File.WriteAllText(_t.File("StatLog_Fixture Alpha_2026-10-20.csv.bak"), Line(T0, "BOUNTY", 1000));

        var report = StatReportFolder.Read(_t.Path, Today, 30);

        Assert.Equal(new[] { A, B }, report.Select(r => r.Name));
        Assert.Equal(new[] { Today.AddDays(-29), Today }, DaysOf(report, A).Select(d => d.Day));
        Assert.Equal(new[] { 7d, 150d }, DaysOf(report, A).Select(d => d.Bounty));
        Assert.Equal(30, DaysOf(report, B).Single().DamageOut);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-5, 1)]
    [InlineData(7, 7)]
    [InlineData(100, 30)]
    public void TheNumberOfDays_IsKeptBetweenOneAndThirty(int asked, int days)
    {
        foreach (var back in new[] { 0, 1, 6, 7, 29, 30 }) WriteLog(A, Today.AddDays(-back), Line(T0, "BOUNTY", 1));
        var read = StatReportFolder.Read(_t.Path, Today, asked);
        Assert.Equal(days == 30 ? 5 : days == 7 ? 3 : 1, DaysOf(read, A).Count);          // 0..29 back for 30 (5 files), 0..6 for 7 (3), today for 1
    }

    [Fact]
    public void ABlankMissingOrNotAFolder_GivesNothing_AndNeverThrows()
    {
        Assert.Empty(StatReportFolder.Read(null, Today, 30));
        Assert.Empty(StatReportFolder.Read("", Today, 30));
        Assert.Empty(StatReportFolder.Read("   ", Today, 30));
        Assert.Empty(StatReportFolder.Read(_t.File("does-not-exist"), Today, 30));
        var file = WriteLog(A, Today, Line(T0, "BOUNTY", 1));
        Assert.Empty(StatReportFolder.Read(file, Today, 30));                              // a file where a folder was set
        Assert.Empty(StatReportFolder.Read(_t.Path + "\0bad", Today, 30));                 // a path that can't exist
        Assert.Empty(StatReportFolder.Read(_t.Path, Today, 30, isLink: _ => throw new IOException("no")));   // whatever goes wrong
        Directory.CreateDirectory(_t.File("empty"));
        Assert.Empty(StatReportFolder.Read(_t.File("empty"), Today, 30));
    }

    [Fact]
    public void AFileOrAFolderThatIsALink_IsNotRead()
    {
        var linked = WriteLog(B, Today, Line(T0, "BOUNTY", 5));
        WriteLog(A, Today, Line(T0, "BOUNTY", 9));
        var report = StatReportFolder.Read(_t.Path, Today, 30, isLink: p => p == linked);
        Assert.Equal(new[] { A }, report.Select(r => r.Name));                             // Bravo's file is a link: skipped, Alpha's read
        Assert.Empty(StatReportFolder.Read(_t.Path, Today, 30, isLink: p => p == _t.Path)); // the folder itself is a link
    }

    [Fact]
    public void AFileInUseByAnotherProgram_IsSkipped_TheOthersAreRead()
    {
        var locked = WriteLog(B, Today, Line(T0, "BOUNTY", 5));
        WriteLog(A, Today, Line(T0, "BOUNTY", 9));
        using (new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Equal(new[] { A }, StatReportFolder.Read(_t.Path, Today, 30).Select(r => r.Name));
        Assert.Equal(new[] { A, B }, StatReportFolder.Read(_t.Path, Today, 30).Select(r => r.Name));   // free again
    }

    [Fact]
    public void AFileThatTheWriterStillHasOpen_IsRead()
    {
        // StatTrackerService appends to today's file all day: opening it for reading must share with a writer.
        var path = WriteLog(A, Today, Line(T0, "BOUNTY", 9));
        using var writer = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        Assert.Equal(9, DaysOf(StatReportFolder.Read(_t.Path, Today, 30), A).Single().Bounty);
    }

    [Fact]
    public void OnlyTheNewestFiles_AreReadWhenThereAreMoreThanTheLimit()
    {
        foreach (var back in new[] { 0, 1, 2 }) WriteLog(A, Today.AddDays(-back), Line(T0, "BOUNTY", 1));
        var report = StatReportFolder.Read(_t.Path, Today, 30, maxFiles: 2);
        Assert.Equal(new[] { Today.AddDays(-1), Today }, DaysOf(report, A).Select(d => d.Day));
    }

    [Fact]
    public void AGarbageFileAndAHugeLine_CostNoMemory_AndTheGoodLinesAfterThemAreRead()
    {
        var path = _t.File($"StatLog_{A}_{Today:yyyy-MM-dd}.csv");
        using (var w = new StreamWriter(path))
        {
            w.WriteLine("Timestamp,Type,Amount");
            w.WriteLine(Line(T0, "BOUNTY", 11));
            for (int i = 0; i < 20; i++) w.Write(new string('x', 1_000_000));           // a 20 MB line with no break
            w.WriteLine();
            w.WriteLine(Line(T0.AddMinutes(1), "BOUNTY", 22));
            for (int i = 0; i < 2000; i++) w.WriteLine("\u0001\u0002 garbage " + i);
            w.Write(T0.AddMinutes(2).ToString("O") + ",BOUNTY,3");                       // and a last line cut short
        }
        var day = DaysOf(StatReportFolder.Read(_t.Path, Today, 30), A).Single();
        Assert.Equal(33, day.Bounty);
        Assert.Equal(TimeSpan.FromMinutes(1), day.Active);
    }

    [Fact]
    public void WhatTheRealWriterWrites_IsWhatTheReportReads()
    {
        var tracker = new StatTrackerService();
        tracker.SetCsvLogging(true, _t.Path, 30);
        tracker.RecordBounty(A, 1500);
        tracker.RecordDamage(A, 200, isIncoming: false);
        tracker.RecordDamage(A, 50, isIncoming: true);
        tracker.RecordRepair(A, 30, isIncoming: false, "armor");
        tracker.RecordRepair(A, 20, isIncoming: true, "shield");
        tracker.RecordRepair(A, 10, isIncoming: false, "capacitor");
        tracker.RecordRepair(A, 4, isIncoming: false, "hull");
        tracker.RecordMining(A, 400, "ore");
        tracker.RecordMining(A, 100, "gas");
        tracker.RecordMining(A, 7, "ice");
        var file = Assert.Single(Directory.GetFiles(_t.Path, "StatLog_*.csv"));
        Assert.True(StatReportFolder.TryParseName(Path.GetFileName(file), out var character, out var day));
        Assert.Equal(A, character);

        var d = DaysOf(StatReportFolder.Read(_t.Path, day, 1), A).Single();

        Assert.Equal(1500, d.Bounty);
        Assert.Equal(200, d.DamageOut);
        Assert.Equal(50, d.DamageIn);
        Assert.Equal(new RepTotals(30, 0, 10, 4), d.RepsOut);
        Assert.Equal(new RepTotals(0, 20, 0, 0), d.RepsIn);
        Assert.Equal(507, d.Mined);
        Assert.True(d.Active < TimeSpan.FromSeconds(30));                                  // ten lines written in a blink
    }

    // ── the model ────────────────────────────────────────────

    private static StatDay Day(DateOnly day, double bounty = 0, double mined = 0, double dmgOut = 0, double dmgIn = 0,
        RepTotals repsOut = default, RepTotals repsIn = default, double activeMinutes = 0) =>
        new(day, bounty, mined, dmgOut, dmgIn, repsOut, repsIn, TimeSpan.FromMinutes(activeMinutes));

    private static StatReportModel Model(string folder = "x", params CharacterReport[] reports) =>
        new(folder, reports, Today, 30, "A{0} S{1} C{2} O{3}");

    [Fact]
    public void TheModel_SaysWhyThereIsNothing()
    {
        var report = new CharacterReport(A, new[] { Day(Today, bounty: 1) });
        Assert.Equal(StatReportState.NoFolder, Model("").State);
        Assert.Equal(StatReportState.NoFolder, Model("  ", report).State);                 // no folder set: the files don't matter
        Assert.Equal(StatReportState.NoFiles, Model("x").State);
        Assert.Equal(StatReportState.Ready, Model("x", report).State);
    }

    [Fact]
    public void TheModel_ListsCharactersInOrder_AndTheirDaysNewestFirst_InsideTheWindowOnly()
    {
        var model = Model("x",
            new CharacterReport("Fixture charlie", new[] { Day(Today, bounty: 1) }),
            new CharacterReport(B, new[] { Day(Today.AddDays(-40), bounty: 1), Day(Today.AddDays(-29), bounty: 2), Day(Today.AddDays(-3), bounty: 3) }),
            new CharacterReport(A, new[] { Day(Today, bounty: 4) }));
        Assert.Equal(new[] { A, B, "Fixture charlie" }, model.Characters);
        Assert.Equal(new[] { Today.AddDays(-3), Today.AddDays(-29) }, model.DaysOf(B).Select(d => d.Day));   // 40 days back is outside
        Assert.Equal(Today.AddDays(-29), model.FirstDay);
        Assert.Equal(model.DaysOf(A), model.DaysOf("FIXTURE ALPHA"));                       // a name is matched ignoring case
        Assert.Empty(model.DaysOf("Fixture Nobody"));
        Assert.Empty(model.DaysOf(null));
    }

    [Fact]
    public void TheStrip_HasADayForEveryDay_OldestFirst_WithZeroWhereThereIsNoLog()
    {
        var model = Model("x", new CharacterReport(A, new[] { Day(Today.AddDays(-29), bounty: 5), Day(Today.AddDays(-1), bounty: 6), Day(Today, bounty: 7, mined: 9) }));
        var bounty = model.Series(A, StatMetric.Bounty);
        Assert.Equal(30, bounty.Count);
        Assert.Equal(5, bounty[0]);                                                         // 29 days back is the first bar
        Assert.Equal(6, bounty[28]);
        Assert.Equal(7, bounty[29]);                                                        // today is the last
        Assert.Equal(3, bounty.Count(v => v > 0));
        Assert.Equal(9, model.Series(A, StatMetric.Mined)[29]);
        Assert.All(model.Series("Fixture Nobody", StatMetric.Bounty), v => Assert.Equal(0, v));
        Assert.Equal(30, model.Series(null, StatMetric.Active).Count);
    }

    [Fact]
    public void TheTable_ShowsEachDay_AndATotal_WithTheRepsSplitAsTheTip()
    {
        using var _ = new Invariant();
        var model = Model("x", new CharacterReport(A, new[]
        {
            Day(Today.AddDays(-1), bounty: 1_234_567, mined: 1000, dmgOut: 300, dmgIn: 40, repsOut: new RepTotals(1000, 20, 3, 0), repsIn: new RepTotals(0, 5, 0, 1), activeMinutes: 65),
            Day(Today, bounty: 2, mined: 0, dmgOut: 0, dmgIn: 0, activeMinutes: 60),
        }));
        var rows = model.Table(A, "Sum");
        Assert.Equal(3, rows.Count);                                                        // two days and the total
        Assert.Equal(Today.ToString("d", CultureInfo.InvariantCulture), rows[0].Day);       // newest first
        Assert.Equal("1 h", rows[0].Active);
        Assert.Equal("1,234,567", rows[1].Bounty);
        Assert.Equal("1 h 5 m", rows[1].Active);
        Assert.Equal("1,023", rows[1].RepsOut);
        Assert.Equal("A1,000 S20 C3 O0", rows[1].RepsOutTip);
        Assert.Equal("A0 S5 C0 O1", rows[1].RepsInTip);
        Assert.Equal("Sum", rows[2].Day);
        Assert.Equal("1,234,569", rows[2].Bounty);
        Assert.Equal("2 h 5 m", rows[2].Active);
        Assert.Equal("1,000", rows[2].Mined);
        Assert.Single(Model("x", new CharacterReport(A, new[] { Day(Today, bounty: 1) })).Table(A, "Sum"));   // one day: no total of one
        Assert.Empty(model.Table("Fixture Nobody", "Sum"));
    }

    // ── the window ───────────────────────────────────────────

    private StatReportWindow Open(SurfaceHarness h, string? folder = null, Func<DateOnly>? today = null) =>
        h.Show(new StatReportWindow(new StatReportActions { Folder = () => folder ?? _t.Path, Today = today ?? (() => Today), Synchronous = true }));

    private void TwoCharacters()
    {
        WriteLog(A, Today.AddDays(-2), Line(T0, "BOUNTY", 100));
        WriteLog(A, Today.AddDays(-1), Line(T0, "BOUNTY", 50), Line(T0.AddMinutes(2), "MINE_ORE", 10));
        WriteLog(A, Today, Line(T0, "BOUNTY", 200));
        WriteLog(B, Today, Line(T0, "DMG_OUT", 30));
    }

    [Fact]
    public void TheWindow_ShowsTheCharacters_TheirDays_AndABarForEachOfThirtyDays() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        using var _ = new Invariant();
        TwoCharacters();
        var w = Open(h);

        Assert.Equal(StatReportState.Ready, w.State);
        Assert.Equal(new[] { A, B }, w.CharacterTexts);
        Assert.Equal(A, w.SelectedCharacter);                                               // the first is chosen
        Assert.Equal(4, w.TableRows.Count);                                                  // three days and the total
        Assert.Equal(Today.ToString("d", CultureInfo.CurrentCulture), w.TableRows[0].Day);
        Assert.Equal("", w.Hint);
        Assert.Equal(StatReportFolder.MaxDays, w.BarHeights.Count);
        // Bounty 100, 50 and 200 on the last three days: the highest is the full height, the others in proportion, the rest none.
        Assert.Equal(StatReportWindow.StripHeight, w.BarHeights[29]);
        Assert.Equal(StatReportWindow.StripHeight / 4, w.BarHeights[28]);
        Assert.Equal(StatReportWindow.StripHeight / 2, w.BarHeights[27]);
        Assert.Equal(27, w.BarHeights.Count(b => b == 0));

        w.Metric = StatMetric.Mined;                                                         // another number: its own bars
        Assert.Equal(StatReportWindow.StripHeight, w.BarHeights[28]);
        Assert.Equal(1, w.BarHeights.Count(b => b > 0));
        w.Metric = StatMetric.Active;
        Assert.Equal(StatReportWindow.StripHeight, w.BarHeights[28]);                       // the two lines of the day were two minutes apart

        w.SelectCharacter(B);                                                                // another character: its own table and bars
        Assert.Equal(B, w.SelectedCharacter);
        Assert.Single(w.TableRows);
        Assert.Equal(0, w.BarHeights.Sum());                                                 // Active of a one-line day is nothing
        w.Metric = StatMetric.DamageOut;
        Assert.Equal(StatReportWindow.StripHeight, w.BarHeights[29]);
        Assert.Contains("30", w.AxisText.Split('|')[1]);                                     // the scale names the highest day
        w.Close();
    });

    [Fact]
    public void TheWindow_SaysToTurnOnLogging_WhenNoFolderIsSet_AndReadsNothing() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        TwoCharacters();                                                                     // files exist, but the folder is not the one set
        var w = Open(h, folder: "");
        Assert.Equal(StatReportState.NoFolder, w.State);
        Assert.Equal(SurfaceHarness.Catalog("en")["L.SessRpt.NoFolder"], w.Hint);
        Assert.Empty(w.CharacterTexts);
        Assert.Empty(w.TableRows);
        Assert.All(w.BarHeights, b => Assert.Equal(0, b));
    });

    [Fact]
    public void TheWindow_SaysNothingWasFound_WhenTheFolderHasNoLogs() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var w = Open(h);
        Assert.Equal(StatReportState.NoFiles, w.State);
        Assert.Equal(string.Format(SurfaceHarness.Catalog("en")["L.SessRpt.NoFiles"], StatReportFolder.MaxDays), w.Hint);
        var w2 = Open(h, folder: _t.File("missing"));
        Assert.Equal(StatReportState.NoFiles, w2.State);
    });

    [Fact]
    public void Refresh_ReadsTheFolderAgain_AndKeepsTheChosenCharacter() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        WriteLog(A, Today, Line(T0, "BOUNTY", 1));
        WriteLog(B, Today, Line(T0, "BOUNTY", 1));
        var w = Open(h);
        w.SelectCharacter(B);
        WriteLog("Fixture Charlie", Today, Line(T0, "BOUNTY", 1));
        Assert.Equal(2, w.CharacterTexts.Count);
        w.Reload();
        Assert.Equal(3, w.CharacterTexts.Count);
        Assert.Equal(B, w.SelectedCharacter);
        var refresh = SurfaceHarness.Descendants(w).OfType<Button>().Single(b => Equals(b.Content, SurfaceHarness.Catalog("en")["L.SessRpt.Refresh"]));
        WriteLog("Fixture Delta", Today, Line(T0, "BOUNTY", 1));
        refresh.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Assert.Equal(4, w.CharacterTexts.Count);                                             // the button does the same
    });

    [Fact]
    public void OnABackgroundThread_TheFolderIsReadAndShownOnTheWindowsThread() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        TwoCharacters();
        var w = h.Show(new StatReportWindow(new StatReportActions { Folder = () => _t.Path, Today = () => Today }));
        var end = DateTime.UtcNow.AddSeconds(15);
        while (w.State != StatReportState.Ready && DateTime.UtcNow < end)
        {
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
            Thread.Sleep(5);
        }
        Assert.Equal(StatReportState.Ready, w.State);
        Assert.Equal(new[] { A, B }, w.CharacterTexts);
    });

    [Fact]
    public void AReadThatNeverAnswers_IsGivenUp_SaysSo_AndRefreshWorksAgain() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var en = SurfaceHarness.Catalog("en");
        TwoCharacters();
        using var stuck = new ManualResetEventSlim(false);
        bool hang = true, timedOut = true;
        var neverEnds = new TaskCompletionSource().Task;
        var w = h.Show(new StatReportWindow(new StatReportActions
        {
            Folder = () => _t.Path,
            Today = () => Today,
            Read = (folder, today, days) => { if (hang) stuck.Wait(); return StatReportFolder.Read(folder, today, days); },   // a share that does not answer
            Timeout = () => timedOut ? Task.CompletedTask : neverEnds,                  // the time is up, or it never is
        }));
        try
        {
            Assert.Equal(en["L.SessRpt.Reading"], w.Status);                             // while it reads, it says so
            PumpUntil(() => w.Hint.Length > 0);
            Assert.Equal(en["L.SessRpt.Failed"], w.Hint);                                // given up: could not read
            Assert.Equal("", w.Status);                                                  // and no longer "reading"

            hang = false;                                                                // the share is back
            timedOut = false;
            stuck.Set();                                                                 // the first, stuck read ends at last: nobody is waiting for it
            PumpUntil(() => { if (w.State == StatReportState.Ready) return true; w.Reload(); return false; });   // Refresh: a read is allowed again once the stuck one has ended
            Assert.Equal(new[] { A, B }, w.CharacterTexts);
            Assert.Equal("", w.Hint);
        }
        finally { stuck.Set(); }
    });

    /// <summary>Plan 23 fix wave C (C-6): a read given up on may still be stuck in the folder, holding a pool thread. Refresh must not
    /// start another one beside it for every click: it says it is reading, and reads again once the stuck one has ended.</summary>
    [Fact]
    public void WhileAGivenUpReadIsStillStuck_RefreshStartsNoSecondRead_AndSaysItIsReading() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var en = SurfaceHarness.Catalog("en");
        TwoCharacters();
        using var stuck = new ManualResetEventSlim(false);
        using var secondRead = new ManualResetEventSlim(false);
        int reads = 0;
        bool hang = true, timedOut = true;
        var neverEnds = new TaskCompletionSource().Task;
        var w = h.Show(new StatReportWindow(new StatReportActions
        {
            Folder = () => _t.Path,
            Today = () => Today,
            Read = (folder, today, days) =>
            {
                if (Interlocked.Increment(ref reads) == 2) secondRead.Set();
                if (hang) stuck.Wait();
                return StatReportFolder.Read(folder, today, days);
            },
            Timeout = () => timedOut ? Task.CompletedTask : neverEnds,                   // the time is up at once, until the share is back
        }));
        try
        {
            PumpUntil(() => w.Hint.Length > 0);
            Assert.Equal(en["L.SessRpt.Failed"], w.Hint);                                // given up; the read is still running
            Assert.Equal(1, Volatile.Read(ref reads));

            for (int click = 0; click < 5; click++) w.Reload();                          // five clicks on Refresh
            Assert.False(secondRead.Wait(250));                                          // no second thread was started (a started one would be running by now)
            Assert.Equal(1, Volatile.Read(ref reads));
            Assert.Equal(en["L.SessRpt.Reading"], w.Status);                             // and the window says why nothing seems to happen

            hang = false;
            timedOut = false;
            stuck.Set();
            PumpUntil(() => { if (w.State == StatReportState.Ready) return true; w.Reload(); return false; });   // the stuck read ended: one new read, shown
            Assert.Equal(new[] { A, B }, w.CharacterTexts);
            Assert.Equal(2, Volatile.Read(ref reads));
        }
        finally { stuck.Set(); }
    });

    /// <summary>Plan 23 fix wave D (D-3): after a refused click said "reading", nothing used to clear it. When the given-up read
    /// ends, the window reads once more on its own: the line goes and the files are shown, with no click.</summary>
    [Theory]
    [InlineData(true)]     // a click on Refresh was refused while the read was stuck
    [InlineData(false)]    // nobody clicked
    public void WhenTheGivenUpReadEnds_TheReadingLineGoes_AndTheFilesAreShownWithoutAClick(bool clicked) => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var en = SurfaceHarness.Catalog("en");
        TwoCharacters();
        using var stuck = new ManualResetEventSlim(false);
        int reads = 0;
        bool hang = true, timedOut = true;
        var neverEnds = new TaskCompletionSource().Task;
        var w = h.Show(new StatReportWindow(new StatReportActions
        {
            Folder = () => _t.Path,
            Today = () => Today,
            Read = (folder, today, days) =>
            {
                Interlocked.Increment(ref reads);
                if (hang) stuck.Wait();
                return StatReportFolder.Read(folder, today, days);
            },
            Timeout = () => timedOut ? Task.CompletedTask : neverEnds,
        }));
        try
        {
            PumpUntil(() => w.Hint.Length > 0);
            if (clicked)
            {
                w.Reload();                                                              // refused: the stuck read is still running
                Assert.Equal(en["L.SessRpt.Reading"], w.Status);
            }

            hang = false;
            timedOut = false;
            stuck.Set();                                                                 // the stuck read ends; nobody clicks anything
            PumpUntil(() => w.State == StatReportState.Ready);
            Assert.Equal(StatReportState.Ready, w.State);
            Assert.Equal(new[] { A, B }, w.CharacterTexts);
            Assert.Equal("", w.Hint);
            Assert.NotEqual(en["L.SessRpt.Reading"], w.Status);
            Assert.Equal(2, Volatile.Read(ref reads));                                   // one read more, not a read for every wake-up
        }
        finally { stuck.Set(); }
    });

    /// <summary>Plan 23 fix wave D (D-3): closing the window and opening it again while the read of the same folder is still stuck
    /// starts no second read beside it; the new window shows the files itself once the stuck read ends.</summary>
    [Fact]
    public void ReopeningTheWindow_WhileTheSameFolderIsStillStuck_StartsNoSecondRead() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var en = SurfaceHarness.Catalog("en");
        TwoCharacters();
        using var stuck = new ManualResetEventSlim(false);
        using var secondRead = new ManualResetEventSlim(false);
        int reads = 0;
        bool hang = true, timedOut = true;
        var neverEnds = new TaskCompletionSource().Task;
        StatReportWindow Make() => h.Show(new StatReportWindow(new StatReportActions
        {
            Folder = () => _t.Path,
            Today = () => Today,
            Read = (folder, today, days) =>
            {
                if (Interlocked.Increment(ref reads) == 2) secondRead.Set();
                if (hang) stuck.Wait();
                return StatReportFolder.Read(folder, today, days);
            },
            Timeout = () => timedOut ? Task.CompletedTask : neverEnds,
        }));
        try
        {
            var first = Make();
            PumpUntil(() => first.Hint.Length > 0);                                      // given up; the read is still stuck
            first.Close();

            var again = Make();                                                          // reopened
            Assert.False(secondRead.Wait(250));                                          // no second read was started beside the stuck one
            Assert.Equal(1, Volatile.Read(ref reads));
            Assert.Equal(en["L.SessRpt.Reading"], again.Status);

            hang = false;
            timedOut = false;
            stuck.Set();
            PumpUntil(() => again.State == StatReportState.Ready);
            Assert.Equal(new[] { A, B }, again.CharacterTexts);
            Assert.Equal(2, Volatile.Read(ref reads));
        }
        finally { stuck.Set(); }
    });

    [Fact]
    public void AReadThatAnswersInTime_ShowsItsFiles_AndTheReadingLineGivesWay() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        TwoCharacters();
        var w = h.Show(new StatReportWindow(new StatReportActions
        {
            Folder = () => _t.Path,
            Today = () => Today,
            Timeout = () => new TaskCompletionSource().Task,
        }));
        PumpUntil(() => w.State == StatReportState.Ready);
        Assert.Equal(new[] { A, B }, w.CharacterTexts);
        Assert.Equal("", w.Hint);
        Assert.NotEqual(SurfaceHarness.Catalog("en")["L.SessRpt.Reading"], w.Status);   // the reading line gave way to the status
    });

    private static void PumpUntil(Func<bool> done)
    {
        var end = DateTime.UtcNow.AddSeconds(15);
        while (!done() && DateTime.UtcNow < end)
        {
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
            Thread.Sleep(5);
        }
    }

    [Fact]
    public void StreamerMode_ShowsClientNumbers_NotNames_AndTheChoiceStaysTheRealName() => Sta.Run(() =>
    {
        using var mode = new Mode();
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        TwoCharacters();
        var w = Open(h);
        w.SelectCharacter(B);
        Assert.Equal(new[] { A, B }, w.CharacterTexts);                                      // the mode is off: the names

        mode.On = true;
        w.RefreshStreamerMask();
        w.UpdateLayout();
        Assert.All(w.CharacterTexts, t => Assert.StartsWith("Client ", t));
        Assert.Equal(B, w.SelectedCharacter);                                                // lookups keep the real name
        var drawn = SurfaceHarness.Texts(w).Select(t => t.Text).ToList();
        Assert.DoesNotContain(drawn, t => t.Contains("Fixture", StringComparison.Ordinal));    // nowhere on the window
        Assert.Contains(drawn, t => t.StartsWith("Client ", StringComparison.Ordinal));

        mode.On = false;
        w.RefreshStreamerMask();
        Assert.Equal(new[] { A, B }, w.CharacterTexts);
        Assert.Equal(B, w.SelectedCharacter);
    });

    [Fact]
    public void TheWindowsWords_AreTheCatalogs_AndTheEstimateIsSaid() => Sta.Run(() =>
    {
        var en = SurfaceHarness.Catalog("en");
        using var h = new SurfaceHarness(en);
        TwoCharacters();
        var w = Open(h);
        w.UpdateLayout();
        var drawn = SurfaceHarness.Texts(w).Select(t => t.Text).ToList();
        foreach (var key in new[] { "L.SessRpt.Characters", "L.SessRpt.Chart", "L.SessRpt.Col.Day", "L.SessRpt.Col.Active", "L.SessRpt.Col.Bounty",
                     "L.SessRpt.Col.Mined", "L.SessRpt.Col.DamageOut", "L.SessRpt.Col.DamageIn", "L.SessRpt.Col.RepsOut", "L.SessRpt.Col.RepsIn", "L.SessRpt.Note" })
            Assert.Contains(en[key], drawn);
        Assert.Equal(en["L.SessRpt.Title"], w.Title);
        Assert.Empty(SurfaceHarness.RawKeys(w));
        Assert.Equal(string.Format(en["L.SessRpt.Status"], 2, 30), w.Status);

        // The honesty of the numbers (Plan 23, Review Focus 5): active time says "estimated", mined says units and not m3.
        Assert.Contains("estimated", en["L.SessRpt.Col.Active"]);
        Assert.Contains("estimated", en["L.SessRpt.Note"]);
        Assert.Contains("units", en["L.SessRpt.Col.Mined"]);
        Assert.Contains("not m³", en["L.SessRpt.Note"]);
        Assert.DoesNotContain("m³", en["L.SessRpt.Col.Mined"]);
        Assert.DoesNotContain("undock", string.Join(" ", en.Where(kv => kv.Key.StartsWith("L.SessRpt.")).Select(kv => kv.Value)), StringComparison.OrdinalIgnoreCase);
    });

    [Fact]
    public void TheReportCode_NeverLogsAndNeverReadsMoreThanTheStatLogFolder()
    {
        foreach (var (folder, file) in new[] { ("Services", "StatLogReader.cs"), ("Services", "StatReport.cs"), ("Services", "StatReportFolder.cs"),
                     ("Views", "StatReportModel.cs"), ("Views", "StatReportWindow.cs") })
        {
            var code = SourceText.Code(folder, file);
            Assert.DoesNotContain("LogError", code);                       // a name is in a file's name, and so in an IOException's text
            Assert.DoesNotContain("Debug.WriteLine", code);
            Assert.DoesNotContain("Trace.", code);
            Assert.DoesNotContain("ReadAllText", code);                    // a stat log is streamed, never read whole
            Assert.DoesNotContain("ReadAllLines", code);
            Assert.DoesNotContain("File.Open", code);
            Assert.DoesNotContain("Process.Start", code);
        }
        var folderCode = SourceText.Code("Services", "StatReportFolder.cs");
        Assert.Contains("SearchOption.TopDirectoryOnly", folderCode);      // no subfolder is walked
        Assert.Contains("isLink(directory)", folderCode);
        Assert.Contains("!isLink(path)", folderCode);
        Assert.Contains("FileShare.ReadWrite | FileShare.Delete", folderCode);
    }

    // ── the tray and App ─────────────────────────────────────

    [Fact]
    public void TheTrayMenu_HasSessionReports_RightAfterTheAlertHistory_AndItOpensTheWindow() => Sta.Run(() =>
    {
        int opened = 0, history = 0;
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        using var tray = new TrayMenu(new TrayMenuActions { OpenStatReport = () => opened++, OpenAlertHistory = () => history++ });
        var item = tray.Find(TrayCommands.StatReport);
        Assert.Equal(SurfaceHarness.Catalog("en")["L.Tray.StatReport"], item.Text);
        Assert.Equal(tray.Strip.Items.IndexOf(tray.Find(TrayCommands.AlertHistory)) + 1, tray.Strip.Items.IndexOf(item));
        Assert.Equal("tray.statReport", item.Name);
        item.PerformClick();
        Assert.Equal((1, 0), (opened, history));                                             // its own action, not the history's
    });

    [Fact]
    public void App_OpensOneSessionReportWindow_FromTheTray_AndRedrawsItWhenStreamerModeFlips()
    {
        var app = SourceText.Code("App.xaml.cs");
        Assert.Contains("OpenStatReport = () => Application.Current?.Dispatcher.BeginInvoke(new Action(OpenStatReport)),", app);
        Assert.Equal(1, app.Split("new StatReportWindow(").Length - 1);
        Assert.Contains("_statReportWindow.Closed += (_, _) => _statReportWindow = null;", app);
        Assert.Contains("Folder = () => _settings.Settings.StatLogDirectory", app);       // the folder the player chose, read at each load
        int open = app.IndexOf("private void OpenStatReport()", StringComparison.Ordinal);
        Assert.True(open > 0);
        var body = app[open..app.IndexOf("private void ToggleHotkeySheet()", open, StringComparison.Ordinal)];
        Assert.True(body.IndexOf("_statReportWindow != null", StringComparison.Ordinal) < body.IndexOf("new StatReportWindow(", StringComparison.Ordinal),
            "an open window is brought forward before a second is made");
        Assert.Contains("_statReportWindow.Activate();", body);
        Assert.True(body.IndexOf("_streamerMaskDrawn = StreamerMask.IsOn;", StringComparison.Ordinal) < body.IndexOf("new StatReportWindow(", StringComparison.Ordinal),
            "the mode is noted before the window reads it");
        Assert.Equal(2, app.Split("_statReportWindow?.RefreshStreamerMask();").Length - 1);   // the tray toggle and the settings pass
        int flip = app.IndexOf("if (StreamerMask.IsOn != _streamerMaskDrawn)", StringComparison.Ordinal);
        Assert.Contains("_statReportWindow?.RefreshStreamerMask();", app[flip..app.IndexOf('}', flip)]);
    }

    [Fact]
    public void TheStrings_AreInNineLanguages_AndTheHelpOfTheLoggingSettingSaysWhereTheReportsAre()
    {
        var keys = new[]
        {
            "L.Tray.StatReport", "L.SessRpt.Title", "L.SessRpt.Characters", "L.SessRpt.Chart", "L.SessRpt.Col.Day", "L.SessRpt.Col.Active",
            "L.SessRpt.Col.Bounty", "L.SessRpt.Col.Mined", "L.SessRpt.Col.DamageOut", "L.SessRpt.Col.DamageIn", "L.SessRpt.Col.RepsOut",
            "L.SessRpt.Col.RepsIn", "L.SessRpt.Total", "L.SessRpt.Reps.Tip", "L.SessRpt.NoFolder", "L.SessRpt.NoFiles", "L.SessRpt.Note",
            "L.SessRpt.Status", "L.SessRpt.Refresh", "L.SessRpt.Close", "L.SessRpt.Reading", "L.SessRpt.Failed", "L.SessRpt.Highest",
        };
        NewKeys.InNineLanguages(keys);
        foreach (var language in new[] { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" })
        {
            var strings = TestStrings.Load(language);
            // The help of the setting that turns logging on points at the tray item, by that language's own name for it.
            Assert.Contains(strings["L.Tray.StatReport"], strings["L.Help.tools.stats.logging.Body"]);
            Assert.Equal(strings["L.Tray.StatReport"], strings["L.SessRpt.Title"]);
        }
    }
}
