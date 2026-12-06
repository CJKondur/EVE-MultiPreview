using System.Linq;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using EveMultiPreview.SettingsUi;
using W = System.Windows.Controls;

namespace EveMultiPreview.Tests;

/// <summary>UI styles plan S3, fix round B: Neon's key caps and number boxes in the states a player meets (switched off,
/// nothing set, a very long text).</summary>
public class NeonStatesTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();

    private static byte[] Pixels(FrameworkElement e)
    {
        var bitmap = Snapshot.Render(e);
        var bytes = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
        bitmap.CopyPixels(bytes, bitmap.PixelWidth * 4, 0);
        return bytes;
    }

    private static W.Button KeyCap(string text, bool enabled)
    {
        var keys = new W.Button { Content = new W.TextBlock { Text = text }, IsEnabled = enabled };
        keys.SetResourceReference(FrameworkElement.StyleProperty, "Fx.KeyCap");
        return keys;
    }

    private static System.Windows.Media.Color Colour(System.Windows.Media.Brush? brush) => ((SolidColorBrush)brush!).Color;

    /// <summary>Review I1: a switched-off key combination is faded (like the switch and the dashed boxes), and the hover
    /// edge is not drawn on it (a disabled control still reports the mouse over it).</summary>
    [Fact]
    public void Neon_ASwitchedOffKeyCap_IsFaded_AndHasNoHoverEdge() => Sta.Run(() =>
    {
        using var look = TestStyles.Use(UiStyles.Neon);
        var window = TestStyles.Window(UiStyles.Current);
        var on = KeyCap("Ctrl + Alt + D", true);
        var off = KeyCap("Ctrl + Alt + D", false);
        var panel = new W.StackPanel { Children = { on, off } };
        window.Content = panel;
        window.SizeToContent = SizeToContent.WidthAndHeight;
        window.Show();
        try
        {
            panel.UpdateLayout();
            Assert.Equal(1.0, ((FrameworkElement)on.Template.FindName("Bd", on)).Opacity);
            Assert.Equal(0.56, ((FrameworkElement)off.Template.FindName("Bd", off)).Opacity);
            Assert.Equal(Pixels(on).Length, Pixels(off).Length);
            Assert.False(Pixels(on).SequenceEqual(Pixels(off)), "a switched-off key cap is drawn like an enabled one");
            Assert.NotEqual(System.Windows.Input.Cursors.Arrow, on.Cursor);
            Assert.Equal(System.Windows.Input.Cursors.Arrow, off.Cursor);
            // The hover edge: no plain trigger on IsMouseOver, the edge sits under a trigger that also needs IsEnabled.
            var triggers = on.Template.Triggers;
            Assert.DoesNotContain(triggers.OfType<Trigger>(), t => t.Property == UIElement.IsMouseOverProperty);
            var hover = triggers.OfType<MultiTrigger>().Single(m => m.Conditions.Any(c => c.Property == UIElement.IsMouseOverProperty));
            Assert.Contains(hover.Conditions, c => c.Property == UIElement.IsEnabledProperty && Equals(c.Value, true));
        }
        finally { window.Close(); }
    });

    /// <summary>Review M1: a hotkey with nothing set shows the "Not set" cap (the words the editors' key button shows), not
    /// an empty cap; a very long text is trimmed inside a cap of limited width, not drawn past the row.</summary>
    [Fact]
    public void Neon_AKeyCapWithNothingSet_SaysNotSet_AndALongTextIsTrimmed() => Sta.Run(() =>
    {
        var english = ShellHarness.English();
        _t.Service.Settings.GlobalCycleForwardHotkey = "";
        _t.Service.Settings.GlobalCycleBackwardHotkey = "";
        using (var h = new ShellHarness(_t.Service, english, style: UiStyles.Neon))
        {
            h.Open("home", pumpMs: 100);
            var cards = SurfaceHarness.Descendants(h.Root).OfType<W.Button>()
                .Where(b => Loc.GetNameKey(b) != null && ReferenceEquals(b.Style, UiStyles.Neon.Dictionary["Fx.KeyCap"])).ToList();
            Assert.True(cards.Count >= 2, $"{cards.Count} hotkey cards");
            foreach (var card in cards)
            {
                var shown = SurfaceHarness.Descendants(card).OfType<W.TextBlock>().Where(t => t.IsVisible && t.Text.Length > 0 && t.Text != "+").Select(t => t.Text).ToList();
                Assert.Equal(new[] { english["L.S.Hotkey.None"] }, shown);
            }
        }
        using var look = TestStyles.Use(UiStyles.Neon);
        var window = TestStyles.Window(UiStyles.Current);
        var long_ = KeyCap(new string('W', 80), true);
        window.Content = long_;
        window.SizeToContent = SizeToContent.WidthAndHeight;
        window.Show();
        try
        {
            long_.UpdateLayout();
            var cap = SurfaceHarness.Descendants(long_).OfType<W.Border>().Single(b => b.BorderThickness.Bottom == 3);
            Assert.True(cap.ActualWidth <= 160.5, $"the cap is {cap.ActualWidth:F0} px wide");
            var text = SurfaceHarness.Descendants(cap).OfType<W.TextBlock>().Single();
            Assert.Equal(TextTrimming.CharacterEllipsis, text.TextTrimming);
            Assert.True(long_.ActualWidth < 200, $"the key cap is {long_.ActualWidth:F0} px wide");
        }
        finally { window.Close(); }
    });

    /// <summary>Review M2: the figures of a number box are yellow from the look's style (a local value would beat the
    /// disabled colour); switched off they take the disabled text colour, as the mock shows.</summary>
    [Fact]
    public void Neon_ANumberBox_IsYellow_AndGoesGreyWhenSwitchedOff() => Sta.Run(() =>
    {
        _t.Service.Settings.EscalationEnabled = true;   // its two number cards are on the page
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), style: UiStyles.Neon);
        h.Open("alerts.sounds", pumpMs: 100);
        var d = UiStyles.Neon.Dictionary;
        var yellow = (System.Windows.Media.Color)d["Fx.ValueText"];
        var grey = (System.Windows.Media.Color)d["Fx.TextDisabled"];
        var boxes = SurfaceHarness.Descendants(h.Root).OfType<W.TextBox>()
            .Where(b => Loc.GetNameKey(b) != null && ReferenceEquals(b.Style, d["Neon.NumberBox"])).ToList();
        Assert.NotEmpty(boxes);   // the number card takes the style: a local Foreground on the box would leave none
        var box = boxes[0];
        Assert.True(box.IsEnabled);
        Assert.Equal(yellow, Colour(box.Foreground));
        box.IsEnabled = false;
        h.Root.UpdateLayout();
        Assert.Equal(grey, Colour(box.Foreground));
        Assert.NotEqual(yellow, grey);
        box.IsEnabled = true;
        h.Root.UpdateLayout();
        Assert.Equal(yellow, Colour(box.Foreground));
    });
}
