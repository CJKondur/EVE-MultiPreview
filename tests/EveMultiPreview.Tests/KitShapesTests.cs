using System.Linq;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using EveMultiPreview.SettingsUi;
using Color = System.Windows.Media.Color;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Point = System.Windows.Point;
using ScrollBar = System.Windows.Controls.Primitives.ScrollBar;
using W = System.Windows.Controls;

namespace EveMultiPreview.Tests;

/// <summary>UI styles plan S3, Task 2: the kit's shapes for the flat looks (spec §6.3) and the parts those looks share,
/// each drawn from the tokens. The shapes are drawn in a test look without Fluent that has Windows 11's colours, whose
/// check fill, track, fill, page and controls all differ (Classic's track and fill are one colour).</summary>
public class KitShapesTests : IDisposable
{
    private readonly TestSettings _t = new();
    private readonly TempDir _eve = new();
    public void Dispose() { _t.Dispose(); _eve.Dispose(); }

    private static readonly UiStyle Flat = ProbeStyle.Like("t-flat-shapes", usesFluent: false, _ => { });

    private static Color Fx(string key) => (Color)UiStyles.Current.Dictionary[key];

    /// <summary>A window of the current look with each control given the named shape, on the page's colour.</summary>
    private static (Window Window, W.StackPanel Panel) Open(params (string Shape, FrameworkElement Control)[] controls)
    {
        var window = TestStyles.Window(UiStyles.Current);
        var panel = new W.StackPanel();
        panel.SetResourceReference(W.Panel.BackgroundProperty, "Fx.BgBrush");
        foreach (var (shape, control) in controls)
        {
            control.SetResourceReference(FrameworkElement.StyleProperty, shape);
            control.HorizontalAlignment = HorizontalAlignment.Left;
            control.Margin = new Thickness(8);
            panel.Children.Add(control);
        }
        window.Content = panel;
        window.SizeToContent = SizeToContent.WidthAndHeight;
        window.Show();
        panel.UpdateLayout();
        ShellHarness.Pump(150);
        panel.UpdateLayout();
        return (window, panel);
    }

    /// <summary>The colour at (x, y) of <paramref name="element"/>.</summary>
    private static Color At(FrameworkElement root, FrameworkElement element, double x, double y)
    {
        var bitmap = Snapshot.Render(root);
        var p = element.TransformToAncestor(root).Transform(new Point(x, y));
        var px = new byte[4];
        bitmap.CopyPixels(new Int32Rect((int)p.X, (int)p.Y, 1, 1), px, 4, 0);
        return Color.FromRgb(px[2], px[1], px[0]);
    }

    /// <summary>The check box and the radio button of the flat looks: empty when off (the page shows through), filled
    /// with the check colour when on; the box is Kit.Size wide.</summary>
    [Fact]
    public void TheCheckAndTheRadio_AreFilledWhenOn_AndKitSizeWide() => Sta.Run(() =>
    {
        using var look = TestStyles.Use(Flat);
        var off = new W.CheckBox { IsChecked = false };
        var on = new W.CheckBox { IsChecked = true };
        var radioOff = new W.RadioButton { IsChecked = false, GroupName = "a" };
        var radioOn = new W.RadioButton { IsChecked = true, GroupName = "b" };
        foreach (var c in new FrameworkElement[] { off, on, radioOff, radioOn }) Kit.SetSize(c, 18);
        var (window, panel) = Open(("Kit.Check.Tick", off), ("Kit.Check.Tick", on), ("Kit.Radio.Fill", radioOff), ("Kit.Radio.Fill", radioOn));
        try
        {
            Assert.Equal(18, ((FrameworkElement)on.Template.FindName("Box", on)).ActualWidth, 1);
            Assert.Equal(Fx("Fx.Bg"), At(panel, off, 3, 3));
            Assert.Equal(Fx("Fx.CheckFill"), At(panel, on, 3, 3));
            Assert.Equal(Fx("Fx.Bg"), At(panel, radioOff, 3, 9));
            Assert.Equal(Fx("Fx.CheckFill"), At(panel, radioOn, 3, 9));
        }
        finally { window.Close(); }
    });

    /// <summary>The round slider: the track's filled part in Fx.TrackFill, the rest in Fx.Track.</summary>
    [Fact]
    public void TheRoundSlider_FillsUpToItsThumb() => Sta.Run(() =>
    {
        using var look = TestStyles.Use(Flat);
        var slider = new W.Slider { Width = 200, Maximum = 100, Value = 50 };
        var (window, panel) = Open(("Kit.Slider.Round", slider));
        try
        {
            double mid = slider.ActualHeight / 2;
            Assert.Equal(Fx("Fx.TrackFill"), At(panel, slider, 30, mid));
            Assert.Equal(Fx("Fx.Track"), At(panel, slider, 170, mid));
        }
        finally { window.Close(); }
    });

    /// <summary>The boxes, the button and the joined button stand on the tokens' surfaces; a box switched off with
    /// Kit.DashedOff loses its surface and shows a dashed edge.</summary>
    [Fact]
    public void TheBoxes_TheButton_AndTheSegment_StandOnTheirSurfaces() => Sta.Run(() =>
    {
        using var look = TestStyles.Use(Flat);
        var text = new W.TextBox { Width = 80 };
        var dashed = new W.TextBox { Width = 80, IsEnabled = false };
        Kit.SetDashedOff(dashed, true);
        var combo = new W.ComboBox { Width = 120 };
        var button = new W.Button { Content = "", Width = 60 };
        var segment = new W.RadioButton { Content = "", Width = 60, GroupName = "s1" };
        var picked = new W.RadioButton { Content = "", Width = 60, GroupName = "s2", IsChecked = true };
        var (window, panel) = Open(("Kit.TextBox.Round", text), ("Kit.TextBox.Round", dashed), ("Kit.Dropdown.Box", combo),
            ("Kit.Button.Round", button), ("Kit.Segment", segment), ("Kit.Segment", picked));
        try
        {
            Assert.Equal(Fx("Fx.Control"), At(panel, text, 40, text.ActualHeight / 2));
            Assert.Equal(Fx("Fx.Bg"), At(panel, dashed, 40, dashed.ActualHeight / 2));
            Assert.Equal(Visibility.Visible, ((FrameworkElement)dashed.Template.FindName("Dashed", dashed)).Visibility);
            Assert.Equal(Fx("Fx.Control"), At(panel, combo, 20, combo.ActualHeight / 2));
            Assert.Equal(Fx("Fx.Button"), At(panel, button, 30, button.ActualHeight / 2));
            Assert.Equal(Fx("Fx.Bg"), At(panel, segment, 30, segment.ActualHeight / 2));
            Assert.Equal(Fx("Fx.Accent"), At(panel, picked, 30, picked.ActualHeight / 2));
        }
        finally { window.Close(); }
    });

    /// <summary>The round icon button and the round "?" are discs: their middle is the button's colour, their corner the
    /// page. The thin scroll bar is 10 wide.</summary>
    [Fact]
    public void TheRoundButtonsAreDiscs_AndTheScrollBarIsThin() => Sta.Run(() =>
    {
        using var look = TestStyles.Use(Flat);
        var icon = new W.Button { Content = "", Width = 28, Height = 28 };
        var help = new ToggleButton { Content = "", Width = 28, Height = 28 };
        var viewer = new W.ScrollViewer { Height = 100, Width = 120, Content = new W.Border { Height = 400 } };
        viewer.Resources[typeof(ScrollBar)] = new Style(typeof(ScrollBar), (Style)UiStyles.Kit["Kit.Scroll.Thin"]);
        var (window, panel) = Open(("Kit.Icon.Round", icon), ("Kit.Help.Round", help));
        panel.Children.Add(viewer);
        panel.UpdateLayout();
        try
        {
            Assert.Equal(Fx("Fx.Button"), At(panel, icon, 14, 14));
            Assert.Equal(Fx("Fx.Bg"), At(panel, icon, 1, 1));
            Assert.Equal(Fx("Fx.Button"), At(panel, help, 14, 14));
            Assert.Equal(Fx("Fx.Bg"), At(panel, help, 1, 1));
            var bar = SurfaceHarness.Descendants(viewer).OfType<ScrollBar>().First(b => b.Orientation == W.Orientation.Vertical);
            Assert.Equal(10, bar.ActualWidth, 1);
        }
        finally { window.Close(); }
    });

    private static int Differing(byte[] a, byte[] b) =>
        a.Length != b.Length ? int.MaxValue : Enumerable.Range(0, a.Length / 4).Count(i => a[4 * i] != b[4 * i] || a[4 * i + 1] != b[4 * i + 1] || a[4 * i + 2] != b[4 * i + 2]);

    /// <summary>Every new shape looks different when it is disabled: the controls of Task 2, and the joined buttons, the
    /// "?" shapes and the thin scroll bar, which had no disabled state (S3F-m12).</summary>
    [Fact]
    public void EveryFlatShape_LooksDifferentWhenDisabled() => Sta.Run(() =>
    {
        using var look = TestStyles.Use(Flat);
        var shapes = new List<(string Shape, Func<FrameworkElement> Make)>
        {
            ("Kit.Check.Tick", () => new W.CheckBox { Content = "Play alert sounds", IsChecked = true }),
            ("Kit.Radio.Fill", () => new W.RadioButton { Content = "Simple", IsChecked = true }),
            ("Kit.Slider.Round", () => new W.Slider { Width = 180, Maximum = 100, Value = 70 }),
            ("Kit.TextBox.Round", () => new W.TextBox { Text = "5", Width = 60 }),
            ("Kit.Dropdown.Box", () => new W.ComboBox { Width = 120 }),
            ("Kit.Button.Round", () => new W.Button { Content = "Apply" }),
            ("Kit.Toggle.Round", () => new ToggleButton { Content = "On" }),
            ("Kit.Check.RoundTick", () => new W.CheckBox { Content = "Play alert sounds", IsChecked = true }),
            ("Kit.Segment", () => new W.RadioButton { Content = "Simple", IsChecked = true }),
            ("Kit.Segment.Slant", () => new W.RadioButton { Content = "Simple", IsChecked = true }),
            ("Kit.Help.Box", () => new ToggleButton { Content = "?", Width = 28, Height = 28 }),
            ("Kit.Help.Round", () => new ToggleButton { Content = "?", Width = 28, Height = 28 }),
            ("Kit.Help.Slant", () => new ToggleButton { Content = "?", Width = 28, Height = 28 }),
            ("Kit.Scroll.Thin", () => new ScrollBar { Height = 120, Maximum = 100, ViewportSize = 30, Value = 20 }),
        };
        var problems = new List<string>();
        foreach (var (shape, make) in shapes)
        {
            var on = make();
            var off = make();
            off.IsEnabled = false;
            if (off is W.RadioButton r) r.GroupName = "off";
            var (window, panel) = Open((shape, on), (shape, off));
            try
            {
                int differ = Differing(ClassicReferenceTests.Pixels(panel, on, out _, out _), ClassicReferenceTests.Pixels(panel, off, out _, out _));
                if (differ < 10) problems.Add($"{shape}: {differ} pixels differ");
            }
            finally { window.Close(); }
        }
        Assert.True(problems.Count == 0, "a disabled shape looks like an enabled one: " + string.Join(" | ", problems));
    });

    /// <summary>S3F-m12: the shapes of S3 that draw their own keyboard cue show it: focused and unfocused differ.</summary>
    [KeyboardFact]
    public void EveryNewShape_ShowsTheKeyboard() => Sta.Run(() =>
    {
        using var look = TestStyles.Use(Flat);
        var shapes = new List<(string Shape, Func<FrameworkElement> Make)>
        {
            ("Kit.Check.RoundTick", () => new W.CheckBox { Content = "Play alert sounds" }),
            ("Kit.Segment", () => new W.RadioButton { Content = "Simple" }),
            ("Kit.Segment.Slant", () => new W.RadioButton { Content = "Simple" }),
            ("Kit.Help.Box", () => new ToggleButton { Content = "?", Width = 28, Height = 28 }),
            ("Kit.Help.Round", () => new ToggleButton { Content = "?", Width = 28, Height = 28 }),
            ("Kit.Help.Slant", () => new ToggleButton { Content = "?", Width = 28, Height = 28 }),
        };
        var problems = new List<string>();
        foreach (var (shape, make) in shapes)
        {
            var control = make();
            var (window, panel) = Open((shape, control));
            try
            {
                var before = ClassicReferenceTests.Pixels(panel, control, out _, out _);
                control.Focus();
                Assert.True(control.IsKeyboardFocused, "This test needs keyboard focus in its own off-screen window.");
                panel.UpdateLayout();
                int differ = Differing(before, ClassicReferenceTests.Pixels(panel, control, out _, out _));
                if (differ < 4) problems.Add($"{shape}: {differ} pixels differ");
            }
            finally { window.Close(); }
        }
        Assert.True(problems.Count == 0, "a focused shape looks like an unfocused one: " + string.Join(" | ", problems));
    });

    /// <summary>S3F-m3: the round check box (Dusk) of a three-state box draws "neither" (a dash), not "off".</summary>
    [Fact]
    public void TheRoundCheck_DrawsNeither_UnlikeOff() => Sta.Run(() =>
    {
        using var look = TestStyles.Use(Flat);
        var off = new W.CheckBox { IsThreeState = true, IsChecked = false };
        var neither = new W.CheckBox { IsThreeState = true, IsChecked = null };
        var (window, panel) = Open(("Kit.Check.RoundTick", off), ("Kit.Check.RoundTick", neither));
        try
        {
            int differ = Differing(ClassicReferenceTests.Pixels(panel, off, out _, out _), ClassicReferenceTests.Pixels(panel, neither, out _, out _));
            Assert.True(differ >= 10, $"{differ} pixels differ between off and neither");
        }
        finally { window.Close(); }
    });

    /// <summary>S3F-m12: the two section shapes no test drew. Compact's sections stand straight on the page (heading, then
    /// the rows, no card); Neon's have a rule under the heading in the card line's colour.</summary>
    [Theory]
    [InlineData("compact")]
    [InlineData("neon")]
    public void TheSectionsOnThePage_AndRuled_AreAsTheLookSays(string id) => Sta.Run(() =>
    {
        var style = UiStyles.Find(id);
        var d = style.Dictionary;
        ShellHarness.ShowEverything(_t.Service.Settings, _eve.Path, _t.Service.ConfigDirectory);
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), style: style);
        h.Open("alerts.sounds");
        var titles = SurfaceHarness.Descendants(h.Shell.SectionList).OfType<W.TextBlock>()
            .Where(t => t.IsVisible && Loc.GetKey(t)?.StartsWith("L.S.Sec.", StringComparison.Ordinal) == true).ToList();
        Assert.True(titles.Count >= 2, $"{titles.Count} section headings");
        foreach (var title in titles)
        {
            var parent = VisualTreeHelper.GetParent(title);
            if (id == "neon")
            {
                var rule = Assert.IsType<W.Border>(parent);
                Assert.Equal((Color)d["Fx.Border"], ((SolidColorBrush)rule.BorderBrush).Color);
                Assert.Equal((Thickness)d["Fx.Line.Row"], rule.BorderThickness);
            }
            else
            {
                var section = Assert.IsType<W.StackPanel>(parent);
                Assert.Equal(2, section.Children.Count);                 // the heading, then the rows: no card around them
                Assert.IsType<W.ContentPresenter>(section.Children[1]);
            }
        }
    });

    /// <summary>The parts the flat looks share, in a test look that names them all: each section is one card on the card's
    /// colour, the open page is filled, the header's "?" is the look's Look.Help, the pane has the pane's colour and its
    /// line, and the breadcrumb names the group.</summary>
    [Fact]
    public void TheSharedParts_DrawAPageFromTheTokens() => Sta.Run(() =>
    {
        var shared = ProbeStyle.Like("t-flat-parts", usesFluent: false, d =>
        {
            foreach (var (key, part) in new[]
            {
                ("Fx.Section", "Base.Section.InCard"), ("Fx.Card", "Base.Card.InCard"), ("Fx.Card.Toggle", "Base.Card.CheckFirst"),
                ("Fx.Card.Slider", "Base.Card.SliderThenValue"), ("Fx.Table.Row", "Base.Table.Ruled"), ("Fx.Table.Header", "Base.Table.Head"),
                ("Fx.Nav.Entry", "Base.Nav.Entry"), ("Fx.Nav.Group", "Base.Nav.Group"), ("Fx.Nav.Page", "Base.Nav.Page"),
                ("Fx.Shell", "Base.Shell.Pane"), ("Fx.Shell.Header", "Base.Header.Stacked"),
            })
                d[key] = UiStyles.Base[part];
            d["Fx.ToggleSwitch"] = new Style(typeof(W.CheckBox), (Style)UiStyles.Kit["Kit.Check.Tick"]);
            d["Look.Help"] = UiStyles.Kit["Kit.Help.Box"];
            d["Look.PaneLine"] = Visibility.Visible;
            d["Look.TopLine"] = Visibility.Collapsed;
            d["Fx.Nav"] = Color.FromRgb(0x30, 0x10, 0x10);
            d["Fx.NavSelected"] = Color.FromRgb(0x10, 0x50, 0x10);
            d["Fx.CardColor"] = Color.FromRgb(0x10, 0x10, 0x60);
        });
        ShellHarness.ShowEverything(_t.Service.Settings, _eve.Path, _t.Service.ConfigDirectory);
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), style: shared);
        h.Open("alerts.sounds");
        var d = shared.Dictionary;
        var all = SurfaceHarness.Descendants(h.Root).OfType<FrameworkElement>().Where(e => e.IsVisible).ToList();
        var cards = SurfaceHarness.Descendants(h.Shell.SectionList).OfType<W.Border>()
            .Count(b => b.IsVisible && b.Background is SolidColorBrush { Color: var c } && c == (Color)d["Fx.CardColor"] && b.CornerRadius == (CornerRadius)d["Fx.Radius"]);
        Assert.True(cards >= 2, $"{cards} sections drawn as one card each");
        var open = all.OfType<W.ContentPresenter>().First(p => p.DataContext is NavPageVM { IsSelected: true });
        var line = SurfaceHarness.Descendants(open).OfType<W.Button>().First();
        Assert.Equal((Color)d["Fx.NavSelected"], ((SolidColorBrush)line.Background).Color);
        var help = all.OfType<ToggleButton>().First(t => t.Content is "?");
        Assert.Same(UiStyles.Kit["Kit.Help.Box"], help.Style);
        Assert.Contains(all.OfType<W.Border>(), b => b.Background is SolidColorBrush { Color: var c } && c == (Color)d["Fx.Nav"] && b.ActualHeight > 300);
        Assert.Contains(all.OfType<W.TextBlock>(), t => Loc.GetKey(t) == "L.S.Nav.Alerts");
    });
}
