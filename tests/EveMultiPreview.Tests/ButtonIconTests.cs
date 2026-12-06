using System.IO;
using System.Linq;
using System.Windows.Media.Imaging;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>Plan 38 (IDEAS #15), Task 4: the pictures on the Stream Deck shortcuts. Initials, the ICO wrapper, the verb glyphs and
/// the PNG are checked here without a screen (the pixels are ShellRenderButtonIconTests). Names are player text, so odd ones
/// (one word, other scripts, surrogate pairs, underscores, digits, emoji, lone surrogates) must give a drawable answer and never
/// throw.</summary>
public class ButtonIconTests
{
    [Theory]
    [InlineData("Fixture Alpha", "FA")]
    [InlineData("Fixture", "FI")]
    [InlineData("Fixture-Bravo", "FB")]
    [InlineData("fixture alpha", "FA")]                          // upper-case
    [InlineData("Fixture Alpha Charlie", "FA")]                  // only the first two words
    [InlineData("", "?")]
    [InlineData("   ", "?")]
    [InlineData("- -", "?")]
    [InlineData("Fixture_Alpha", "FI")]                          // an underscore is no word break: one word, two letters
    [InlineData("_Fixture", "FI")]
    [InlineData("Fixture 2", "F2")]
    [InlineData("007", "00")]
    [InlineData("O'Brien", "OB")]
    [InlineData("Bob -", "BO")]                                  // the dash is no word
    [InlineData("- Bob Smith", "BS")]
    [InlineData("\u5C71\u7530\u592A\u90CE", "\u5C71\u7530")]     // CJK: first two characters
    [InlineData("\u0418\u0432\u0430\u043D \u041F\u0435\u0442\u0440\u043E\u0432", "\u0418\u041F")]   // Cyrillic, upper-cased
    [InlineData("\U00020BB7\u91CE\u5BB6", "\U00020BB7\u91CE")]   // a letter outside the BMP stays whole
    [InlineData("\U00020BB7 \U00020BB8", "\U00020BB7\U00020BB8")]
    [InlineData("\U0001F600", "?")]                            // an emoji is no letter
    [InlineData("\U0001F600 Bob", "BO")]
    [InlineData("\uD800", "?")]                                  // a lone surrogate is nothing
    [InlineData("\uD800Bob", "BO")]
    [InlineData("Bob\uDC00", "BO")]
    [InlineData("e\u0301cole", "E\u0301C")]                      // a letter keeps its accent mark
    public void Initials_TwoWords_OneWord_Hyphen_Emoji_Empty(string name, string expected) =>
        Assert.Equal(expected, ButtonIcon.Initials(name));

    [Fact]
    public void Initials_Null_IsAQuestionMark() => Assert.Equal("?", ButtonIcon.Initials(null));

    [Fact]
    public void Initials_AHugeName_IsStillTwoLetters_AndWellFormed()
    {
        var huge = new string('a', 200_000) + " " + new string('\uD842', 3);
        Assert.Equal("AA", ButtonIcon.Initials(huge));
        foreach (var odd in new[] { "\uD800\uD800", "\uDC00\uD800", "\u0301", "\u200D", "\0", "a\0b", "\r\n" })
        {
            var result = ButtonIcon.Initials(odd);
            Assert.NotEmpty(result);
            Assert.True(IsWellFormed(result), $"'{odd.Length}-char input gave a broken pair");
        }
    }

    private static bool IsWellFormed(string s)
    {
        for (int i = 0; i < s.Length; i++)
        {
            if (char.IsHighSurrogate(s[i])) { if (i + 1 >= s.Length || !char.IsLowSurrogate(s[i + 1])) return false; i++; }
            else if (char.IsLowSurrogate(s[i])) return false;
        }
        return true;
    }

    private static byte[] FakePng(int width, int height)
    {
        var png = new byte[33];
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }.CopyTo(png, 0);
        png[11] = 13; png[12] = (byte)'I'; png[13] = (byte)'H'; png[14] = (byte)'D'; png[15] = (byte)'R';
        png[18] = (byte)(width >> 8); png[19] = (byte)width; png[22] = (byte)(height >> 8); png[23] = (byte)height;
        for (int i = 24; i < png.Length; i++) png[i] = (byte)i;
        return png;
    }

    [Fact]
    public void Ico_HeaderEntryAndPngSignatureAtOffset22()
    {
        var png = FakePng(256, 256);
        var ico = ButtonIcon.Ico(png);
        Assert.Equal(22 + png.Length, ico.Length);
        Assert.Equal(new byte[] { 0, 0, 1, 0, 1, 0 }, ico[..6]);
        // width 0, height 0 (= 256), colours 0, reserved 0, planes 1, bits 32, size, offset 22
        Assert.Equal(new byte[] { 0, 0, 0, 0, 1, 0, 32, 0 }, ico[6..14]);
        Assert.Equal(png.Length, BitConverter.ToInt32(ico, 14));
        Assert.Equal(22, BitConverter.ToInt32(ico, 18));
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, ico[22..26]);
        Assert.Equal(png, ico[22..]);
    }

    [Fact]
    public void Ico_ASmallerPicture_StatesItsSize_AndNotAPngIsRefused()
    {
        var ico = ButtonIcon.Ico(FakePng(64, 48));
        Assert.Equal(64, ico[6]);
        Assert.Equal(48, ico[7]);
        Assert.Throws<ArgumentException>(() => ButtonIcon.Ico(new byte[] { 1, 2, 3 }));
        Assert.Throws<ArgumentException>(() => ButtonIcon.Ico(null!));
        Assert.Throws<ArgumentException>(() => ButtonIcon.Ico(new byte[40]));
    }

    [Fact]
    public void For_EveryNamelessVerbWithASwitch_HasAnIcon()
    {
        var verbs = Enum.GetValues<RemoteVerb>().Where(v => RemoteCommand.SwitchOf(v).Length > 0 && !RemoteCommand.TakesName(v)).ToList();
        Assert.True(verbs.Count >= 15, "the allow-list shrank?");
        foreach (var verb in verbs)
        {
            var (text, glyph) = ButtonIcon.For(verb);
            Assert.NotEmpty(text);
            Assert.True(glyph, $"{verb} has no glyph");
        }
    }

    [Theory]
    [InlineData(RemoteVerb.CycleGroup, "\uE72A")]
    [InlineData(RemoteVerb.CycleGroupBack, "\uE72B")]
    [InlineData(RemoteVerb.PreviousClient, "\uE7A7")]
    [InlineData(RemoteVerb.LastAlert, "\uEA8F")]
    [InlineData(RemoteVerb.DoNotDisturb, "\uE708")]
    [InlineData(RemoteVerb.FocusMode, "\uE71D")]
    [InlineData(RemoteVerb.OpenSettings, "\uE713")]
    [InlineData(RemoteVerb.OpenFleetBoard, "\uE716")]
    [InlineData(RemoteVerb.OpenAlertHistory, "\uE81C")]
    [InlineData(RemoteVerb.NameBar, "\uE8A9")]
    [InlineData(RemoteVerb.NameBarOn, "\uE8A9")]
    [InlineData(RemoteVerb.NameBarOff, "\uE8A9")]
    [InlineData(RemoteVerb.MarkAlertsSeen, "\uE8FB")]
    [InlineData(RemoteVerb.MinimizeClients, "\uE921")]
    [InlineData(RemoteVerb.RestoreClients, "\uE923")]
    public void For_TheNamedVerbs_UseThePlansCodePoints(RemoteVerb verb, string glyph) =>
        Assert.Equal((glyph, true), ButtonIcon.For(verb));

    [Fact]
    public void EveryGlyph_IsInTheIconFontWindowsHas()
    {
        var missing = Enum.GetValues<RemoteVerb>().Select(v => (Verb: v, Glyph: ButtonIcon.GlyphOf(v))).Where(x => x.Glyph != null && !ButtonIcon.IconFontHas(x.Glyph))
            .Select(x => x.Verb.ToString()).ToList();
        Assert.Empty(missing);
        Assert.False(ButtonIcon.IconFontHas("\u4E2D"), "a CJK character is not in the icon font");
        Assert.False(ButtonIcon.IconFontHas(""));
    }

    [Fact]
    public void For_AGlyphTheFontLacks_FallsBackToTheVerbsFirstLetter_AsText()
    {
        // The capitals of the verb's name, so the Cycle verbs do not all collapse into one letter.
        Assert.Equal(("CG", false), ButtonIcon.For(RemoteVerb.CycleGroup, _ => false));
        Assert.Equal(("CGB", false), ButtonIcon.For(RemoteVerb.CycleGroupBack, _ => false));
        Assert.Equal(("CA", false), ButtonIcon.For(RemoteVerb.CycleAll, _ => false));
        Assert.Equal(("MAS", false), ButtonIcon.For(RemoteVerb.MarkAlertsSeen, _ => false));
        Assert.Equal(("M30", false), ButtonIcon.For(RemoteVerb.Mute30, _ => false));
        Assert.Equal(("\uE713", true), ButtonIcon.For(RemoteVerb.OpenSettings, g => g == "\uE713"));
    }

    [Fact]
    public void For_FocusProfileAndTheQueries_HaveNoGlyphOfTheirOwn()
    {
        foreach (var (verb, label) in new[] { (RemoteVerb.Focus, "F"), (RemoteVerb.Profile, "P"), (RemoteVerb.ListCharacters, "LC"), (RemoteVerb.State, "S"), (RemoteVerb.LiveState, "LS") })
        {
            Assert.Null(ButtonIcon.GlyphOf(verb));
            var (text, glyph) = ButtonIcon.For(verb);
            Assert.False(glyph);
            Assert.Equal(label, text);
        }
    }

    [Theory]
    [InlineData("#4FC3F7", "#111111")]
    [InlineData("#4fc3f7", "#111111")]
    [InlineData("#101820", "#FFFFFF")]
    [InlineData("#808080", "#111111")]     // just above the middle: the dark text reads better
    [InlineData("#767676", "#FFFFFF")]     // just below it
    [InlineData(null, "#FFFFFF")]          // the default grey is dark
    [InlineData("teal", "#FFFFFF")]        // not a colour: the default
    [InlineData("#12345", "#FFFFFF")]
    public void TextColourFor_PicksTheHigherContrast(string? background, string expected) =>
        Assert.Equal(expected, ButtonIcon.TextColourFor(background));

    [Fact]
    public void FileName_IsAHashOfWhatIsDrawn_AndSafeWhateverTheNameIs()
    {
        // The colour is canonical before it is hashed: any case of #RRGGBB, and a missing or bad one, is the same name as its
        // canonical form (the default grey is #3A3A3A).
        Assert.Equal("0f898442bebc.ico", ButtonIcon.FileName("FA", false, "#4FC3F7"));
        Assert.Equal("0f898442bebc.ico", ButtonIcon.FileName("FA", false, "#4fc3f7"));
        Assert.Equal("0f898442bebc.ico", ButtonIcon.FileName("FA", false, "4fc3f7"));
        Assert.Equal("5f394609164d.ico", ButtonIcon.FileName("FA", false, null));
        Assert.Equal("5f394609164d.ico", ButtonIcon.FileName("FA", false, "teal"));
        Assert.Equal("5f394609164d.ico", ButtonIcon.FileName("FA", false, "#12345"));
        Assert.Equal("5f394609164d.ico", ButtonIcon.FileName("FA", false, "#3a3a3a"));
        Assert.Equal("a82a312a07ca.ico", ButtonIcon.FileName("FA", false, "#4FC3F7", IconBadge.Off));
        Assert.NotEqual(ButtonIcon.FileName("FA", false, null), ButtonIcon.FileName("FA", true, null));
        Assert.NotEqual(ButtonIcon.FileName("FA", false, null), ButtonIcon.FileName("FB", false, null));
        Assert.NotEqual(ButtonIcon.FileName("FA", false, null, IconBadge.On), ButtonIcon.FileName("FA", false, null, IconBadge.Off));
        foreach (var text in new[] { "CON", "..\\..\\x", "a/b", "NUL.", "<>:\"|?*", "\uD800", "" })
        {
            var name = ButtonIcon.FileName(text, false, "#112233");
            Assert.Matches("^[0-9a-f]{12}\\.ico$", name);
        }
    }

    [Fact]
    public void BadgeOf_MarksOnOffAndThirty_AndNothingElse()
    {
        Assert.Equal(IconBadge.On, ButtonIcon.BadgeOf(RemoteVerb.DoNotDisturbOn));
        Assert.Equal(IconBadge.On, ButtonIcon.BadgeOf(RemoteVerb.FocusModeOn));
        Assert.Equal(IconBadge.On, ButtonIcon.BadgeOf(RemoteVerb.NameBarOn));
        Assert.Equal(IconBadge.Off, ButtonIcon.BadgeOf(RemoteVerb.DoNotDisturbOff));
        Assert.Equal(IconBadge.Off, ButtonIcon.BadgeOf(RemoteVerb.FocusModeOff));
        Assert.Equal(IconBadge.Off, ButtonIcon.BadgeOf(RemoteVerb.NameBarOff));
        Assert.Equal(IconBadge.Thirty, ButtonIcon.BadgeOf(RemoteVerb.Mute30));
        foreach (var plain in new[] { RemoteVerb.DoNotDisturb, RemoteVerb.FocusMode, RemoteVerb.NameBar, RemoteVerb.Mute, RemoteVerb.Unmute, RemoteVerb.CycleGroup, RemoteVerb.Focus })
            Assert.Equal(IconBadge.None, ButtonIcon.BadgeOf(plain));
    }

    [Fact]
    public void VerbsThatShareAGlyph_LookDifferent_AndAreDifferentFiles()
    {
        var shared = Enum.GetValues<RemoteVerb>().Where(v => ButtonIcon.GlyphOf(v) != null)
            .GroupBy(v => ButtonIcon.GlyphOf(v)).Where(g => g.Count() > 1).Select(g => g.ToList()).ToList();
        Assert.True(shared.Count >= 4, "do-not-disturb, focus mode, name bar and mute share a glyph each");
        foreach (var verbs in shared)
        {
            var looks = verbs.Select(v => (Verb: v, Png: ButtonIcon.RenderPng(ButtonIcon.For(v).Text, true, "#4FC3F7", 96, ButtonIcon.BadgeOf(v)),
                File: ButtonIcon.FileName(ButtonIcon.For(v).Text, true, "#4FC3F7", ButtonIcon.BadgeOf(v)))).ToList();
            for (int i = 0; i < looks.Count; i++)
                for (int j = i + 1; j < looks.Count; j++)
                {
                    Assert.False(looks[i].Png.SequenceEqual(looks[j].Png), $"{looks[i].Verb} and {looks[j].Verb} look the same");
                    Assert.NotEqual(looks[i].File, looks[j].File);
                }
        }
    }

    [Fact]
    public void RenderPng_AndIco_LoadAs256IconsInWindows() => Sta.Run(() =>
    {
        var ico = ButtonIcon.Ico(ButtonIcon.RenderPng("FA", false, "#4FC3F7", 256, IconBadge.Off));
        using (var icon = new System.Drawing.Icon(new MemoryStream(ico)))
        {
            Assert.Equal(256, icon.Width);
            Assert.Equal(256, icon.Height);
        }
        var frame = new IconBitmapDecoder(new MemoryStream(ico), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        Assert.Equal(256, frame.PixelWidth);
        Assert.Equal(256, frame.PixelHeight);
    });

    [Fact]
    public void RenderPng_IsAPngOfTheAskedSize() => Sta.Run(() =>
    {
        var png = ButtonIcon.RenderPng("FA", false, "#4FC3F7");
        var frame = new PngBitmapDecoder(new MemoryStream(png), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        Assert.Equal(256, frame.PixelWidth);
        Assert.Equal(256, frame.PixelHeight);
        var small = new PngBitmapDecoder(new MemoryStream(ButtonIcon.RenderPng("FA", false, null, 72)), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        Assert.Equal(72, small.PixelWidth);
        var tooBig = new PngBitmapDecoder(new MemoryStream(ButtonIcon.RenderPng("FA", false, null, 4096)), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        Assert.Equal(256, tooBig.PixelWidth);   // an icon is at most 256
    });

    [Fact]
    public void RenderPng_SameInput_SameBytes_OnAnyThread_AndTheInputsMatter()
    {
        var a = ButtonIcon.RenderPng("FA", false, "#4FC3F7", 96);   // this test thread is not STA
        var b = ButtonIcon.RenderPng("FA", false, "#4FC3F7", 96);
        Assert.Equal(a, b);
        byte[]? onSta = null;
        Sta.Run(() => onSta = ButtonIcon.RenderPng("FA", false, "#4FC3F7", 96));
        Assert.Equal(a, onSta);
        Assert.NotEqual(a, ButtonIcon.RenderPng("FB", false, "#4FC3F7", 96));
        Assert.NotEqual(a, ButtonIcon.RenderPng("FA", false, "#4FC3F8", 96));
        Assert.NotEqual(ButtonIcon.RenderPng("\uE713", true, "#4FC3F7", 96), ButtonIcon.RenderPng("\uE713", false, "#4FC3F7", 96));
        Assert.Equal(ButtonIcon.RenderPng("FA", false, null, 96), ButtonIcon.RenderPng("FA", false, "not a colour", 96));   // the default grey
        var ico = ButtonIcon.Ico(a);
        Assert.Equal(a, ico[22..]);
    }

    [Fact]
    public void RenderPng_OddText_NeverThrows_AndIsStillAPng()
    {
        var odd = new[]
        {
            "", "?", "\uD800", "\U0001F600", "\U00020BB7\u91CE", "\u5C71\u7530", "\u0418\u041F", "a_b", "<>:\"/\\|?*",
            "{0}", "%s", new string('W', 5000), new string('\uD83D', 3) + "x", "e\u0301e\u0301e\u0301e\u0301e\u0301e\u0301e\u0301e\u0301e\u0301e\u0301",
        };
        foreach (var text in odd)
            foreach (var glyph in new[] { false, true })
            {
                var png = ButtonIcon.RenderPng(text, glyph, "#4FC3F7", 64);
                Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, png[..4]);
            }
        Assert.Equal(ButtonIcon.RenderPng("?", false, null, 64), ButtonIcon.RenderPng(null!, false, null, 64));
    }
}
