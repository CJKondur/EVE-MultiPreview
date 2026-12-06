using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using FlowDirection = System.Windows.FlowDirection;
using Point = System.Windows.Point;
using WinForms = System.Windows.Forms;

namespace EveMultiPreview.Tests;

/// <summary>Runs only when EMP_SHEET_DIR names the folder of the twelve parity passes (one sub-folder per look id).</summary>
public sealed class SheetFactAttribute : FactAttribute
{
    public SheetFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("EMP_SHEET_DIR")))
            Skip = "set EMP_SHEET_DIR to the folder of the twelve parity passes (one sub-folder per look id) to make the owner's sheet";
    }
}

/// <summary>Spec §17 S5 item 1 (plan S5): a sheet of every surface in every look, for the owner. The pictures are
/// LookParityTests' (one pass per look, EMP_PARITY_LOOK, into EMP_SHEET_DIR/&lt;id&gt;) plus the tray menu drawn here; each
/// picture of the twelve goes on one sheet, EMP_SHEET_DIR/sheet-&lt;name&gt;, Classic first, four to a row, at half size,
/// under each look's name. Nothing is shown on the screen.</summary>
public class OwnerSheetTests
{
    public const int Columns = 4;
    public const double Scale = 0.5;

    /// <summary>A label as the sheet draws it: 14 px Segoe UI, black.</summary>
    private static FormattedText Label(string text) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 14, Brushes.Black, 1.0);

    /// <summary>The width a label takes on the sheet, whole pixels.</summary>
    public static double LabelWidth(string text) => Math.Ceiling(Label(text).WidthIncludingTrailingWhitespace);

    /// <summary>The cells in rows of <paramref name="columns"/>, each picture at <paramref name="scale"/> under its label,
    /// on white, 8 px apart, 24 px for a label. A cell is as wide as its widest picture or its widest label, so a small
    /// surface's names neither overlap nor run off the sheet (Task 12 review); the pictures are scaled smoothly.</summary>
    public static BitmapSource Compose(IReadOnlyList<(string Label, BitmapSource Picture)> cells, int columns, double scale)
    {
        if (cells.Count == 0) throw new ArgumentException("no pictures to put on a sheet", nameof(cells));
        const double label = 24, gap = 8;
        double cellWidth = Math.Max(cells.Max(c => c.Picture.PixelWidth) * scale, cells.Max(c => LabelWidth(c.Label)));
        double cellHeight = cells.Max(c => c.Picture.PixelHeight) * scale;
        int rows = (cells.Count + columns - 1) / columns;
        int width = (int)Math.Ceiling(gap + columns * (cellWidth + gap)), height = (int)Math.Ceiling(gap + rows * (label + cellHeight + gap));
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));
            for (int i = 0; i < cells.Count; i++)
            {
                double x = gap + (i % columns) * (cellWidth + gap), y = gap + (i / columns) * (label + cellHeight + gap);
                dc.DrawText(Label(cells[i].Label), new Point(x, y + 2));
                dc.DrawImage(cells[i].Picture, new Rect(x, y + label, cells[i].Picture.PixelWidth * scale, cells[i].Picture.PixelHeight * scale));
            }
        }
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    private static BitmapSource Solid(Color c, int size) => BitmapSource.Create(size, size, 96, 96, PixelFormats.Pbgra32, null,
        Enumerable.Range(0, size * size).SelectMany(_ => new[] { c.B, c.G, c.R, (byte)255 }).ToArray(), size * 4);

    private static Color At(BitmapSource sheet, int x, int y)
    {
        var b = new byte[4];
        sheet.CopyPixels(new Int32Rect(x, y, 1, 1), b, 4, 0);
        return Color.FromRgb(b[2], b[1], b[0]);
    }

    [Fact]
    public void Compose_PutsEachPictureInItsCell_UnderItsName() => Sta.Run(() =>
    {
        var cells = new[] { ("red", Solid(Colors.Red, 50)), ("green", Solid(Colors.Lime, 50)), ("blue", Solid(Colors.Blue, 50)) };
        var sheet = Compose(cells, columns: 2, scale: 1);
        Assert.Equal((8 + 2 * (50 + 8), 8 + 2 * (24 + 50 + 8)), (sheet.PixelWidth, sheet.PixelHeight));
        Assert.Equal(Colors.Red, At(sheet, 8 + 5, 8 + 24 + 5));
        Assert.Equal(Colors.Lime, At(sheet, 8 + 58 + 5, 8 + 24 + 5));
        Assert.Equal(Colors.Blue, At(sheet, 8 + 5, 8 + 82 + 24 + 5));
        Assert.Equal(Colors.White, At(sheet, 8 + 58 + 5, 8 + 82 + 24 + 5));   // the fourth cell is empty
    });

    /// <summary>Task 12 review: at the sheet's half size a small surface is narrower than its look's name: the cell takes the
    /// name's width, so each name is drawn whole in its own cell, and each picture is drawn at half size.</summary>
    [Fact]
    public void Compose_AtHalfSize_KeepsEachNameInItsOwnCell() => Sta.Run(() =>
    {
        var names = new[] { "High contrast", "Blueprint", "Windows 11" };
        var cells = names.Select(n => (n, Solid(Colors.Red, 40))).ToArray();
        var sheet = Compose(cells, columns: 3, scale: 0.5);
        double cell = names.Max(LabelWidth);
        Assert.True(cell > 20, "the names are not wider than the pictures: the test shows nothing");
        Assert.Equal((int)Math.Ceiling(8 + 3 * (cell + 8)), sheet.PixelWidth);
        for (int i = 0; i < names.Length; i++)
        {
            int x = (int)(8 + i * (cell + 8));
            Assert.Equal(Colors.Red, At(sheet, x + 10, 8 + 24 + 10));     // the picture, at half size: 20 px
            Assert.Equal(Colors.White, At(sheet, x + 25, 8 + 24 + 10));   // past its 20 px
            // The name is drawn: a dark pixel in its own label band; and nothing of it in the gap after the cell.
            bool Dark(Color c) => c.R < 128 && c.G < 128 && c.B < 128;
            Assert.Contains(Enumerable.Range(x, (int)cell).SelectMany(px => Enumerable.Range(8, 24).Select(py => At(sheet, px, py))), Dark);
            Assert.DoesNotContain(Enumerable.Range((int)Math.Ceiling(x + cell) + 1, 6).SelectMany(px => Enumerable.Range(8, 24).Select(py => At(sheet, px, py))), Dark);
        }
    });

    [SheetFact]
    public void EveryPicture_InTheTwelveLooks_OnOneSheet() => Sta.Run(() =>
    {
        var dir = Environment.GetEnvironmentVariable("EMP_SHEET_DIR")!;
        var absent = UiStyles.All.Where(s => !Directory.Exists(Path.Combine(dir, s.Id))).Select(s => s.Id).ToList();
        Assert.True(absent.Count == 0, "no parity pass for: " + string.Join(", ", absent));
        foreach (var style in UiStyles.All) SaveTrayMenu(style, Path.Combine(dir, style.Id, "menu-tray.png"));
        var english = ShellHarness.English();
        var names = Directory.EnumerateFiles(Path.Combine(dir, UiStyles.Classic.Id), "*.png").Select(f => Path.GetFileName(f))
            .Where(n => !n.EndsWith(".diff.png", StringComparison.Ordinal)).OrderBy(n => n, StringComparer.Ordinal).ToList();
        Assert.True(names.Count > 0, "no pictures in " + Path.Combine(dir, UiStyles.Classic.Id));
        var problems = new List<string>();
        foreach (var name in names)
        {
            var cells = new List<(string, BitmapSource)>();
            foreach (var style in UiStyles.All)
            {
                var path = Path.Combine(dir, style.Id, name);
                if (!File.Exists(path)) { problems.Add($"{style.Id}: no {name}"); continue; }
                cells.Add((english["L.S.Style." + style.Id], BitmapFrame.Create(new Uri(path), BitmapCreateOptions.None, BitmapCacheOption.OnLoad)));
            }
            Write(Compose(cells, Columns, Scale), Path.Combine(dir, "sheet-" + name));
        }
        File.WriteAllLines(Path.Combine(dir, "sheets.txt"), names.Select(n => "sheet-" + n));
        Assert.True(problems.Count == 0, string.Join(" | ", problems));
    });

    /// <summary>The tray menu as a look draws it: an icon on every row, a hint, a checked row pointed at (the case the looks
    /// draw three ways), a separator, a destructive row.</summary>
    private static void SaveTrayMenu(UiStyle style, string path)
    {
        var before = UiPalette.Current;
        try
        {
            UiPalette.Use(UiPalette.From(style.Dictionary));
            using var menu = new WinForms.ContextMenuStrip();
            FluentMenu.Style(menu, showIcons: true);
            var settings = new WinForms.ToolStripMenuItem("Settings");
            FluentMenu.SetGlyph(settings, FluentMenu.Glyphs.Settings);
            var pause = new WinForms.ToolStripMenuItem("Pause hotkeys") { Checked = true, ShortcutKeyDisplayString = "Ctrl+F5" };
            FluentMenu.SetGlyph(pause, FluentMenu.Glyphs.Pause);
            var locked = new WinForms.ToolStripMenuItem("Lock positions") { Checked = true };
            FluentMenu.SetGlyph(locked, FluentMenu.Glyphs.Lock);
            var close = new WinForms.ToolStripMenuItem("Close all EVE clients");
            FluentMenu.SetGlyph(close, FluentMenu.Glyphs.Close);
            FluentMenu.MarkDestructive(close);
            menu.Items.AddRange(new WinForms.ToolStripItem[] { settings, pause, locked, new WinForms.ToolStripSeparator(), close });
            menu.PerformLayout();
            locked.Select();
            using var bitmap = MenuSnapshot.Render(menu);
            bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        }
        finally { UiPalette.Use(before); }
    }

    private static void Write(BitmapSource bitmap, string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path);
        encoder.Save(file);
    }
}
