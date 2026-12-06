using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>The one text cleaner (Plan 8, fix round A): text a player or another player wrote, made one harmless line.
/// The alert history uses it for every field, and the custom rules for names, characters and matched text, so all of
/// them must get the same result. No invisible character and no Unicode escape stands in this file: each odd character
/// is made from its number.</summary>
public class PlainTextTests
{
    private static string C(int codePoint) => char.ConvertFromUtf32(codePoint);

    private static readonly string Emoji = C(0x1F600);            // one character, two UTF-16 units
    private const char HighHalf = (char)0xD83D, LowHalf = (char)0xDE00;

    private static bool IsFormat(string text, int index) =>
        CharUnicodeInfo.GetUnicodeCategory(text, index) == UnicodeCategory.Format;

    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("   ", "")]
    [InlineData("Fixture Alpha", "Fixture Alpha")]
    [InlineData("Echo O'Fixture > =cmd|' /C calc'!A0 <b>{0}</b> \"x\" 100%", "Echo O'Fixture > =cmd|' /C calc'!A0 <b>{0}</b> \"x\" 100%")]
    [InlineData("日本語 한국어 中文，你好。", "日本語 한국어 中文，你好。")]
    [InlineData("Ünïcödé Привет ελληνικά", "Ünïcödé Привет ελληνικά")]
    [InlineData("  padded  ", "padded")]
    [InlineData("a  b   c", "a b c")]
    public void PlainAsciiAndCjkText_ComesThroughUnchanged_ButForSpacesAtTheEndsAndRunsOfThem(string? text, string clean) =>
        Assert.Equal(clean, PlainText.OneLine(text, 200));

    [Fact]
    public void EveryControlCharacter_BecomesASpace()
    {
        var controls = Enumerable.Range(0, 0x10000).Select(i => (char)i).Where(char.IsControl).ToList();
        Assert.Equal(65, controls.Count);                             // U+0000 to U+001F, and U+007F to U+009F
        foreach (char c in controls)
            Assert.True(PlainText.OneLine("a" + c + "b", 10) == "a b", $"U+{(int)c:X4}");
        Assert.Equal("one two three", PlainText.OneLine("one\r\ntwo\tthree\0", 100));   // a line break is one space, not two
    }

    [Theory]
    [InlineData(0x2028)]    // line separator
    [InlineData(0x2029)]    // paragraph separator
    [InlineData(0x00A0)]    // no-break space
    [InlineData(0x2003)]    // em space
    [InlineData(0x3000)]    // ideographic space
    [InlineData(0x0085)]    // next line
    public void LineSeparatorsAndOtherWhiteSpace_BecomeOneSpace(int codePoint)
    {
        Assert.Equal("a b", PlainText.OneLine("a" + C(codePoint) + "b", 10));
        Assert.Equal("a b", PlainText.OneLine("a " + C(codePoint) + C(codePoint) + " b", 10));
        Assert.Equal("ab", PlainText.OneLine(C(codePoint) + "ab" + C(codePoint), 10));
    }

    [Fact]
    public void EveryFormatCharacter_IsDropped()
    {
        var format = Enumerable.Range(0, 0x10000).Where(i => !char.IsSurrogate((char)i))
            .Where(i => char.GetUnicodeCategory((char)i) == UnicodeCategory.Format).ToList();
        // The ones a row could be dressed up with: zero-width space and joiners, the marks and overrides that turn the
        // reading direction round, the isolates, the byte order mark, the soft hyphen, the word joiner.
        foreach (int named in new[] { 0x200B, 0x200C, 0x200D, 0x200E, 0x200F, 0x202A, 0x202B, 0x202C, 0x202D, 0x202E,
                                      0x2066, 0x2067, 0x2068, 0x2069, 0xFEFF, 0x00AD, 0x2060, 0x061C })
            Assert.Contains(named, format);
        foreach (int i in format)
            Assert.True(PlainText.OneLine("a" + (char)i + "b", 10) == "ab", $"U+{i:X4}");
        // Beyond the first 65,536 too: a language tag, a tag letter, a musical format control.
        foreach (int beyond in new[] { 0xE0001, 0xE0041, 0x1D173 })
            Assert.True(PlainText.OneLine("a" + C(beyond) + "b", 10) == "ab", $"U+{beyond:X}");
        // A text of nothing else is empty: a name made of them is no name.
        Assert.Equal("", PlainText.OneLine(C(0x200B) + C(0x202E) + C(0xFEFF) + " " + C(0x2060), 40));
        // Dropping one between two spaces leaves one space.
        Assert.Equal("a b", PlainText.OneLine("a " + C(0x200B) + " b", 10));
    }

    [Fact]
    public void HalfOfATwoUnitCharacter_IsDropped_AndAWholeOneStays()
    {
        Assert.Equal("ab", PlainText.OneLine("a" + HighHalf + "b", 10));          // a high half with no low half
        Assert.Equal("ab", PlainText.OneLine("a" + LowHalf + "b", 10));           // a low half with no high half
        Assert.Equal("ab", PlainText.OneLine("a" + LowHalf + HighHalf + "b", 10)); // the halves the wrong way round
        Assert.Equal("a", PlainText.OneLine("a" + HighHalf, 10));                  // a high half at the very end
        Assert.Equal("a" + Emoji + "b", PlainText.OneLine("a" + Emoji + "b", 10));
        Assert.Equal(Emoji, PlainText.OneLine(HighHalf + Emoji + LowHalf, 10));
        // Two halves with a dropped character between them stay two halves: they are not joined into a new character.
        Assert.Equal("ab", PlainText.OneLine("a" + HighHalf + C(0x200B) + LowHalf + "b", 10));
    }

    /// <summary>A2-8, why the half is dropped before a text is kept. The JSON writer does not refuse half a character
    /// (the cleaner's comment said it did): it writes U+FFFD, the replacement character, in its place. A history line
    /// written with one would read back as another text than the one in memory.</summary>
    [Fact]
    public void TheJsonWriter_PutsAReplacementCharacterWhereHalfACharacterStood_SoTheCleanerDropsTheHalfFirst()
    {
        var noon = new DateTime(2026, 10, 10, 12, 0, 0, DateTimeKind.Utc);
        var uncleaned = new AlertHistoryEntry(noon, "a" + HighHalf + "b", "attack", "critical", "", AlertOutcome.Shown, "", "");
        string backslash = ((char)0x5C).ToString(), replacement = ((char)0xFFFD).ToString();

        var line = AlertHistory.Line(uncleaned);                                   // written, not refused
        Assert.Contains("\"c\":\"a" + backslash + "uFFFDb\"", line);
        Assert.Equal("a" + replacement + "b", AlertHistory.Parse(line)!.Character);  // and read back as something else

        var cleaned = AlertHistory.Entry(noon, "a" + HighHalf + "b", "attack", "critical", "", AlertOutcome.Shown);
        Assert.Equal("ab", cleaned.Character);
        Assert.Equal(cleaned, AlertHistory.Parse(AlertHistory.Line(cleaned)));
        var comment = System.IO.File.ReadAllText(RepoPaths.File("Services", "PlainText.cs"));
        Assert.DoesNotContain("refuses it.", comment);
        Assert.Contains("it writes U+FFFD", comment);
    }

    [Fact]
    public void TheCut_NeverSplitsATwoUnitCharacter_AndLeavesNoSpaceAtTheEnd()
    {
        Assert.Equal("abc", PlainText.OneLine("abcdef", 3));
        Assert.Equal("abcdef", PlainText.OneLine("abcdef", 6));
        var nine = new string('x', 9);
        Assert.Equal(nine, PlainText.OneLine(nine + Emoji, 10));                   // the cut would fall between the halves
        Assert.Equal(nine + Emoji, PlainText.OneLine(nine + Emoji, 11));
        Assert.Equal("", PlainText.OneLine(Emoji, 1));
        Assert.Equal("ab", PlainText.OneLine("ab cd", 3));                         // not "ab " with a space at the end
        Assert.Equal("ab", PlainText.OneLine("ab " + Emoji, 4));                   // back off the half, then the space
        Assert.Equal("ab", PlainText.OneLine("   ab   cd", 2));                    // trimmed first, then cut
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public void NoRoom_GivesAnEmptyText(int max) => Assert.Equal("", PlainText.OneLine("Fixture Alpha", max));

    /// <summary>It never throws, whatever limit it is handed: the largest one there is means "no limit".</summary>
    [Theory]
    [InlineData(int.MaxValue)]
    [InlineData(int.MaxValue - 1)]
    [InlineData(1_000_000)]
    public void AnyRoom_IsFine(int max)
    {
        Assert.Equal("Fixture Alpha", PlainText.OneLine("  Fixture \r\n Alpha  ", max));
        Assert.Equal("", PlainText.OneLine("", max));
    }

    /// <summary>A family emoji is three people joined by zero-width joiners (U+200D). The joiner is a format character
    /// and is dropped, so the family shows as its three people: accepted, and said in the cleaner's own comment.</summary>
    [Fact]
    public void AnEmojiJoinedByZeroWidthJoiners_ShowsAsItsParts()
    {
        string man = C(0x1F468), woman = C(0x1F469), girl = C(0x1F467), joiner = C(0x200D);
        Assert.Equal(man + woman + girl, PlainText.OneLine(man + joiner + woman + joiner + girl, 40));
        Assert.Equal(man + woman, PlainText.OneLine(man + joiner + woman + joiner + girl, 5));   // the third would be cut in half
    }

    [Fact]
    public void AVeryLongText_IsOnlyReadAsFarAsItIsKept()
    {
        Assert.Equal(new string('x', 10), PlainText.OneLine(new string('x', 5_000_000), 10));
        Assert.Equal("", PlainText.OneLine(new string(' ', 5_000_000), 10));
        Assert.Equal("x", PlainText.OneLine(new string(' ', 100_000) + "x", 10));
    }

    /// <summary>Whatever goes in, what comes out is one line of whole characters within the limit, and cleaning it again
    /// changes nothing: an alert read back from its file is the alert that was written.</summary>
    [Fact]
    public void WhateverGoesIn_WhatComesOutIsOneCleanLine_AndCleaningItAgainChangesNothing()
    {
        var pieces = new[]
        {
            "a", "B", " ", "  ", "\t", "\r\n", "\0", "=", "é", "日", "한", Emoji, C(0x1F468), HighHalf.ToString(), LowHalf.ToString(),
            C(0x2028), C(0x2029), C(0x200B), C(0x200D), C(0x202E), C(0x2066), C(0xFEFF), C(0x00A0), C(0x3000), C(0xE0041), C(0x007F),
        };
        var random = new Random(8);                                    // the same texts on every run
        for (int n = 0; n < 4000; n++)
        {
            var text = new StringBuilder();
            for (int i = random.Next(0, 24); i > 0; i--) text.Append(pieces[random.Next(pieces.Length)]);
            int max = random.Next(0, 20);
            var clean = PlainText.OneLine(text.ToString(), max);

            Assert.True(clean.Length <= max, "longer than its limit");
            Assert.Equal(clean, clean.Trim());
            Assert.DoesNotContain("  ", clean);
            for (int i = 0; i < clean.Length; i++)
            {
                Assert.False(char.IsControl(clean[i]), "a control character");
                Assert.False(char.IsWhiteSpace(clean[i]) && clean[i] != ' ', "white space that is not a space");
                if (char.IsHighSurrogate(clean[i]))
                {
                    Assert.True(i + 1 < clean.Length && char.IsLowSurrogate(clean[i + 1]), "half a character");
                    Assert.False(IsFormat(clean, i), "a format character");
                    i++;
                }
                else
                {
                    Assert.False(char.IsLowSurrogate(clean[i]), "half a character");
                    Assert.False(IsFormat(clean, i), "a format character");
                }
            }
            Assert.Equal(clean, PlainText.OneLine(clean, max));
        }
    }

    /// <summary>Fix round A's rule for the history: the two cuts it had of its own are gone.</summary>
    [Fact]
    public void TheHistory_HasNoCleanerOfItsOwn()
    {
        var code = System.IO.File.ReadAllText(RepoPaths.File("Services", "AlertHistory.cs"));
        Assert.DoesNotContain("static string Cut(", code);
        Assert.DoesNotContain("OneLine(string? text)", code);
        Assert.Equal(6, code.Split("PlainText.OneLine(").Length - 1);   // every string field of an entry
    }
}
