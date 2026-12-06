using System.IO;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using Rectangle = System.Drawing.Rectangle;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P18 (Plan 21, Task 4): the drawing itself. A render class (a DrawingVisual into a RenderTargetBitmap):
/// skipped over RDP with the others, see STANDING-CONSTRAINTS.md. The plan's arithmetic is LayoutImagePlanTests'.</summary>
public class LayoutImageRenderTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();

    private static readonly LayoutMonitor Screen = new(new Rectangle(0, 0, 800, 600), new Rectangle(0, 0, 800, 600), true);

    /// <summary>800 x 600 monitor, one 300 x 200 box at (100, 100): at 1 : 1 the picture is 824 x 624, the monitor starts at
    /// (12, 12) and the box at (112, 112).</summary>
    private static LayoutImagePlan OneBox(string name, bool hide) =>
        LayoutImage.Plan(new[] { (name, new Rectangle(100, 100, 300, 200)) }, new[] { Screen }, hide);

    private static (byte R, byte G, byte B)[,] Pixels(BitmapSource picture)
    {
        var converted = new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0);
        int w = converted.PixelWidth, h = converted.PixelHeight;
        var bytes = new byte[w * h * 4];
        converted.CopyPixels(bytes, w * 4, 0);
        var result = new (byte, byte, byte)[w, h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                result[x, y] = (bytes[(y * w + x) * 4 + 2], bytes[(y * w + x) * 4 + 1], bytes[(y * w + x) * 4]);
        return result;
    }

    private static void Near((byte R, byte G, byte B) actual, byte r, byte g, byte b, string where) =>
        Assert.True(Math.Abs(actual.R - r) <= 3 && Math.Abs(actual.G - g) <= 3 && Math.Abs(actual.B - b) <= 3, $"{where}: {actual}");

    /// <summary>The columns, inside the box and away from its edge, where something other than the box's fill was drawn
    /// across the rows the text sits in; (0, 0) when nothing was.</summary>
    private static (int Count, int Width) Ink((byte R, byte G, byte B)[,] pixels)
    {
        var columns = new List<int>();
        for (int x = 112 + 8; x < 112 + 292; x++)
            for (int y = 112 + 60; y < 112 + 140; y++)
            {
                var p = pixels[x, y];
                if (Math.Abs(p.R - 0x2F) + Math.Abs(p.G - 0x5E) + Math.Abs(p.B - 0x9E) > 90) { columns.Add(x); break; }
            }
        return columns.Count == 0 ? (0, 0) : (columns.Count, columns.Max() - columns.Min() + 1);
    }

    [Fact]
    public void Render_PaintsTheBackground_TheMonitorAndTheBox() => Sta.Run(() =>
    {
        var plan = OneBox("Fixture Alpha", hide: false);
        Assert.Equal((824, 624), (plan.Width, plan.Height));
        var picture = LayoutImage.Render(plan);
        Assert.Equal((824, 624), (picture.PixelWidth, picture.PixelHeight));
        var pixels = Pixels(picture);
        Near(pixels[3, 3], 0x1B, 0x1F, 0x27, "margin");
        Near(pixels[412, 562], 0x27, 0x2D, 0x38, "monitor, outside the box");
        Near(pixels[116, 116], 0x2F, 0x5E, 0x9E, "box, away from its text");
    });

    [Fact]
    public void Render_DrawsTheNameWhenShown_AndOnlyTheSlotNumberWhenHidden() => Sta.Run(() =>
    {
        var shown = Ink(Pixels(LayoutImage.Render(OneBox("Fixture Alpha", hide: false))));
        var hidden = Ink(Pixels(LayoutImage.Render(OneBox("Fixture Alpha", hide: true))));
        Assert.True(shown.Width > 60, "the name is not on the picture: " + shown);
        Assert.InRange(hidden.Count, 1, 30);                                                         // one digit: something, but narrow
        Assert.True(hidden.Width < 30, "hidden names still take the room of a name: " + hidden);
    });

    [Fact]
    public void Png_IsAPngOfThePlansSize() => Sta.Run(() =>
    {
        var bytes = LayoutImage.Png(OneBox("Fixture Alpha", hide: false));
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, bytes.Take(8).ToArray());
        using var stream = new MemoryStream(bytes);
        var frame = new PngBitmapDecoder(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        Assert.Equal((824, 624), (frame.PixelWidth, frame.PixelHeight));
    });

    [Fact]
    public void Render_NothingToDraw_Throws() => Sta.Run(() =>
        Assert.Throws<InvalidOperationException>(() => LayoutImage.Render(LayoutImage.Plan(Array.Empty<(string, Rectangle)>(), Array.Empty<LayoutMonitor>(), false))));

    // ── The editor writes the one file the user chose ─────────────────

    private LayoutPresetsEditor Editor()
    {
        new LayoutPresetService(_t.Service.ConfigDirectory).AddOrReplace(new LayoutPreset
        {
            Name = "Wall", IncludesVisibility = true,
            Slots = { new LayoutSlot { Character = "Fixture Alpha", Fx = 0.1, Fy = 0.1, Fw = 0.4, Fh = 0.3 } },
        });
        var editor = new LayoutPresetsEditor(_t.Ctx) { Monitors = () => new[] { Screen } };
        editor.Select("Wall");
        return editor;
    }

    [Fact]
    public void ExportImage_WritesThePngWhereTheUserChose_AndNothingElse() => Sta.Run(() =>
    {
        using var target = new TempDir();
        var file = target.File("wall.png");
        _t.Host.SaveFileAnswer = file;
        Editor().ExportImage();
        Assert.Equal(new[] { "wall.png" }, Directory.GetFileSystemEntries(target.Path).Select(Path.GetFileName));
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, File.ReadAllBytes(file).Take(4).ToArray());
        Assert.Equal(string.Format(SettingsContext.Str("L.S.Presets.ImageSaved"), "wall.png"), _t.Host.Toasts.Single());
    });

    [Fact]
    public void ExportImage_HidingNames_ChangesThePicture() => Sta.Run(() =>
    {
        using var target = new TempDir();
        var editor = Editor();
        _t.Host.SaveFileAnswer = target.File("shown.png");
        editor.ExportImage();
        editor.HideNames = true;
        _t.Host.SaveFileAnswer = target.File("hidden.png");
        editor.ExportImage();
        Assert.NotEqual(File.ReadAllBytes(target.File("shown.png")), File.ReadAllBytes(target.File("hidden.png")));
    });

    [Fact]
    public void ExportImage_ToAnOddPath_ToastsInsteadOfCrashing() => Sta.Run(() =>
    {
        using var target = new TempDir();
        _t.Host.SaveFileAnswer = target.File("a|b?.png");                                            // not a legal file name
        Editor().ExportImage();
        Assert.Equal(new[] { SettingsContext.Str("L.S.Presets.ImageFailed") }, _t.Host.Toasts);
        Assert.Empty(Directory.GetFileSystemEntries(target.Path));
    });

    [Fact]
    public void ExportWallImage_DrawsTheLiveLayout() => Sta.Run(() =>
    {
        using var target = new TempDir();
        var editor = Editor();
        editor.Capture = _ => new LayoutPreset
        {
            IncludesVisibility = true,
            Slots = { new LayoutSlot { Character = "Fixture Beta", Fx = 0.5, Fy = 0.5, Fw = 0.3, Fh = 0.3 } },
        };
        _t.Host.SaveFileAnswer = target.File("wall.png");
        editor.ExportWallImage();
        Assert.True(File.Exists(target.File("wall.png")));
        Assert.Single(_t.Host.Toasts);
    });
}
