using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;

namespace EveMultiPreview.Tests;

/// <summary>Off-screen rendering for visual checks. PNGs land in &lt;test bin&gt;/snapshots/ so a
/// reviewer can open them; tests only assert on sampled pixels.</summary>
public static class Snapshot
{
    public static RenderTargetBitmap Render(FrameworkElement e)
    {
        var bmp = new RenderTargetBitmap(Math.Max(1, (int)Math.Ceiling(e.ActualWidth)), Math.Max(1, (int)Math.Ceiling(e.ActualHeight)), 96, 96, PixelFormats.Pbgra32);
        bmp.Render(e);
        return bmp;
    }

    public static string Save(FrameworkElement e, string name)
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "snapshots");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, name + ".png");
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(Render(e)));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        var bytes = ms.ToArray();
        // Snapshots are for humans: a PNG held open by a viewer must never fail a test.
        if (TryWrite(path, bytes)) return path;
        for (int n = 1; n <= 20; n++)
        {
            var alt = Path.Combine(dir, $"{name}.{n}.png");
            if (TryWrite(alt, bytes)) return alt;
        }
        return path;
    }

    private static bool TryWrite(string path, byte[] bytes)
    {
        try { File.WriteAllBytes(path, bytes); return true; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    /// <summary>Colour of one pixel of <paramref name="child"/> (vertical centre, offsetX from its left edge).</summary>
    public static Color PixelAt(FrameworkElement root, FrameworkElement child, double offsetX)
    {
        var bmp = Render(root);
        var p = child.TransformToAncestor(root).Transform(new Point(offsetX, child.ActualHeight / 2));
        var px = new byte[4];
        bmp.CopyPixels(new Int32Rect((int)p.X, (int)p.Y, 1, 1), px, 4, 0);
        return Color.FromArgb(px[3], px[2], px[1], px[0]);   // Pbgra32 is B, G, R, A
    }

    public static double Luminance(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;
}
