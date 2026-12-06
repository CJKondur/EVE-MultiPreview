using System.Linq;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using EveMultiPreview.SettingsUi;
using W = System.Windows.Controls;

namespace EveMultiPreview.Tests;

/// <summary>Owner's decision of 2026-10-17: in Neon a destructive button keeps the button's own text colour (red on the lit
/// purple was 2.4 to 1) and is marked by a Fx.Critical edge instead; the word stays, so colour is not the only sign.</summary>
public class NeonDestructiveTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();

    private static System.Windows.Media.Color Colour(System.Windows.Media.Brush? brush) => ((SolidColorBrush)brush!).Color;

    private static (byte R, byte G, byte B) PixelAt(BitmapSource bitmap, int x, int y)
    {
        var px = new byte[4];
        bitmap.CopyPixels(new Int32Rect(x, y, 1, 1), px, 4, 0);
        return (px[2], px[1], px[0]);
    }

    private static bool NearCritical((byte R, byte G, byte B) p, System.Windows.Media.Color c) =>
        Math.Abs(p.R - c.R) + Math.Abs(p.G - c.G) + Math.Abs(p.B - c.B) < 30;

    [Fact]
    public void Neon_ADestructiveButton_HasARedEdge_AndALabelInTheButtonsOwnColour() => Sta.Run(() =>
    {
        using var look = TestStyles.Use(UiStyles.Neon);
        var window = TestStyles.Window(UiStyles.Current);
        foreach (var kv in ShellHarness.English()) window.Resources[kv.Key] = kv.Value;
        window.Resources["L.S.Act.test.delete"] = "Delete";
        window.Resources["L.S.Act.test.reset"] = "Reset";
        var row = new ActionRowVM(new ActionRow("test.row", new[]
        {
            new ActionDef("test.delete", _ => { }) { Destructive = true },
            new ActionDef("test.reset", _ => { }),
        }), _t.Ctx);
        var host = new W.ContentControl { Content = row, ContentTemplate = (DataTemplate)window.FindResource("Fx.Card.Actions") };
        window.Content = host;
        window.SizeToContent = SizeToContent.WidthAndHeight;
        window.Show();
        try
        {
            host.UpdateLayout();
            var buttons = SurfaceHarness.Descendants(host).OfType<W.Button>().ToList();
            Assert.Equal(2, buttons.Count);
            var destructive = buttons.Single(b => ((ActionVM)b.DataContext).IsDestructive);
            var plain = buttons.Single(b => !((ActionVM)b.DataContext).IsDestructive);
            var d = UiStyles.Neon.Dictionary;
            var critical = (System.Windows.Media.Color)d["Fx.Critical"];
            var text = (System.Windows.Media.Color)d["Fx.ButtonText"];

            // The label: the button's text colour, not the critical red; the word is still there, and it is the screen-reader name.
            var label = SurfaceHarness.Descendants(destructive).OfType<W.AccessText>().Single(t => t.Text == "Delete");
            Assert.Equal(text, Colour(destructive.Foreground));
            Assert.NotEqual(critical, Colour(label.Foreground));
            Assert.Equal(text, Colour(label.Foreground));
            Assert.Equal("Delete", new ButtonAutomationPeer(destructive).GetName());

            // The edge: drawn in the critical colour, at rest, on the destructive button only.
            var bitmap = Snapshot.Render(host);
            System.Windows.Point Origin(FrameworkElement e) => e.TransformToAncestor(host).Transform(new System.Windows.Point(0, 0));
            var o = Origin(destructive);
            var top = PixelAt(bitmap, (int)(o.X + destructive.ActualWidth / 2), (int)o.Y + 1);
            Assert.True(NearCritical(top, critical), $"the destructive button's top edge is #{top.R:X2}{top.G:X2}{top.B:X2}");
            var op = Origin(plain);
            var plainTop = PixelAt(bitmap, (int)(op.X + plain.ActualWidth / 2), (int)op.Y + 1);
            Assert.False(NearCritical(plainTop, critical), "a plain button has a red edge");

            // No red inside the destructive button (the label and the fill).
            for (int y = (int)o.Y + 4; y < o.Y + destructive.ActualHeight - 4; y++)
                for (int x = (int)o.X + 4; x < o.X + destructive.ActualWidth - 4; x++)
                    Assert.False(NearCritical(PixelAt(bitmap, x, y), critical), $"red inside the button at {x - (int)o.X},{y - (int)o.Y}");

            // Under the pointer and pressed the edge stays: nothing in the style or the template repaints it from those states.
            for (var style = destructive.Style; style != null; style = style.BasedOn)
                Assert.DoesNotContain(style.Triggers.OfType<Trigger>(), t => t.Property == UIElement.IsMouseOverProperty
                    && t.Setters.OfType<Setter>().Any(s => s.Property == W.Control.BorderBrushProperty));
            Assert.DoesNotContain(destructive.Template.Triggers.OfType<Trigger>(), t =>
                (t.Property == UIElement.IsMouseOverProperty || t.Property == W.Primitives.ButtonBase.IsPressedProperty)
                && t.Setters.OfType<Setter>().Any(s => s.Property == W.Control.BorderBrushProperty));
        }
        finally { window.Close(); }
    });
}
