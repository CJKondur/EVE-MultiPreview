using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;
using ScrollBar = System.Windows.Controls.Primitives.ScrollBar;
using W = System.Windows.Controls;

namespace EveMultiPreview.Tests;

/// <summary>UI styles plan S3, Tasks 3–7: the flat looks. Each is registered, takes the kit's flat shapes for its
/// standard controls, and defines the three values the shared parts read; each has its own facts below.</summary>
public class FlatLooksTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();

    /// <summary>The flat looks, in the order the plan adds them.</summary>
    public static readonly string[] Flat = { "daylight", "dusk", "compact", "neon", "carbon" };

    public static IEnumerable<object[]> Looks => Flat.Select(id => new object[] { id });

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int val, int size);

    private static int Dwm(Window w, int attribute)
    {
        Assert.Equal(0, DwmGetWindowAttribute(new WindowInteropHelper(w).Handle, attribute, out int value, 4));
        return value;
    }

    [Theory]
    [MemberData(nameof(Looks))]
    public void TheLook_IsRegistered_AndDefinesTheValuesTheSharedPartsRead(string id) => Sta.Run(() =>
    {
        var style = UiStyles.Find(id);
        Assert.Equal(id, style.Id);
        Assert.False(style.UsesFluent);
        var d = style.Dictionary;
        Assert.True(d.Contains("Look.Help") && d["Look.Help"] is Style { TargetType: var help } && help == typeof(ToggleButton), $"`{id}` has no Look.Help for a ToggleButton");
        Assert.True(d.Contains("Look.PaneLine") && d["Look.PaneLine"] is Visibility, $"`{id}` has no Look.PaneLine");
        Assert.True(d.Contains("Look.TopLine") && d["Look.TopLine"] is Visibility, $"`{id}` has no Look.TopLine");
    });

    public static IEnumerable<object[]> Typefaces => new[]
    {
        new object[] { "daylight", "Figtree", "Figtree" },
        new object[] { "dusk", "DM Sans", "DM Sans" },
        new object[] { "compact", "IBM Plex Sans", "IBM Plex Sans" },
        new object[] { "neon", "Rubik", "Rubik" },
        new object[] { "carbon", "Saira", "Saira Condensed" },
    };

    /// <summary>Spec §11.1: the look's text and its titles in its own carried families, its menus in its text family; each
    /// weight the look asks for is one of that family's own faces (none drawn by thickening another).</summary>
    [Theory]
    [MemberData(nameof(Typefaces))]
    public void TheLook_DrawsInItsOwnTypefaces_EachWeightAFace(string id, string text, string title) => Sta.Run(() =>
    {
        var d = UiStyles.Find(id).Dictionary;
        Assert.EndsWith("#" + text, ((System.Windows.Media.FontFamily)d["Fx.Font"]).Source);
        Assert.EndsWith("#" + title, ((System.Windows.Media.FontFamily)d["Fx.TitleFont"]).Source);
        Assert.Equal(text, (string)d["Fx.Menu.Font"]);
        int W(string key) => ((FontWeight)d[key]).ToOpenTypeWeight();
        var textWeights = BundledFonts.Find(text)!.Weights;
        var titleWeights = BundledFonts.Find(title)!.Weights;
        Assert.Contains(W("Fx.Weight.Title"), titleWeights);
        Assert.Contains(W("Fx.Weight.Section"), titleWeights);
        Assert.Contains(W("Fx.Weight.Nav"), textWeights);
        Assert.Contains(W("Fx.Weight.NavSelected"), textWeights);
    });

    /// <summary>A window of the look draws its slider, dropdown, text box, button and scroll bar with the kit's flat shapes,
    /// and its check box with one that is not Classic's.</summary>
    [Theory]
    [MemberData(nameof(Looks))]
    public void TheLooksControls_AreTheKitsFlatShapes(string id) => Sta.Run(() =>
    {
        using var look = TestStyles.Use(UiStyles.Find(id));
        var window = TestStyles.Window(UiStyles.Current);
        try
        {
            Style Of(Type t) => (Style)window.Resources[t];
            Assert.Same(UiStyles.Kit["Kit.Slider.Round"], Of(typeof(W.Slider)).BasedOn);
            Assert.Same(UiStyles.Kit["Kit.Dropdown.Box"], Of(typeof(W.ComboBox)).BasedOn);
            Assert.Same(UiStyles.Kit["Kit.TextBox.Round"], Of(typeof(W.TextBox)).BasedOn);
            Assert.Same(UiStyles.Kit["Kit.Button.Round"], Of(typeof(W.Button)).BasedOn);
            Assert.Same(UiStyles.Kit["Kit.Scroll.Thin"], Of(typeof(ScrollBar)).BasedOn);
            Assert.NotSame(UiStyles.Kit["Kit.Check.BoxTick"], Of(typeof(W.CheckBox)).BasedOn);
        }
        finally { window.Close(); }
    });

    /// <summary>Compact: the page's title is "group › page", a section's heading is in capitals, and a setting's note stands
    /// on the label's line, after it.</summary>
    [Fact]
    public void Compact_TitleWithItsGroup_HeadingsInCapitals_NotesBesideTheLabel() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        using var h = new ShellHarness(t.Service, ShellHarness.English(), style: UiStyles.Compact);
        h.Open("alerts.sounds");
        var english = ShellHarness.English();
        var texts = SurfaceHarness.Descendants(h.Root).OfType<W.TextBlock>().Where(x => x.IsVisible).ToList();
        var group = texts.First(x => Loc.GetKey(x) == "L.S.Nav.Alerts" && x.FontSize == (double)UiStyles.Compact.Dictionary["Fx.Size.Title"]);
        Assert.NotNull(group);
        var heading = texts.First(x => Loc.GetKey(x) == "L.S.Sec.alerts.sounds.main");
        Assert.Equal(english["L.S.Sec.alerts.sounds.main"].ToUpperInvariant(), heading.Text);
        var label = texts.First(x => Loc.GetKey(x) == "L.S.alerts.sounds.enabled");
        var note = texts.First(x => Loc.GetKey(x) == "L.S.alerts.sounds.enabled.Desc");
        var top = (Func<FrameworkElement, double>)(e => e.TransformToAncestor(h.Root).Transform(new System.Windows.Point()).Y);
        var left = (Func<FrameworkElement, double>)(e => e.TransformToAncestor(h.Root).Transform(new System.Windows.Point()).X);
        Assert.True(Math.Abs(top(label) + label.ActualHeight / 2 - top(note) - note.ActualHeight / 2) < 4, "the note is not on the label's line");
        Assert.True(left(note) > left(label) + label.ActualWidth, "the note is not after the label");
    });

    /// <summary>Neon: the on/off control is a switch without words, cyan when on; a key combination is one cap per key
    /// with a "+" between; a switched-off box is dashed and has no surface.</summary>
    [Fact]
    public void Neon_ASwitch_OneCapPerKey_AndDashedOffBoxes() => Sta.Run(() =>
    {
        using var look = TestStyles.Use(UiStyles.Neon);
        var window = TestStyles.Window(UiStyles.Current);
        var on = new W.CheckBox { IsChecked = true };
        on.SetResourceReference(FrameworkElement.StyleProperty, "Fx.ToggleSwitch");
        var keys = new W.Button { Content = new W.TextBlock { Text = "Ctrl + Alt + D" } };
        keys.SetResourceReference(FrameworkElement.StyleProperty, "Fx.KeyCap");
        var off = new W.TextBox { Text = "20", Width = 60, IsEnabled = false };
        var panel = new W.StackPanel { Children = { on, keys, off } };
        window.Content = panel;
        window.SizeToContent = SizeToContent.WidthAndHeight;
        window.Show();
        try
        {
            panel.UpdateLayout();
            var track = (System.Windows.Shapes.Rectangle)on.Template.FindName("Track", on);
            Assert.Equal((System.Windows.Media.Color)UiStyles.Neon.Dictionary["Fx.CheckFill"], ((System.Windows.Media.SolidColorBrush)track.Fill).Color);
            var root = (FrameworkElement)on.Template.FindName("root", on);
            Assert.Equal(new[] { 36.0, 20.0 }, new[] { root.ActualWidth, root.ActualHeight });
            var shown = SurfaceHarness.Descendants(keys).OfType<W.TextBlock>().Where(t => t.IsVisible).Select(t => t.Text).ToList();
            Assert.Equal(new[] { "Ctrl", "+", "Alt", "+", "D" }, shown);
            Assert.Equal(Visibility.Visible, ((FrameworkElement)off.Template.FindName("Dashed", off)).Visibility);
        }
        finally { window.Close(); }
    });

    /// <summary>Carbon: a red line along the window's top, the open page a red bar cut at a slant, the "?" slanted, the
    /// title in capitals and slanted.</summary>
    [Fact]
    public void Carbon_ARedTopLine_ASlantedOpenPage_ASlantedHelp_AndASlantedTitle() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        using var h = new ShellHarness(t.Service, ShellHarness.English(), style: UiStyles.Carbon);
        h.Open("alerts.sounds");
        var d = UiStyles.Carbon.Dictionary;
        var all = SurfaceHarness.Descendants(h.Root).OfType<FrameworkElement>().Where(e => e.IsVisible).ToList();
        Assert.Contains(all.OfType<W.Border>(), b => b.ActualHeight == 3 && b.Background is System.Windows.Media.SolidColorBrush { Color: var c }
                                                     && c == (System.Windows.Media.Color)d["Fx.Accent"]);
        var open = all.OfType<W.ContentPresenter>().First(p => p.DataContext is NavPageVM { IsSelected: true });
        var bar = SurfaceHarness.Descendants(open).OfType<System.Windows.Shapes.Path>().First(p => p.Name == "Bar");
        Assert.True(bar.IsVisible);
        Assert.Equal((System.Windows.Media.Color)d["Fx.NavSelected"], ((System.Windows.Media.SolidColorBrush)bar.Fill).Color);
        var help = all.OfType<ToggleButton>().First(x => x.Content is "?");
        Assert.Contains(SurfaceHarness.Descendants(help).OfType<W.Border>(), b => b.RenderTransform is System.Windows.Media.SkewTransform);
        var title = all.OfType<W.TextBlock>().First(x => x.FontSize == (double)d["Fx.Size.Title"]);
        Assert.Equal(title.Text.ToUpperInvariant(), title.Text);
        Assert.Equal(FontStyles.Italic, title.FontStyle);
    });

    /// <summary>Dusk's on/off control is a round check: a circle, filled with the check colour when on.</summary>
    [Fact]
    public void Dusk_TheOnOffControl_IsARoundCheck() => Sta.Run(() =>
    {
        using var look = TestStyles.Use(UiStyles.Dusk);
        var window = TestStyles.Window(UiStyles.Current);
        var on = new W.CheckBox { IsChecked = true };
        on.SetResourceReference(FrameworkElement.StyleProperty, "Fx.ToggleSwitch");
        window.Content = on;
        window.SizeToContent = SizeToContent.WidthAndHeight;
        window.Show();
        try
        {
            on.UpdateLayout();
            var box = on.Template.FindName("Box", on);
            Assert.IsType<System.Windows.Shapes.Ellipse>(box);
            Assert.Equal(20, ((FrameworkElement)box).ActualWidth, 1);
            Assert.Equal((System.Windows.Media.Color)UiStyles.Dusk.Dictionary["Fx.CheckFill"],
                ((System.Windows.Media.SolidColorBrush)((System.Windows.Shapes.Ellipse)box).Fill).Color);
        }
        finally { window.Close(); }
    });

    /// <summary>Daylight is light: a window's caption buttons are dark on its white caption, and so are the setup wizard's
    /// (it used to make them light for every look, from a Loaded handler of its own). Read once the wizard is loaded, with
    /// Classic as the control that the read shows a dark caption when there is one; and the wizard's code sets no window
    /// attribute of its own, so the look's title bar is the only one (S3F-I2b: the read alone did not fail when the old
    /// handler came back).</summary>
    [Fact]
    public void Daylight_HasDarkCaptionButtons_TheWizardsToo() => Sta.Run(() =>
    {
        foreach (var (style, dark) in new[] { (UiStyles.Daylight, 0), (UiStyles.Classic, 1) })
        {
            using var h = new SurfaceHarness(ShellHarness.English(), style: style);
            var wizard = h.Show(new SetupWizard(_t.Service));
            ShellHarness.Pump(50);
            Assert.True(wizard.IsLoaded, "the wizard was not loaded: a Loaded handler would not have run yet");
            Assert.Equal(dark, Dwm(wizard, TitleBar.DarkMode));
            if (style != UiStyles.Daylight) continue;
            var set = TitleBar.Attributes(UiPalette.Current).ToDictionary(a => a.Attribute, a => a.Value);
            Assert.Equal(0xFFFFFF, set[TitleBar.CaptionColour]);
            Assert.Equal(0x706053, set[TitleBar.TextColour]);   // #536070 as COLORREF (0x00BBGGRR)
        }
        var code = System.IO.File.ReadAllText(RepoPaths.File("Views", "SetupWizard.xaml.cs"));
        Assert.DoesNotContain("DwmSetWindowAttribute", code);
        Assert.DoesNotContain("dwmapi", code);
    });
}
