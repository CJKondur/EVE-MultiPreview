using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using CheckBox = System.Windows.Controls.CheckBox;
using TextBlock = System.Windows.Controls.TextBlock;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P89 (a), Plan 34 task 2: the rows "Capacitor neutralized" and "Jammed" are read from an English
/// client's log only, and say so when a client's log header is not English. The mark comes from the header parse that
/// names the character (it adds no way to read one): the monitor keeps per character whether the key that matched is
/// an English one, and the Events table asks for it. Synthetic header lines only: each is built from the "header"
/// value of a patterns.&lt;lang&gt;.json file, and no fixture is edited.</summary>
public class EnglishClientMarkTests
{
    private const string MarkKey = "L.S.Events.EnglishOnly";
    private static readonly string[] EnglishKeys = { "Listener", "Character" };
    private static string Stamp => $"[ {LogFixtures.Timestamp} ] ";
    private static string Other => "Fixture Bravo Two";

    private static string HeaderOf(string language) => LogFixtures.Patterns.Single(f => f.Language == language).Header;

    // ── the monitor ─────────────────────────────────────────────────────────

    [Theory]
    [InlineData("en", false)]
    [InlineData("de", true)]
    [InlineData("es", true)]
    [InlineData("fr", true)]
    [InlineData("ja", true)]
    [InlineData("ko", true)]
    [InlineData("ru", true)]
    [InlineData("zh", true)]
    public void AClientsHeaderWord_MarksItsCharacter_UnlessItIsEnglish(string language, bool marked)
    {
        foreach (var colon in new[] { ":", "：" })   // CJK clients write a full-width colon
        {
            using var golden = new GoldenLog(headerKey: HeaderOf(language), colon: colon);
            Assert.Equal(marked ? new[] { GoldenLog.Listener } : System.Array.Empty<string>(), golden.Monitor.NonEnglishLogCharacters);
            // The header still names the character: an alert is raised for it, not for "Unknown".
            Assert.Equal(new[] { "alert:follow_warp:warning" }, golden.Game(Stamp + $"(notify) Following {LogFixtures.Pool["char"][0]} in warp"));
        }
    }

    [Fact]
    public void EveryHeaderWordOfTheApp_IsMarked_ExceptTheEnglishOnes()
    {
        var words = AlertPatterns.Get("log_header_keys");
        Assert.Contains("Listener", words);
        Assert.Contains("Character", words);
        foreach (var word in words)
        {
            using var golden = new GoldenLog(headerKey: word);
            bool english = EnglishKeys.Contains(word);
            Assert.True(english == (golden.Monitor.NonEnglishLogCharacters.Count == 0), $"'{word}' is marked {(english ? "English" : "not English")} wrongly");
        }
    }

    /// <summary>A game log of another character beside the GoldenLog's own, with its own header word.</summary>
    private static string LogOf(GoldenLog golden, string headerWord, string character, string tail = "")
    {
        var path = Path.Combine(golden.GameFolder, "20260101_000100_9900000002.txt");
        File.WriteAllText(path,
            "------------------------------------------------------------\r\n" +
            "  Gamelog\r\n" +
            $"  {headerWord}: {character}\r\n" +
            "  Session Started: 2026.01.01 00:01:00\r\n" +
            "------------------------------------------------------------\r\n" + tail, new UTF8Encoding(false));
        golden.Poll();
        return path;
    }

    [Fact]
    public void WithTwoClients_OnlyTheOneWhoseHeaderIsNotEnglishIsNamed()
    {
        using var golden = new GoldenLog(headerKey: HeaderOf("en"));
        LogOf(golden, HeaderOf("de"), Other);
        Assert.Equal(new[] { Other }, golden.Monitor.NonEnglishLogCharacters);
    }

    [Fact]
    public void TwoEnglishClients_NameNoOne()
    {
        using var golden = new GoldenLog();
        LogOf(golden, "Character", Other);
        Assert.Empty(golden.Monitor.NonEnglishLogCharacters);
    }

    /// <summary>A client can write the header in two writes with a read between them: the name is then taken by the line
    /// reader, and the mark with it.</summary>
    [Fact]
    public void AHeaderWrittenInTwoWrites_IsMarkedWhenItsLineArrives()
    {
        using var golden = new GoldenLog();
        var path = Path.Combine(golden.GameFolder, "20260101_000100_9900000002.txt");
        File.WriteAllText(path, "------------------------------------------------------------\r\n  Gamelog\r\n", new UTF8Encoding(false));
        golden.Poll();
        Assert.Empty(golden.Monitor.NonEnglishLogCharacters);
        File.AppendAllText(path, $"  {HeaderOf("ru")}: {Other}\r\n", new UTF8Encoding(false));
        golden.Poll();
        Assert.Equal(new[] { Other }, golden.Monitor.NonEnglishLogCharacters);
    }

    /// <summary>Only the header names a character: a line further down that starts like a header line is text, and
    /// neither names the log's character nor changes its mark.</summary>
    [Fact]
    public void AHeaderLookingLineBehindTheHeader_ChangesNoMark()
    {
        using var golden = new GoldenLog();
        golden.Game(Stamp + "(notify) x");
        golden.GameRaw($"  {HeaderOf("zh")}: {Other}\r\n");
        Assert.Empty(golden.Monitor.NonEnglishLogCharacters);
    }

    /// <summary>The mark follows the log: a folder change lets the logs of the old folder go, and their marks with them.</summary>
    [Fact]
    public void WhenALogIsLetGo_ItsMarkGoesWithIt()
    {
        using var golden = new GoldenLog(headerKey: HeaderOf("ko"));
        Assert.Single(golden.Monitor.NonEnglishLogCharacters);
        var game = Directory.CreateDirectory(golden.GameFolder + "-next").FullName;
        var chat = Directory.CreateDirectory(golden.ChatFolder + "-next").FullName;
        golden.Monitor.Reconfigure(chat, game, chatEnabled: true, gameEnabled: true);
        Assert.Empty(golden.Monitor.NonEnglishLogCharacters);
    }

    // ── the mark counts game logs only (Plan 34 final review, Important 1) ──

    private static IDictionary Private(LogMonitorService monitor, string field) =>
        (IDictionary)typeof(LogMonitorService).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(monitor)!;

    /// <summary>The character a tracked log of that file name was given (null when none).</summary>
    private static string? CharacterOf(LogMonitorService monitor, string logName)
    {
        foreach (DictionaryEntry entry in Private(monitor, "_fileCharacterMap"))
            if (Path.GetFileName((string)entry.Key) == logName) return (string)entry.Value!;
        return null;
    }

    /// <summary>A MultiPreview restart: a monitor that has never seen the folders reads them once.</summary>
    private static LogMonitorService Restarted(GoldenLog golden)
    {
        var monitor = new LogMonitorService();
        monitor.Reconfigure(golden.ChatFolder, golden.GameFolder, chatEnabled: true, gameEnabled: true);
        monitor.PollOnce();
        return monitor;
    }

    /// <summary>A Local chat log as EVE writes it, with the header word of <paramref name="headerWord"/> (none: the header
    /// is not written yet), written <paramref name="daysAgo"/> days ago.</summary>
    private static string LocalLog(GoldenLog golden, string name, string? headerWord, string character, int daysAgo = 0)
    {
        var path = Path.Combine(golden.ChatFolder, name);
        File.WriteAllText(path,
            "\r\n\r\n\r\n\r\n" +
            "        ---------------------------------------------------------------\r\n\r\n" +
            "          Channel ID:      local\r\n" +
            "          Channel Name:    Local\r\n" +
            (headerWord == null ? "" : $"          {headerWord}:        {character}\r\n") +
            "          Session started: 2025.12.20 00:00:00\r\n" +
            "        ---------------------------------------------------------------\r\n\r\n", Encoding.Unicode);
        if (daysAgo > 0)
        {
            var old = DateTime.UtcNow.AddDays(-daysAgo);
            File.SetCreationTimeUtc(path, old);
            File.SetLastWriteTimeUtc(path, old);
        }
        return path;
    }

    /// <summary>The 12 newest Local logs are tracked however old, so a non-English alt's Local log from days ago is taken
    /// on at every start. It must not keep the mark on: no client of it is running, and the help says a restart lets
    /// the mark go.</summary>
    [Fact]
    public void AnOldLocalLogOfANonEnglishClient_MarksNoOne_AfterARestart()
    {
        using var golden = new GoldenLog();
        LocalLog(golden, "Local_20251220_000000_9900000002.txt", HeaderOf("ru"), Other, daysAgo: 3);
        using var restarted = Restarted(golden);
        Assert.Equal(Other, CharacterOf(restarted, "Local_20251220_000000_9900000002.txt"));   // it was read and named
        Assert.Empty(restarted.NonEnglishLogCharacters);
    }

    [Fact]
    public void ANonEnglishLocalLog_BesideAnEnglishGameLog_MarksNoOne()
    {
        using var golden = new GoldenLog();
        LocalLog(golden, "Local_20260101_000100_9900000002.txt", HeaderOf("de"), Other);
        using var restarted = Restarted(golden);
        Assert.Equal(Other, CharacterOf(restarted, "Local_20260101_000100_9900000002.txt"));
        Assert.Empty(restarted.NonEnglishLogCharacters);
    }

    /// <summary>The header of a Local log can arrive in a later write than the first read (the line reader takes the
    /// name then, a second place that records the mark).</summary>
    [Fact]
    public void ALocalLogWhoseHeaderComesLater_MarksNoOne_WhenItsLineArrives()
    {
        using var golden = new GoldenLog();
        var path = LocalLog(golden, "Local_20260101_000100_9900000002.txt", null, Other);
        using var restarted = Restarted(golden);
        Assert.Null(CharacterOf(restarted, "Local_20260101_000100_9900000002.txt"));
        File.AppendAllText(path, $"          {HeaderOf("ru")}:        {Other}\r\n", new UnicodeEncoding(bigEndian: false, byteOrderMark: false));
        restarted.PollOnce();
        Assert.Equal(Other, CharacterOf(restarted, "Local_20260101_000100_9900000002.txt"));
        Assert.Empty(restarted.NonEnglishLogCharacters);
    }

    // ── the cleanup guards, each pinned alone (Plan 34 final review, Minor 3) ──
    // A flag left behind is hidden by the getter's check against the character map, and a missing check is hidden by
    // the removals: through the getter alone neither shows. These read the flag table itself.

    /// <summary>Folder change, LogMonitorService.ApplyPendingFolders: the flag of a log let go is dropped with it.</summary>
    [Fact]
    public void WhenTheFoldersChange_TheFlagOfALogLetGoIsDropped_NotOnlyHiddenByTheMap()
    {
        using var golden = new GoldenLog(headerKey: HeaderOf("ko"));
        Assert.NotEmpty(Private(golden.Monitor, "_fileHeaderEnglish").Keys.Cast<string>());
        golden.Monitor.Reconfigure(Directory.CreateDirectory(golden.ChatFolder + "-next").FullName,
            Directory.CreateDirectory(golden.GameFolder + "-next").FullName, chatEnabled: true, gameEnabled: true);
        Assert.Empty(Private(golden.Monitor, "_fileHeaderEnglish").Keys.Cast<string>());
        Assert.Empty(Private(golden.Monitor, "_fileCharacterMap").Keys.Cast<string>());
    }

    /// <summary>The getter: a flag with no character behind it (a stale one) names no one.</summary>
    [Fact]
    public void AFlagWithNoCharacterBehindIt_NamesNoOne()
    {
        using var golden = new GoldenLog();
        Private(golden.Monitor, "_fileHeaderEnglish")[Path.Combine(golden.GameFolder, "20260101_000200_9900000003.txt")] = false;
        Assert.Empty(golden.Monitor.NonEnglishLogCharacters);
    }

    // ── the Events table ────────────────────────────────────────────────────

    private static IEnumerable<DependencyObject> Logical(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var deeper in Logical(child)) yield return deeper;
        }
    }

    private static List<TextBlock> Marks(EventTableEditor table) =>
        Logical(table).OfType<TextBlock>().Where(text => Loc.GetKey(text) == MarkKey).ToList();

    private static EventTableEditor Table(TestSettings t, Func<bool>? notEnglish)
    {
        var ctx = new SettingsContext(t.Service, t.Applier, new AppServices { LogHeaderNotEnglish = notEnglish }, t.Host);
        return new EventTableEditor(ctx);
    }

    [Fact]
    public void WhenAClientsHeaderIsNotEnglish_TheNeutralizedAndJammedRowsSayEnglishClientOnly() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var table = Table(t, () => true);
        Assert.Equal(new[] { EwarLines.Neutralized, EwarLines.Jammed }, table.EnglishOnlyShown);
        var marks = Marks(table);
        Assert.Equal(2, marks.Count);
        Assert.All(marks, mark => Assert.Equal(Visibility.Visible, mark.Visibility));
        // Each stands in the row below its event's row, across the table, and no other event has one.
        var grid = (Grid)marks[0].Parent;
        foreach (var (key, mark) in new[] { EwarLines.Neutralized, EwarLines.Jammed }.Zip(marks))
        {
            var label = grid.Children.OfType<TextBlock>().Single(text => Loc.GetKey(text) == AlertEvents.Find(key).LabelKey);
            Assert.Equal(Grid.GetRow(label) + 1, Grid.GetRow(mark));
            Assert.Equal(0, Grid.GetColumn(mark));
        }
    });

    /// <summary>Refresh() runs on every profile switch and import and builds the rows again: the marks it lists are the
    /// new rows' alone, not the old table's as well.</summary>
    [Fact]
    public void AfterRefresh_EachMarkIsListedOnce_NotAlsoTheOldTablesMarks() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var table = Table(t, () => true);
        table.Refresh();
        Assert.Equal(new[] { EwarLines.Neutralized, EwarLines.Jammed }, table.EnglishOnlyShown);
        table.Refresh();
        Assert.Equal(new[] { EwarLines.Neutralized, EwarLines.Jammed }, table.EnglishOnlyShown);
    });

    [Fact]
    public void WhenEveryHeaderIsEnglish_OrNoOneAsksTheMonitor_NoRowSaysIt() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        foreach (var table in new[] { Table(t, () => false), Table(t, null), new EventTableEditor(t.Ctx) })
        {
            Assert.Empty(table.EnglishOnlyShown);
            Assert.All(Marks(table), mark => Assert.NotEqual(Visibility.Visible, mark.Visibility));
        }
    });

    /// <summary>A client logs in while the page is open: the table looks again every two seconds (the same look as the
    /// groups line), at the marks only. The table's switches are not built again.</summary>
    [Fact]
    public void TheMarksFollowTheMonitorWhileThePageIsShown_WithoutBuildingTheTableAgain() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        bool notEnglish = false;
        var table = Table(t, () => notEnglish);
        var switches = Logical(table).OfType<CheckBox>().ToList();
        Assert.Empty(table.EnglishOnlyShown);
        notEnglish = true;
        Assert.Empty(table.EnglishOnlyShown);                     // nothing changes until the table looks
        table.ShowGroupsNote();
        Assert.Equal(new[] { EwarLines.Neutralized, EwarLines.Jammed }, table.EnglishOnlyShown);
        notEnglish = false;
        table.ShowGroupsNote();
        Assert.Empty(table.EnglishOnlyShown);
        Assert.Equal(switches, Logical(table).OfType<CheckBox>());
        Assert.False(t.Timer.Armed);                              // showing a line writes nothing
    });

    [Fact]
    public void TheApp_AsksTheLogMonitor_ForTheMark()
    {
        var app = File.ReadAllText(RepoPaths.File("App.xaml.cs")).Replace("\r\n", "\n");
        int services = app.IndexOf("new SettingsUi.AppServices", StringComparison.Ordinal);
        Assert.Contains("LogHeaderNotEnglish = () => _logMonitor?.NonEnglishLogCharacters.Count > 0,",
            app[services..app.IndexOf("});", services, StringComparison.Ordinal)]);
    }

    // ── the strings ─────────────────────────────────────────────────────────

    [Fact]
    public void TheMarkIsAKeyInNineLanguages_UnderTheBatchComment() => NewKeys.InNineLanguages(MarkKey);

    [Fact]
    public void TheBatchCommentStandsOncePerStringsFile_AndTheKeyBehindIt()
    {
        foreach (var language in new[] { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" })
        {
            var text = File.ReadAllText(RepoPaths.File("Resources", $"Strings.{language}.xaml"));
            const string comment = "    <!-- Ideas batch 29 (Plan 34) -->";
            Assert.Equal(1, text.Split(comment).Length - 1);
            Assert.True(text.IndexOf(comment, StringComparison.Ordinal) < text.IndexOf($"x:Key=\"{MarkKey}\"", StringComparison.Ordinal), language);
        }
    }
}
