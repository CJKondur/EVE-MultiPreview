using System.IO;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using EveMultiPreview.Services;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;

namespace EveMultiPreview.Tests;

/// <summary>Plan 38 (IDEAS #15), Task 4: the generated Stream Deck button icons as pixels. The background is the group colour,
/// the corners are see-through, the text is whichever of #111111 and white reads better, a long name is shrunk to fit, and
/// every verb's glyph draws something. Samples land in the test bin's snapshots folder (button-icon-*.png/.ico and a contact
/// sheet). Render class: named ShellRender so the non-render filter skips it over RDP.</summary>
public class ShellRenderButtonIconTests
{
    private sealed record Pixels(int Width, int Height, byte[] Bgra)
    {
        public Color At(int x, int y) { int i = (y * Width + x) * 4; return Color.FromArgb(Bgra[i + 3], Bgra[i + 2], Bgra[i + 1], Bgra[i]); }
    }

    private static Pixels Decode(byte[] png)
    {
        var frame = new PngBitmapDecoder(new MemoryStream(png), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        var converted = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        var data = new byte[frame.PixelWidth * frame.PixelHeight * 4];
        converted.CopyPixels(data, frame.PixelWidth * 4, 0);
        return new Pixels(frame.PixelWidth, frame.PixelHeight, data);
    }

    private static double Distance(Color a, Color b) =>
        Math.Sqrt(Math.Pow(a.R - b.R, 2) + Math.Pow(a.G - b.G, 2) + Math.Pow(a.B - b.B, 2));

    private static Color Hex(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    /// <summary>The pixel in the middle of the picture farthest from the background: the text's own colour where a stroke is
    /// solid (the icons are big and bold, so some pixels are fully covered).</summary>
    private static Color FarthestFromBackground(Pixels p, Color background)
    {
        Color best = background;
        for (int y = p.Height / 4; y < p.Height * 3 / 4; y++)
            for (int x = p.Width / 4; x < p.Width * 3 / 4; x++)
                if (Distance(p.At(x, y), background) > Distance(best, background)) best = p.At(x, y);
        return best;
    }

    private static int CountDifferent(Pixels p, Color background, int x0, int y0, int x1, int y1)
    {
        int n = 0;
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
                if (Distance(p.At(x, y), background) > 40) n++;
        return n;
    }

    private static void Save(string name, byte[] bytes)
    {
        try
        {
            var dir = Path.Combine(AppContext.BaseDirectory, "snapshots");
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, name), bytes);
        }
        catch (IOException) { /* best effort */ }
    }

    [Fact]
    public void ShellRenderButtonIcon_CentreEdgeIsTheGroupColour_AndTextContrasts() => Sta.Run(() =>
    {
        var png = ButtonIcon.RenderPng("FA", false, "#4FC3F7");
        Save("button-icon-FA-4fc3f7.png", png);
        Save("button-icon-FA-4fc3f7.ico", ButtonIcon.Ico(png));
        var p = Decode(png);
        var group = Hex("#4FC3F7");

        var edge = p.At(20, 128);
        Assert.InRange(Distance(edge, group), 0, 2 * Math.Sqrt(3));
        Assert.Equal(255, edge.A);
        Assert.Equal("#111111", ButtonIcon.TextColourFor("#4FC3F7"));
        Assert.True(Distance(FarthestFromBackground(p, group), Hex("#111111")) < 24, "the text on a light group colour is #111111");
        Assert.Equal(0, p.At(0, 0).A);          // the corner is see-through (a rounded square)
        Assert.Equal(0, p.At(255, 255).A);
    });

    [Fact]
    public void ShellRenderButtonIcon_OnADarkColour_TheTextIsWhite() => Sta.Run(() =>
    {
        var png = ButtonIcon.RenderPng("FA", false, "#101820");
        var p = Decode(png);
        Assert.Equal("#FFFFFF", ButtonIcon.TextColourFor("#101820"));
        Assert.True(Distance(FarthestFromBackground(p, Hex("#101820")), Hex("#FFFFFF")) < 24);
        // no colour at all: the default grey, white text
        var plain = Decode(ButtonIcon.RenderPng("FA", false, null));
        Assert.InRange(Distance(plain.At(20, 128), Hex("#3A3A3A")), 0, 2 * Math.Sqrt(3));
    });

    [Fact]
    public void ShellRenderButtonIcon_ALongName_IsShrunkInsideTheSquare() => Sta.Run(() =>
    {
        var bg = Hex("#4FC3F7");
        foreach (var text in new[] { "WWWWWWWW", "\u5C71\u7530\u592A\u90CE\u82B1\u5B50\u6B21\u90CE" })
        {
            var p = Decode(ButtonIcon.RenderPng(text, false, "#4FC3F7"));
            Assert.True(CountDifferent(p, bg, 70, 100, 190, 156) > 50, "the text is drawn in the middle");
            Assert.Equal(0, CountDifferent(p, bg, 0, 60, 26, 196));            // nothing in the left margin
            Assert.Equal(0, CountDifferent(p, bg, 230, 60, 256, 196));         // nor the right
        }
    });

    [Theory]
    [InlineData("FA")]
    [InlineData("\u5C71\u7530")]                       // CJK
    [InlineData("\u0418\u041F")]                       // Cyrillic
    [InlineData("\U00020BB7\u91CE")]                 // a letter outside the BMP
    [InlineData("?")]
    public void ShellRenderButtonIcon_InitialsInEveryScript_DrawSomething(string text) => Sta.Run(() =>
    {
        var p = Decode(ButtonIcon.RenderPng(text, false, "#4FC3F7"));
        Assert.True(CountDifferent(p, Hex("#4FC3F7"), 64, 64, 192, 192) > 100, $"'{text}' left the square empty");
    });

    [Fact]
    public void ShellRenderButtonIcon_EveryVerbGlyph_DrawsInTheIconFont_AndSamplesAreSaved() => Sta.Run(() =>
    {
        var verbs = Enum.GetValues<RemoteVerb>().Where(v => ButtonIcon.GlyphOf(v) != null).ToList();
        var bg = Hex("#4FC3F7");
        var frames = new List<(string Name, byte[] Png)>();
        foreach (var verb in verbs)
        {
            var (text, glyph) = ButtonIcon.For(verb);
            Assert.True(glyph, $"{verb} fell back to text");
            var png = ButtonIcon.RenderPng(text, glyph, "#4FC3F7", 256, ButtonIcon.BadgeOf(verb));
            var p = Decode(png);
            Assert.True(CountDifferent(p, bg, 64, 64, 192, 192) > 200, $"{verb}'s glyph drew (almost) nothing");
            frames.Add((verb.ToString(), png));
        }
        // Character icons: the group colour and the player's initials, plus two dark ones.
        frames.Add(("Initials FA", ButtonIcon.RenderPng(ButtonIcon.Initials("Fixture Alpha"), false, "#4FC3F7")));
        frames.Add(("Initials FB dark", ButtonIcon.RenderPng(ButtonIcon.Initials("Fixture-Bravo"), false, "#2E3B8C")));
        frames.Add(("Initials CJK", ButtonIcon.RenderPng(ButtonIcon.Initials("\u5C71\u7530\u592A\u90CE"), false, "#E57373")));
        frames.Add(("Initials Cyrillic", ButtonIcon.RenderPng(ButtonIcon.Initials("\u0418\u0432\u0430\u043D \u041F\u0435\u0442\u0440\u043E\u0432"), false, "#81C784")));
        frames.Add(("Initials plain", ButtonIcon.RenderPng(ButtonIcon.Initials("Fixture_One"), false, null)));
        Save("button-icon-glyph-OpenSettings.ico", ButtonIcon.Ico(ButtonIcon.RenderPng(ButtonIcon.For(RemoteVerb.OpenSettings).Text, true, "#4FC3F7")));
        Save("button-icon-sheet.png", Sheet(frames.Select(f => f.Png).ToList()));
        Save("button-icon-initials-cjk.png", frames.First(f => f.Name == "Initials CJK").Png);
    });

    /// <summary>How many pixels of the box are the text colour (within 40 of it).</summary>
    private static int CountOf(Pixels p, Color colour, double x0, double y0, double x1, double y1)
    {
        int n = 0;
        for (int y = (int)(y0 * p.Height); y < (int)(y1 * p.Height); y++)
            for (int x = (int)(x0 * p.Width); x < (int)(x1 * p.Width); x++)
                if (Distance(p.At(x, y), colour) < 40) n++;
        return n;
    }

    [Fact]
    public void ShellRenderButtonIcon_TheBadges_AreLegible_AndSaved() => Sta.Run(() =>
    {
        var white = Hex("#FFFFFF");
        var dark = Hex("#111111");
        string moon = ButtonIcon.For(RemoteVerb.DoNotDisturb).Text;
        string speaker = ButtonIcon.For(RemoteVerb.Mute).Text;
        foreach (var (hex, ink) in new[] { ("#4FC3F7", dark), ("#2E3B8C", white) })
        {
            var plain = Decode(ButtonIcon.RenderPng(moon, true, hex));
            var off = Decode(ButtonIcon.RenderPng(moon, true, hex, 256, IconBadge.Off));
            var on = Decode(ButtonIcon.RenderPng(moon, true, hex, 256, IconBadge.On));
            var thirty = Decode(ButtonIcon.RenderPng(speaker, true, hex, 256, IconBadge.Thirty));
            var plainSpeaker = Decode(ButtonIcon.RenderPng(speaker, true, hex));

            // Off: the slash is a solid stroke of the text colour from corner to corner of the picture.
            int solid = 0, total = 0;
            for (double t = 0.28; t <= 0.72; t += 0.02, total++)
                if (Distance(off.At((int)(t * 256), (int)(t * 256)), ink) < 40) solid++;
            Assert.True(solid >= total * 0.95, $"{hex}: the slash is broken ({solid}/{total})");
            Assert.True(CountOf(plain, ink, 0.2, 0.2, 0.8, 0.8) < CountOf(off, ink, 0.2, 0.2, 0.8, 0.8) , $"{hex}: Off adds ink");
            // On: a dot in the lower-right corner, about 40 pixels across.
            int dot = CountOf(on, ink, 0.6, 0.6, 0.86, 0.86);
            Assert.True(dot > 1200, $"{hex}: the dot is {dot} pixels");
            Assert.True(dot > CountOf(plain, ink, 0.6, 0.6, 0.86, 0.86) + 800, $"{hex}: the dot adds ink");
            // 30: digits in the lower-right corner that the plain picture does not have there.
            int number = CountOf(thirty, ink, 0.55, 0.55, 0.92, 0.92);
            Assert.True(number > CountOf(plainSpeaker, ink, 0.55, 0.55, 0.92, 0.92) + 250, $"{hex}: the 30 adds only {number} pixels");
            // Nothing runs off the rounded square.
            Assert.Equal(0, off.At(0, 0).A);
            Assert.Equal(0, thirty.At(255, 255).A);
        }
        foreach (var (name, badge, text) in new[] { ("off", IconBadge.Off, moon), ("on", IconBadge.On, moon), ("30", IconBadge.Thirty, speaker) })
            Save($"button-icon-badge-{name}.png", ButtonIcon.RenderPng(text, true, "#4FC3F7", 256, badge));
    });

    private static byte[] Sheet(IReadOnlyList<byte[]> pngs)
    {
        const int cell = 128, columns = 8;
        int rows = (pngs.Count + columns - 1) / columns;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20)), null, new System.Windows.Rect(0, 0, columns * cell, rows * cell));
            for (int i = 0; i < pngs.Count; i++)
            {
                var frame = new PngBitmapDecoder(new MemoryStream(pngs[i]), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
                dc.DrawImage(frame, new System.Windows.Rect(i % columns * cell + 4, i / columns * cell + 4, cell - 8, cell - 8));
            }
        }
        var bitmap = new RenderTargetBitmap(columns * cell, rows * cell, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }
}
