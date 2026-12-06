using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #1, the CSV export. A history row can hold text another player typed (what a custom rule matched),
/// and a spreadsheet runs a cell that starts with =, +, - or @ (some also tab and carriage return, and the full-width
/// forms of the first four) as a formula. Every field is quoted by RFC 4180 and made harmless: at its start, and
/// behind every comma, semicolon and tab inside it, because a spreadsheet on a PC with another list separator splits
/// a field there. The odd characters in this file are made from their numbers: no invisible character stands in it.</summary>
public class AlertHistoryCsvTests
{
    private static readonly DateTime Noon = new(2026, 10, 10, 12, 0, 0, DateTimeKind.Utc);

    private static string C(int codePoint) => char.ConvertFromUtf32(codePoint);

    /// <summary>The full-width forms of = + - @, a byte order mark and a zero-width space.</summary>
    private static readonly string WideEquals = C(0xFF1D), WidePlus = C(0xFF0B), WideMinus = C(0xFF0D), WideAt = C(0xFF20),
        Bom = C(0xFEFF), ZeroWidth = C(0x200B);

    [Theory]
    [InlineData("Fixture Alpha", "Fixture Alpha")]
    [InlineData("", "")]
    [InlineData(null, "")]
    [InlineData("a,b", "\"a,b\"")]                                  // a comma: in quotes
    [InlineData("a;b", "\"a;b\"")]                                  // a semicolon: the separator on half the PCs
    [InlineData("a\tb", "\"a\tb\"")]                                // a tab
    [InlineData("say \"hi\"", "\"say \"\"hi\"\"\"")]                // quotes: in quotes, each doubled
    [InlineData("\"", "\"\"\"\"")]
    [InlineData("one\ntwo", "\"one\ntwo\"")]                        // line breaks stay, inside quotes
    [InlineData("one\r\ntwo", "\"one\r\ntwo\"")]
    [InlineData("one\rtwo", "\"one\rtwo\"")]
    [InlineData(" spaces kept ", " spaces kept ")]
    [InlineData("Echo O'Fixture", "Echo O'Fixture")]                // an apostrophe inside is nothing special
    [InlineData("日本語 한국어", "日本語 한국어")]
    public void AField_IsQuotedByRfc4180(string? value, string field) => Assert.Equal(field, AlertHistoryCsv.Field(value));

    /// <summary>Review Focus: the characters a spreadsheet takes for the start of a formula, at the start of a field.</summary>
    [Theory]
    [InlineData("=1+1", "'=1+1")]
    [InlineData("+1", "'+1")]
    [InlineData("-1", "'-1")]
    [InlineData("@SUM(A1)", "'@SUM(A1)")]
    [InlineData("\t=1+1", "\"'\t'=1+1\"")]                          // a tab first: made harmless, and so is what it hid; quoted for the tab
    [InlineData("\r=1+1", "\"'\r'=1+1\"")]                          // a carriage return first: the same, quoted for the line break
    [InlineData("\n=1+1", "\"\n'=1+1\"")]                           // a line break then '=': white space doesn't hide it
    [InlineData("\r\n=1+1", "\"'\r\n'=1+1\"")]
    [InlineData(" =1+1", " '=1+1")]                                 // nor does a space
    [InlineData("  \t  -1", "\"  '\t  '-1\"")]
    [InlineData("\"=1+1", "\"\"\"'=1+1\"")]                         // a quote then '=': a reader that drops the quote finds an apostrophe
    [InlineData("\"\"@x", "\"\"\"\"\"'@x\"")]
    [InlineData("=cmd|' /C calc'!A0", "'=cmd|' /C calc'!A0")]       // the classic: starts a program through DDE
    [InlineData("=HYPERLINK(\"http://x\",\"y\")", "\"'=HYPERLINK(\"\"http://x\"\",\"\"y\"\")\"")]   // made harmless and quoted
    [InlineData("-Fox-Trot Golden", "'-Fox-Trot Golden")]           // a name too: every field, not only the chat text
    [InlineData("a=b", "a=b")]                                      // not where a cell could begin: left alone
    [InlineData("a -b +c @d", "a -b +c @d")]
    [InlineData("'=1+1", "'=1+1")]                                  // already text
    [InlineData("x =1+1", "x =1+1")]
    public void AFieldThatWouldBeAFormula_IsMadeText(string value, string field) => Assert.Equal(field, AlertHistoryCsv.Field(value));

    /// <summary>T3-1, the finding: a formula behind a semicolon. Excel splits at ';' on a PC whose list separator is ';'
    /// (German, French, Spanish, Italian, Russian Windows), so what follows a semicolon, a comma or a tab inside a
    /// field is the start of a cell to some spreadsheet. Quotes between the separator and the formula don't hide it.</summary>
    [Theory]
    [InlineData("x;=cmd|' /C calc'!A0;", "\"x;'=cmd|' /C calc'!A0;\"")]   // the reviewer's payload
    [InlineData("x,=1+1", "\"x,'=1+1\"")]
    [InlineData("x\t=1+1", "\"x\t'=1+1\"")]
    [InlineData("x;+1;-2;@y", "\"x;'+1;'-2;'@y\"")]
    [InlineData("x;\"=1+1", "\"x;\"\"'=1+1\"")]                      // a quote between
    [InlineData("x,\"\"\"-1", "\"x,\"\"\"\"\"\"'-1\"")]              // three of them
    [InlineData("=1\",\"=2", "\"'=1\"\",\"\"'=2\"")]
    [InlineData(",=1", "\",'=1\"")]
    [InlineData(";;=1", "\";;'=1\"")]
    [InlineData("x;\t=1", "\"x;'\t'=1\"")]                           // a tab behind a separator is a start of its own
    [InlineData("x; =1+1", "\"x; '=1+1\"")]                          // P70: white space behind a separator is looked past (LibreOffice with "Trim spaces" reads the formula)
    [InlineData("a; =1", "\"a; '=1\"")]
    [InlineData("a,  \"=1", "\"a,  \"\"'=1\"")]                      // spaces and a quote, in either order
    [InlineData("a; x =1", "\"a; x =1\"")]                           // but only white space: any other character ends it
    [InlineData("x;y=1+1", "\"x;y=1+1\"")]
    [InlineData("1,5 - 2,5", "\"1,5 - 2,5\"")]                       // ordinary text with commas stays as typed
    public void AFormulaBehindASeparatorInsideAField_IsMadeTextToo(string value, string field) =>
        Assert.Equal(field, AlertHistoryCsv.Field(value));

    /// <summary>A2-3: a line break inside a field is a place a cell can begin as well. A spreadsheet or a script that
    /// doesn't honour the quotes starts a new record at a carriage return or a line feed, and what follows is that
    /// record's first cell. As behind a separator, quotes in between hide nothing, and a tab or a carriage return
    /// there is a start of its own.</summary>
    [Theory]
    [InlineData("x\n=1+1", "\"x\n'=1+1\"")]
    [InlineData("x\r\n=1+1", "\"x\r\n'=1+1\"")]
    [InlineData("x\r=1+1", "\"x\r'=1+1\"")]
    [InlineData("x\n\"=1+1", "\"x\n\"\"'=1+1\"")]                     // a quote between
    [InlineData("x\r\n\"\"@y", "\"x\r\n\"\"\"\"'@y\"")]               // two of them
    [InlineData("x\n\t=1", "\"x\n'\t'=1\"")]                          // a tab behind a line break is a start of its own
    [InlineData("x\n\r=1", "\"x\n'\r'=1\"")]                          // and so is a carriage return
    [InlineData("a\n+1\n-2\r\n@3", "\"a\n'+1\n'-2\r\n'@3\"")]         // every line of the field
    [InlineData("x;\n=1", "\"x;\n'=1\"")]                             // a separator, then a line break
    [InlineData("x\n;=1", "\"x\n;'=1\"")]                             // and the other way round
    [InlineData("x\n =1+1", "\"x\n '=1+1\"")]                         // white space is looked past behind a line break as behind a separator (P70)
    [InlineData("x\ny=1", "\"x\ny=1\"")]
    [InlineData("one\ntwo\r\nthree", "\"one\ntwo\r\nthree\"")]        // ordinary lines stay as typed
    public void AFormulaBehindALineBreakInsideAField_IsMadeTextToo(string value, string field) =>
        Assert.Equal(field, AlertHistoryCsv.Field(value));

    /// <summary>T3-1: the full-width forms of = + - @ start a formula in a spreadsheet set to an East Asian language,
    /// and a character that doesn't show (a byte order mark, a zero-width space) in front of a formula doesn't stop a
    /// spreadsheet that drops it.</summary>
    [Fact]
    public void FullWidthSigns_AndCharactersThatDoNotShow_HideNoFormula()
    {
        Assert.Equal("'" + WideEquals + "SUM(1)", AlertHistoryCsv.Field(WideEquals + "SUM(1)"));
        Assert.Equal("'" + WidePlus + "1", AlertHistoryCsv.Field(WidePlus + "1"));
        Assert.Equal("'" + WideMinus + "1", AlertHistoryCsv.Field(WideMinus + "1"));
        Assert.Equal("'" + WideAt + "x", AlertHistoryCsv.Field(WideAt + "x"));
        Assert.Equal("\"x;'" + WideEquals + "1\"", AlertHistoryCsv.Field("x;" + WideEquals + "1"));
        Assert.Equal("a" + WideEquals + "b", AlertHistoryCsv.Field("a" + WideEquals + "b"));

        Assert.Equal(Bom + "'=1+1", AlertHistoryCsv.Field(Bom + "=1+1"));
        Assert.Equal(ZeroWidth + "'=1+1", AlertHistoryCsv.Field(ZeroWidth + "=1+1"));
        Assert.Equal(ZeroWidth + " " + Bom + "'@x", AlertHistoryCsv.Field(ZeroWidth + " " + Bom + "@x"));
        Assert.Equal(C(0xE0041) + "'-1", AlertHistoryCsv.Field(C(0xE0041) + "-1"));          // one beyond the first 65,536
        Assert.Equal(C(0x00A0) + "'" + WideEquals + "1", AlertHistoryCsv.Field(C(0x00A0) + WideEquals + "1"));   // a no-break space
        // Only at a field's start: inside, text that doesn't show is text.
        Assert.Equal("\"x;" + ZeroWidth + "=1\"", AlertHistoryCsv.Field("x;" + ZeroWidth + "=1"));
        // Nothing but the apostrophe is added, and nothing is taken away.
        Assert.Equal(Bom + ZeroWidth, AlertHistoryCsv.Field(Bom + ZeroWidth));
    }

    [Fact]
    public void ARecord_IsItsFieldsWithTheSeparatorBetween_EndedByCrLf()
    {
        var fields = new[] { "a", "b,c", null, "=d", "e;f" };
        Assert.Equal("a,\"b,c\",,'=d,\"e;f\"\r\n", AlertHistoryCsv.Record(fields, ','));
        Assert.Equal("a;\"b,c\";;'=d;\"e;f\"\r\n", AlertHistoryCsv.Record(fields, ';'));
        // Nothing else is ever a separator: whatever is asked for, it is a comma.
        foreach (char other in new[] { '\t', '|', ' ', ':', '\0', '"', '\n' })
            Assert.Equal("a,\"b,c\",,'=d,\"e;f\"\r\n", AlertHistoryCsv.Record(fields, other));
    }

    /// <summary>T3-1: a comma file opens as one column in Excel on a PC whose list separator is a semicolon. The window
    /// hands the PC's list separator in; a semicolon gives a semicolon file, everything else a comma file.</summary>
    [Theory]
    [InlineData(";", ';')]
    [InlineData(",", ',')]
    [InlineData("\t", ',')]
    [InlineData("|", ',')]
    [InlineData(" ", ',')]
    [InlineData("", ',')]
    [InlineData(null, ',')]
    [InlineData(";;", ',')]
    [InlineData("; ", ',')]
    public void TheSeparator_IsASemicolonWhereThePcListsWithOne_ElseAComma(string? listSeparator, char separator) =>
        Assert.Equal(separator, AlertHistoryCsv.SeparatorFor(listSeparator));

    private static AlertHistoryEntry Custom(string text, string rule = "Cyno watch") =>
        AlertHistory.Entry(Noon, "Fixture Alpha", "custom:ab12cd34", "critical", "HED-GP", AlertOutcome.Shown, rule, text);

    private static string Export(char separator, params AlertHistoryEntry[] entries) => AlertHistoryCsv.Text(AlertHistoryCsv.Columns, entries,
        e => e.Source.Length > 0 ? e.Source : "Under attack", s => s, o => o.ToString(), TimeZoneInfo.Utc, separator, separator.ToString());

    [Theory]
    [InlineData(',')]
    [InlineData(';')]
    public void TheFile_HasAHeaderAndOneRecordPerAlert(char separator)
    {
        var text = Export(separator,
            AlertHistory.Entry(Noon, "Fixture Alpha", "attack", "critical", "Jita", AlertOutcome.Muted),
            Custom("golden delta > cyno up"));
        Assert.Equal(
            ("Time (UTC),Local time,Character,Alert,Severity,System,Outcome,Text,Alert key,Sound held\r\n" +
             "2026-10-10 12:00:00,2026-10-10 12:00:00,Fixture Alpha,Under attack,critical,Jita,Muted,,attack,\r\n" +
             "2026-10-10 12:00:00,2026-10-10 12:00:00,Fixture Alpha,Cyno watch,critical,HED-GP,Shown,golden delta > cyno up,custom:ab12cd34,\r\n")
            .Replace(',', separator),
            text);
    }

    [Fact]
    public void LocalTime_IsTheZonesTime()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("test", TimeSpan.FromHours(-4), "test", "test");
        var values = AlertHistoryCsv.Values(Custom("x"), e => e.Source, s => s, o => o.ToString(), zone);
        Assert.Equal(("2026-10-10 12:00:00", "2026-10-10 08:00:00"), (values[0], values[1]));
        Assert.Equal(AlertHistoryCsv.Columns.Count, values.Count);
    }

    /// <summary>T3-1: an entry made without AlertHistory.Entry can carry a time that is not marked UTC. The export takes
    /// it the way Entry does (a local time is converted, an unmarked one is UTC) and never throws on it.</summary>
    [Fact]
    public void ATimeThatIsNotMarkedUtc_IsExportedLikeAnyOther()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("test", TimeSpan.FromHours(-4), "test", "test");
        AlertHistoryEntry Raw(DateTime time) => new(time, "Fixture Alpha", "attack", "critical", "Jita", AlertOutcome.Shown, "", "");
        string[] Times(DateTime time)
        {
            var values = AlertHistoryCsv.Values(Raw(time), e => e.EventKey, s => s, o => o.ToString(), zone);
            return new[] { values[0], values[1] };
        }

        var expected = new[] { "2026-10-10 12:00:00", "2026-10-10 08:00:00" };
        Assert.Equal(expected, Times(Noon));
        Assert.Equal(expected, Times(Noon.ToLocalTime()));                                       // Kind is Local: the same moment
        Assert.Equal(expected, Times(DateTime.SpecifyKind(Noon, DateTimeKind.Unspecified)));    // not marked: taken as UTC
        Assert.Contains("2026-10-10 12:00:00", AlertHistoryCsv.Text(AlertHistoryCsv.Columns, new[] { Raw(Noon.ToLocalTime()) },
            e => e.EventKey, s => s, o => o.ToString(), TimeZoneInfo.Local, ',', ","));
    }

    private const string Triggers = "=+-@\t\r";
    private static bool IsTrigger(char c) => Triggers.Contains(c) || c is (char)0xFF1D or (char)0xFF0B or (char)0xFF0D or (char)0xFF20;

    /// <summary>What some spreadsheet could take for a cell of this field: the field itself, and each part behind a
    /// comma, a semicolon, a tab or a line break (a spreadsheet with another list separator, or one that doesn't
    /// honour the quotes, splits there), and behind <paramref name="own"/>, the list separator of the PC that wrote
    /// the file, when there is one. None may start a formula: not at once, not behind quotes, and for the field
    /// itself not behind white space or characters that don't show either.</summary>
    private static IEnumerable<string> FormulaStarts(string field, string? own = null)
    {
        int start = 0;
        while (start < field.Length && (char.IsWhiteSpace(field[start]) || field[start] == '"'
               || CharUnicodeInfo.GetUnicodeCategory(field, start) == UnicodeCategory.Format))
            start += char.IsSurrogatePair(field, start) ? 2 : 1;
        // A leading tab or carriage return is itself a start, before anything is looked past.
        if (field.Length > 0 && IsTrigger(field[0])) yield return "the field starts with one";
        if (start < field.Length && IsTrigger(field[start])) yield return "behind white space, quotes or hidden characters at the start";
        for (int i = 0; i < field.Length; i++)
        {
            bool behindOwn = !string.IsNullOrEmpty(own) && i + 1 >= own.Length && string.CompareOrdinal(field, i + 1 - own.Length, own, 0, own.Length) == 0;
            if (field[i] is not (',' or ';' or '\t' or '\r' or '\n') && !behindOwn) continue;
            // Quotes and white space are looked past (P70: a spreadsheet may trim them); a tab or a carriage return
            // among them is a trigger itself. Characters that don't show are text here: only a field's start looks past them.
            int next = i + 1;
            while (next < field.Length && !IsTrigger(field[next]) && (field[next] == '"' || char.IsWhiteSpace(field[next])))
                next++;
            if (next < field.Length && IsTrigger(field[next])) yield return "behind the separator at " + i;
        }
    }

    /// <summary>Review Focus: chat text that another player typed, exported and read back by a CSV reader, with either
    /// separator. Nothing a player can type gives a record with more or fewer fields, and nothing in any field starts
    /// a formula, however a spreadsheet splits it. Only apostrophes were added to what was typed.</summary>
    [Theory]
    [InlineData(',')]
    [InlineData(';')]
    public void WhateverAnotherPlayerTyped_StaysOneHarmlessCell(char separator)
    {
        var typed = new[]
        {
            "=cmd|' /C calc'!A0", "+SUM(1,2)", "-2+3", "@import", "=1\",\"=2", "a,b\r\nc,d", "\"", "\"\",=x,\"\"",
            "x\",=HYPERLINK(\"http://x\")", ",=1", "normal text",
            // T3-1, the reviewer's payloads:
            "x;=cmd|' /C calc'!A0;", "\"=cmd|' /C calc'!A0", "\t=1+1", "\n=1+1", "\r\n=1+1", WideEquals + "SUM(1;2)", Bom + "=1+1", ZeroWidth + "=1+1",
            "x;\"=1+1", ";=1;+2;-3;@4", "a;b,c\td", "x\t=1+1", "x;" + WidePlus + "1", " =1", "x;;\"\"=1", "=", ";", "\"\"",
            "x;" + WideAt + "SUM(A1)", "safe;" + WideMinus + "1", "1,5 - 2,5", "a;'=b",
            "a; =1", "a, \"=1", "a;\t -1",   // P70: white space behind an inner separator
        };
        // A rule's name is the player's own text, and goes through the same writer.
        var entries = typed.Select((t, i) => Custom(t, i == 0 ? "=rule" : i == 1 ? "rule;=1" : "rule " + i)).ToArray();
        var records = Parse(Export(separator, entries), separator);

        Assert.Equal(typed.Length + 1, records.Count);
        Assert.All(records, r => Assert.Equal(AlertHistoryCsv.Columns.Count, r.Count));
        for (int i = 0; i < typed.Length; i++)
        {
            var cell = records[i + 1][7];
            // The history itself already made the text one clean line (AlertHistory.Entry); the writer adds apostrophes only.
            var kept = entries[i].Text;
            Assert.True(cell.Replace("'", "") == kept.Replace("'", ""), $"{i}: more than an apostrophe changed");
            Assert.True(cell.Length - kept.Length <= kept.Count(IsTrigger), $"{i}: more apostrophes than formula starts");
        }
        Assert.Equal("'=rule", records[1][3]);
        Assert.Equal("rule;'=1", records[2][3]);
        foreach (var record in records.Skip(1))
            foreach (var cell in record)
            {
                var starts = FormulaStarts(cell).ToList();
                Assert.True(starts.Count == 0, $"a cell could start a formula ({string.Join(", ", starts)}): {cell.Replace("\t", "<tab>")}");
            }
    }

    /// <summary>T3-1: the reviewer's payloads exactly as typed, in an entry the history did not clean first (made
    /// without AlertHistory.Entry, as a later caller might), with either separator. The export stands on its own.
    /// A2-3: such an entry can hold line breaks in the middle of a field, and each is a place a cell can begin.
    /// A2-4: and so is the list separator of the PC that writes the file, whatever it is (here none, the Arabic
    /// semicolon, the Arabic comma, and one of two characters).</summary>
    [Theory]
    [InlineData(',', null)]
    [InlineData(';', null)]
    [InlineData(',', "arabic semicolon")]
    [InlineData(',', "arabic comma")]
    [InlineData(',', "||")]
    public void TheReviewersPayloads_StayHarmlessWithEitherSeparator_EvenInAnEntryNobodyCleaned(char separator, string? pcListsWith)
    {
        string? own = pcListsWith switch { "arabic semicolon" => ((char)0x061B).ToString(), "arabic comma" => ((char)0x060C).ToString(), _ => pcListsWith };
        var payloads = new List<string>
        {
            "x;=cmd|' /C calc'!A0;", "\"=cmd|' /C calc'!A0", "\t=1+1", "\n=1+1", "\r\n=1+1", "\r=1+1", WideEquals + "SUM(1;2)", Bom + "=1+1",
            ZeroWidth + "=1+1", " =1+1", "x,=1+1", "x\t=1+1", "x;\"=1+1", "x;" + WidePlus + "1", "-1,+2;@3",
            // A2-3: line breaks in the middle of a field.
            "x\n=1+1", "x\r\n=1+1", "x\r=1+1", "x\n\"=cmd|' /C calc'!A0", "a\n+1\r\n-2\r@3", "x\n\t=1", "x\n\r\n" + WideEquals + "1", "x;\n=1", "x\n,@y",
        };
        if (own != null)
            payloads.AddRange(new[] { "x" + own + "=cmd|' /C calc'!A0", "x" + own + "\"+1", own + "-1", "x" + own + "\t@y", "x" + own + WideAt + "y", "a" + own + "b" + own + "=1" });
        var entries = payloads.Select(p => new AlertHistoryEntry(Noon, p, "attack", "critical", p, AlertOutcome.Shown, p, p)).ToArray();

        var records = Parse(AlertHistoryCsv.Text(AlertHistoryCsv.Columns, entries, e => e.Source, s => s, o => o.ToString(), TimeZoneInfo.Utc, separator, own), separator);

        Assert.Equal(payloads.Count + 1, records.Count);
        for (int i = 0; i < payloads.Count; i++)
        {
            var record = records[i + 1];
            Assert.Equal(AlertHistoryCsv.Columns.Count, record.Count);
            foreach (int column in new[] { 2, 3, 5, 7 })                 // character, alert, system, matched text: the payload each time
            {
                Assert.True(record[column].Replace("'", "") == payloads[i].Replace("'", ""), $"payload {i}, column {column}: more than an apostrophe changed");
                Assert.True(record[column].Length - payloads[i].Length <= payloads[i].Count(IsTrigger), $"payload {i}, column {column}: more apostrophes than formula starts");
                var starts = FormulaStarts(record[column], own).ToList();
                Assert.True(starts.Count == 0, $"payload {i}, column {column} could start a formula: {string.Join(", ", starts)}");
            }
        }
    }

    private static AlertHistoryEntry Raw(string text) => new(Noon, "Fixture Alpha", "custom:ab12cd34", "critical", "HED-GP", AlertOutcome.Shown, "Cyno watch", text);

    /// <summary>The matched-text cell of a file written on a PC whose list separator is <paramref name="listSeparator"/>
    /// (the file itself is written with commas), for an entry nobody cleaned.</summary>
    private static string Cell(string typed, string? listSeparator) =>
        Parse(AlertHistoryCsv.Text(AlertHistoryCsv.Columns, new[] { Raw(typed) }, e => e.Source, s => s, o => o.ToString(), TimeZoneInfo.Utc, ',', listSeparator), ',')[1][7];

    /// <summary>A2-4: a PC can list with something that is neither a comma nor a semicolon: an Arabic or Persian Windows
    /// with the Arabic semicolon (U+061B) or the Arabic comma (U+060C), or whatever its owner typed into the Region
    /// settings. The file is written with commas all the same (rule 3), but a spreadsheet on that PC may split a line
    /// at the PC's own separator, so the writer is told it and takes it for one more place a cell can begin.</summary>
    [Theory]
    [InlineData(0x061B)]
    [InlineData(0x060C)]
    public void ThePcsOwnListSeparator_IsOneMorePlaceACellCanBegin(int codePoint)
    {
        string own = ((char)codePoint).ToString();
        Assert.Equal("x" + own + "'=cmd|' /C calc'!A0", Cell("x" + own + "=cmd|' /C calc'!A0", own));
        Assert.Equal("x" + own + "'+1" + own + "'-2" + own + "'@y", Cell("x" + own + "+1" + own + "-2" + own + "@y", own));
        Assert.Equal("x" + own + "\"\"'=1+1", Cell("x" + own + "\"\"=1+1", own));       // quotes between hide nothing
        Assert.Equal("x" + own + "'\t'=1", Cell("x" + own + "\t=1", own));             // a tab behind it is a start of its own
        Assert.Equal(own + "'=1", Cell(own + "=1", own));                              // the field's first character
        Assert.Equal(own + own + "'" + WideEquals + "1", Cell(own + own + WideEquals + "1", own));
        Assert.Equal("x" + own + " '=1+1", Cell("x" + own + " =1+1", own));            // white space is looked past behind it as behind a comma (P70)
        Assert.Equal("x" + own + "y=1+1", Cell("x" + own + "y=1+1", own));
        Assert.Equal("1" + own + "5 - 2" + own + "5", Cell("1" + own + "5 - 2" + own + "5", own));   // ordinary text stays as typed

        // On a PC that lists with something else, that character is a letter like any other.
        string theOther = ((char)(codePoint == 0x061B ? 0x060C : 0x061B)).ToString();
        foreach (var other in new[] { ",", ";", "", null, "|", theOther })
            Assert.Equal("x" + own + "=1+1", Cell("x" + own + "=1+1", other));

        // The file is written with the separator that was asked for, whatever the PC's own is: never with that one.
        var entry = AlertHistory.Entry(Noon, "Fixture Alpha", "attack", "critical", "Jita", AlertOutcome.Muted);
        foreach (char separator in new[] { ',', ';' })
            Assert.Equal(
                ("Time (UTC),Local time,Character,Alert,Severity,System,Outcome,Text,Alert key,Sound held\r\n" +
                 "2026-10-10 12:00:00,2026-10-10 12:00:00,Fixture Alpha,Under attack,critical,Jita,Muted,,attack,\r\n").Replace(',', separator),
                AlertHistoryCsv.Text(AlertHistoryCsv.Columns, new[] { entry }, _ => "Under attack", s => s, o => o.ToString(), TimeZoneInfo.Utc, separator, own));
    }

    /// <summary>A2-4: whatever a PC lists with (two characters, a space, a tab, a quote, a sign that starts a formula
    /// itself), telling the writer only ever adds apostrophes: every one it sets without being told is still set, so
    /// no formula that was caught gets through, and nothing but apostrophes is added.</summary>
    [Fact]
    public void WhateverThePcListsWith_OnlyApostrophesAreAdded_AndNoneIsLost()
    {
        var typed = new[]
        {
            "=1+1", " =1+1", " " + ZeroWidth + "=1+1", "\t=1", "x;=1", "x,\"+1", "x\n-1", "a b =c", "a||=1", "a|b|=1", "a::=1", "a:=1", "x -1", "-1 -2", "x\"=1",
            "a'=1", "x @y", "", "plain text",
        };
        foreach (var own in new[] { "||", "::", " ", "\t", "\"", "'", "-", "=", "a", ZeroWidth, ((char)0x061B).ToString() })
            foreach (var text in typed)
            {
                string without = Cell(text, null), with = Cell(text, own);
                string what = $"\"{text}\" on a PC that lists with \"{own}\"";
                Assert.True(with.Replace("'", "") == text.Replace("'", ""), what + ": more than an apostrophe changed");
                Assert.True(with.Length >= without.Length, what + ": an apostrophe was lost");
                Assert.True(with.Length - text.Length <= text.Count(IsTrigger), what + ": more apostrophes than formula starts");
                Assert.Empty(FormulaStarts(with));
            }
        Assert.Equal("a||'=1", Cell("a||=1", "||"));                                    // behind the whole of a separator of two characters
        Assert.Equal("a|b|=1", Cell("a|b|=1", "||"));                                   // not behind half of it
        Assert.Equal("a b '=c", Cell("a b =c", " "));
        Assert.Equal(" " + ZeroWidth + "'=1+1", Cell(" " + ZeroWidth + "=1+1", " "));   // at the field's start white space is looked past all the same
    }

    /// <summary>The check above must itself see a formula where there is one, or it proves nothing.</summary>
    [Theory]
    [InlineData("=1")]
    [InlineData(" =1")]
    [InlineData("\"=1")]
    [InlineData("\t")]
    [InlineData("x;=1")]
    [InlineData("x,\"+1")]
    [InlineData("x\t@a")]
    [InlineData("x\n=1")]
    [InlineData("x\r\n\"+1")]
    [InlineData("x\r@a")]
    [InlineData("x; =1")]                                                // white space between the separator and the formula hides nothing
    [InlineData("x,\t \"-1")]
    public void TheHarmlessCellCheck_SeesAFormulaStart(string cell) => Assert.NotEmpty(FormulaStarts(cell));

    [Fact]
    public void TheHarmlessCellCheck_SeesAFormulaStartBehindThePcsOwnSeparator()
    {
        Assert.NotEmpty(FormulaStarts("x|=1", "|"));
        Assert.NotEmpty(FormulaStarts("x||\"-1", "||"));
        Assert.Empty(FormulaStarts("x|=1"));
        Assert.Empty(FormulaStarts("x|=1", "||"));
        Assert.Empty(FormulaStarts("x|'=1", "|"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("'=1")]
    [InlineData(" '=1")]
    [InlineData("x;'=1")]
    [InlineData("x; '=1")]
    [InlineData("x; y =1")]
    [InlineData("a-b=c")]
    [InlineData("x\n'=1")]
    [InlineData("one\ntwo\r\nthree")]
    public void TheHarmlessCellCheck_LeavesTextAlone(string cell) => Assert.Empty(FormulaStarts(cell));

    [Fact]
    public void TheFile_IsUtf8WithAByteOrderMark_SoExcelReadsEveryName()
    {
        using var dir = new TempDir();
        var path = dir.File("history.csv");
        AlertHistoryCsv.Write(path, Export(',', Custom("日本語")));
        var bytes = File.ReadAllBytes(path);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes.Take(3));
        Assert.Contains("日本語", new UTF8Encoding(false).GetString(bytes));
        File.WriteAllText(path, "old");
        AlertHistoryCsv.Write(path, "new");                          // the player picked the name: an old file is replaced
        Assert.Equal("new", File.ReadAllText(path));
    }

    /// <summary>A small RFC 4180 reader, for the test above: records of fields; quotes may hold separators, line breaks
    /// and doubled quotes.</summary>
    private static List<List<string>> Parse(string csv, char separator)
    {
        var records = new List<List<string>>();
        var record = new List<string>();
        var field = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < csv.Length; i++)
        {
            char c = csv[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < csv.Length && csv[i + 1] == '"') { field.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else field.Append(c);
            }
            else if (c == '"' && field.Length == 0) quoted = true;
            else if (c == separator) { record.Add(field.ToString()); field.Clear(); }
            else if (c == '\r' && i + 1 < csv.Length && csv[i + 1] == '\n')
            {
                record.Add(field.ToString());
                field.Clear();
                records.Add(record);
                record = new List<string>();
                i++;
            }
            else field.Append(c);
        }
        Assert.False(quoted, "the file ends inside a quoted field");
        Assert.True(field.Length == 0 && record.Count == 0, "the file doesn't end with a record end");
        return records;
    }
}
