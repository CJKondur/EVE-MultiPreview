using System.Linq;
using System.Windows;
using System.Windows.Controls.Primitives;
using EveMultiPreview.SettingsUi;
using Color = System.Windows.Media.Color;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;
using W = System.Windows.Controls;

namespace EveMultiPreview.Tests;

/// <summary>UI styles plan S4: the five looks that move things. Each is registered, defines the values the shared parts
/// read and takes its own kit shapes; each has its own facts below, in the order the looks land.</summary>
public class MovingLooksTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();

    /// <summary>The five, in the order the plan adds them.</summary>
    public static readonly string[] Moving = { "capsule", "contrast", "blueprint", "ink", "terminal" };

    public static IEnumerable<object[]> Looks => Moving.Select(id => new object[] { id });

    /// <summary>The kit style each look's check box, slider, text box, dropdown and button are based on.</summary>
    public static readonly Dictionary<string, (string Check, string Slider, string TextBox, string ComboBox, string Button)> Shapes = new()
    {
        ["capsule"] = ("Kit.Check.Fill", "Kit.Slider.Bar", "Kit.TextBox.Round", "Kit.Dropdown.Box", "Kit.Button.Round"),
        ["contrast"] = ("Kit.Check.Tick", "Kit.Slider.Ring", "Kit.TextBox.Round", "Kit.Dropdown.Box", "Kit.Button.Round"),
        ["blueprint"] = ("Kit.Check.Cross", "Kit.Slider.Ruler", "Kit.TextBox.Round", "Kit.Dropdown.Box", "Kit.Button.Round"),
        ["ink"] = ("Kit.Check.Inset", "Kit.Slider.Line", "Kit.TextBox.Underline", "Kit.Dropdown.Underline", "Kit.Button.Round"),
        ["terminal"] = ("Kit.Check.Text", "Kit.Slider.Blocks", "Kit.TextBox.Text", "Kit.Dropdown.Text", "Kit.Button.Text"),
    };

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

    [Theory]
    [MemberData(nameof(Looks))]
    public void TheLooksControls_AreItsKitShapes(string id) => Sta.Run(() =>
    {
        var (check, slider, textBox, comboBox, button) = Shapes[id];
        using var look = TestStyles.Use(UiStyles.Find(id));
        var window = TestStyles.Window(UiStyles.Current);
        try
        {
            Style Of(Type t) => (Style)window.Resources[t];
            Assert.Same(UiStyles.Kit[check], Of(typeof(W.CheckBox)).BasedOn);
            Assert.Same(UiStyles.Kit[slider], Of(typeof(W.Slider)).BasedOn);
            Assert.Same(UiStyles.Kit[textBox], Of(typeof(W.TextBox)).BasedOn);
            Assert.Same(UiStyles.Kit[comboBox], Of(typeof(W.ComboBox)).BasedOn);
            Assert.Same(UiStyles.Kit[button], Of(typeof(W.Button)).BasedOn);
        }
        finally { window.Close(); }
    });

    public static IEnumerable<object[]> Typefaces => new[]
    {
        new object[] { "capsule", "Barlow", "Barlow" },
        new object[] { "blueprint", "Overpass", "Overpass" },
        new object[] { "ink", "Archivo", "Archivo" },
    };

    /// <summary>Spec §11.1: a look that carries its typefaces draws its text and titles in them, its menus in its text
    /// family; each weight it asks for is one of the family's own faces.</summary>
    [Theory]
    [MemberData(nameof(Typefaces))]
    public void TheLook_DrawsInItsOwnTypefaces_EachWeightAFace(string id, string text, string title) => Sta.Run(() =>
    {
        var d = UiStyles.Find(id).Dictionary;
        Assert.EndsWith("#" + text, ((System.Windows.Media.FontFamily)d["Fx.Font"]).Source);
        Assert.EndsWith("#" + title, ((System.Windows.Media.FontFamily)d["Fx.TitleFont"]).Source);
        Assert.Equal(text, (string)d["Fx.Menu.Font"]);
        int Weight(string key) => ((FontWeight)d[key]).ToOpenTypeWeight();
        Assert.Contains(Weight("Fx.Weight.Title"), BundledFonts.Find(title)!.Weights);
        Assert.Contains(Weight("Fx.Weight.Section"), BundledFonts.Find(title)!.Weights);
        Assert.Contains(Weight("Fx.Weight.Nav"), BundledFonts.Find(text)!.Weights);
        Assert.Contains(Weight("Fx.Weight.NavSelected"), BundledFonts.Find(text)!.Weights);
    });

    private static double Left(FrameworkElement e, FrameworkElement root) => e.TransformToAncestor(root).Transform(new System.Windows.Point()).X;

    /// <summary>Capsule (spec §7.3): a section is a panel whose header bar folds it (O19: not saved; a page opens with its
    /// sections open, and a search hit opens its section); a row is a grid of columns: the box, the label column (340),
    /// the control.</summary>
    [Fact]
    public void Capsule_PanelsFold_AndRowsAreAGridOfColumns() => Sta.Run(() =>
    {
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), style: UiStyles.Capsule);
        h.Open("alerts.sounds");
        var d = UiStyles.Capsule.Dictionary;
        var texts = SurfaceHarness.Descendants(h.Root).OfType<W.TextBlock>().Where(x => x.IsVisible).ToList();
        var enabled = texts.First(x => Loc.GetKey(x) == "L.S.alerts.sounds.enabled");
        var volume = texts.First(x => Loc.GetKey(x) == "L.S.alerts.sounds.volume");
        Assert.True(Math.Abs(Left(enabled, h.Root) - Left(volume, h.Root)) < 2, "the box's label and the slider's label start in one column");
        var slider = SurfaceHarness.Descendants(h.Root).OfType<W.Slider>().First(s => s.IsVisible);
        Assert.Equal((double)d["Fx.Label.Width"], Left(slider, h.Root) - Left(volume, h.Root), 1.5);
        var fold = SurfaceHarness.Descendants(h.Root).OfType<ToggleButton>().First(b => b.DataContext is SectionVM { Def.Id: "alerts.sounds.main" });
        var section = (SectionVM)fold.DataContext;
        Assert.True(fold.IsChecked);
        Assert.Equal((Color)d["Fx.Header"], ((SolidColorBrush)fold.Background).Color);
        section.IsOpen = false;
        h.Root.UpdateLayout();
        Assert.False(fold.IsChecked);
        Assert.False(enabled.IsVisible);
        h.Shell.Vm.Navigate("alerts.sounds", "alerts.sounds.enabled");
        h.Root.UpdateLayout();
        Assert.True(section.IsOpen, "a search hit opens its section");
        Assert.True(enabled.IsVisible);
        section.IsOpen = false;
        h.Open("alerts.events");
        h.Open("alerts.sounds");
        Assert.True(section.IsOpen, "a page opens with its sections open");
    });

    /// <summary>Capsule's table, severity, profile, tabs, navigation, top line and grip (spec §7.3).</summary>
    [Fact]
    public void Capsule_InsetTable_SquareSeverity_ProfileBox_Tabs_EdgeAndTopLine() => Sta.Run(() =>
    {
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), style: UiStyles.Capsule);
        h.Open("alerts.events");
        var d = UiStyles.Capsule.Dictionary;
        Color C(string key) => (Color)d[key];
        var table = SurfaceHarness.Descendants(h.Root).OfType<EditorTable>().First(t => t.IsVisible);
        Assert.Equal(Color.FromRgb(0x12, 0x16, 0x1A), ((SolidColorBrush)table.Background).Color);
        var heads = table.Body.Children.OfType<W.Border>().Where(b => b.Style == h.Shell.FindResource("Look.Table.HeadCell")).ToList();
        Assert.NotEmpty(heads);
        Assert.All(heads, b => Assert.Equal(new Thickness(1, 0, 0, 0), b.BorderThickness));
        var cells = table.Body.Children.OfType<W.Border>().Where(b => b.Style == h.Shell.FindResource("Fx.Table.Cell")).ToList();
        Assert.NotEmpty(cells);
        Assert.All(cells, b => Assert.Equal(new Thickness(0), b.BorderThickness));
        var mark = SurfaceHarness.Descendants(table).OfType<System.Windows.Shapes.Rectangle>().First(r => r.Name == "Mark" && r.IsVisible);
        Assert.Equal(8, mark.ActualWidth, 0.5);
        Assert.Contains(((SolidColorBrush)mark.Fill).Color, new[] { C("Fx.Critical"), C("Fx.Warning"), C("Fx.InfoColor") });
        var all = SurfaceHarness.Descendants(h.Root).OfType<FrameworkElement>().Where(e => e.IsVisible).ToList();
        Assert.Contains(all.OfType<W.TextBlock>(), x => Loc.GetKey(x) == "L.S.Shell.Profile");
        var tabs = LookUsabilityTests.ModePill(h.Root).Where(r => r.IsVisible).ToList();
        Assert.Equal(2, tabs.Count);
        var picked = tabs.Single(r => r.IsChecked == true);
        var under = (W.Border)picked.Template.FindName("Under", picked);
        Assert.True(under.IsVisible);
        Assert.Equal(2, under.ActualHeight, 0.5);
        Assert.Contains(all.OfType<W.Border>(), b => b.ActualHeight == 1 && Math.Abs(b.Opacity - 0.78) < 0.001
                                                     && b.Background is SolidColorBrush { Color: var c } && c == C("Fx.Accent"));
        Assert.Contains(all.OfType<System.Windows.Shapes.Path>(), p => p.Name == "Grip");
        var open = all.OfType<W.ContentPresenter>().First(p => p.DataContext is NavPageVM { IsSelected: true });
        var edge = SurfaceHarness.Descendants(open).OfType<W.Border>().First(b => b.Name == "OpenEdge");
        Assert.True(edge.IsVisible);
        Assert.Equal(2, edge.ActualWidth, 0.5);
    });

    /// <summary>Folding never hides a setting the player must see (task 2 review): a section whose row gains an error opens
    /// itself, and its header carries a mark while any row errors.</summary>
    [Fact]
    public void Capsule_AFoldedSection_OpensItself_ForARowsError_AndItsHeaderIsMarked() => Sta.Run(() =>
    {
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), style: UiStyles.Capsule);
        h.Open("alerts.events");
        var row = (SettingVM)h.Shell.Vm.Current!.Find("alerts.events.repeatWait")!;
        var section = h.Shell.Vm.Current!.Sections.Single(s => s.Items.Contains(row));
        var fold = SurfaceHarness.Descendants(h.Root).OfType<ToggleButton>().First(b => b.DataContext == section);
        Func<FrameworkElement?> mark = () => SurfaceHarness.Descendants(fold).OfType<FrameworkElement>().FirstOrDefault(e => e.Name == "ErrorMark");
        Assert.False(mark()!.IsVisible);
        section.IsOpen = false;
        h.Root.UpdateLayout();
        row.Text = "not a number";
        h.Root.UpdateLayout();
        Assert.True(row.HasError);
        Assert.True(section.IsOpen, "the section opens itself for a row's error");
        var shown = SurfaceHarness.Descendants(h.Root).OfType<W.TextBlock>().Where(x => x.Text == row.Error).ToList();
        Assert.True(shown.Any(x => x.IsVisible), "error=" + row.Error + " found=" + shown.Count + " vis=" + string.Join(",", shown.Select(x => x.IsVisible + "/" + x.Visibility + "/" + x.ActualWidth)));
        section.IsOpen = false;
        h.Root.UpdateLayout();
        Assert.True(mark()!.IsVisible, "a folded header is marked while a row has an error");
        row.Text = "5";
        h.Root.UpdateLayout();
        Assert.False(row.HasError);
        Assert.False(mark()!.IsVisible);
    });

    /// <summary>The fold header is an expand / collapse control for a screen reader (its state, the section's title as its
    /// name), not a switch; Space and Enter fold and unfold it.</summary>
    [Fact]
    public void Capsule_TheFoldHeader_IsExpandCollapse_AndSpaceAndEnterFold() => Sta.Run(() =>
    {
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), style: UiStyles.Capsule);
        h.Open("alerts.sounds");
        var fold = SurfaceHarness.Descendants(h.Root).OfType<ToggleButton>().First(b => b.DataContext is SectionVM { Def.Id: "alerts.sounds.main" });
        var section = (SectionVM)fold.DataContext;
        var peer = System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(fold);
        var pattern = (System.Windows.Automation.Provider.IExpandCollapseProvider)peer.GetPattern(System.Windows.Automation.Peers.PatternInterface.ExpandCollapse)!;
        Assert.Null(peer.GetPattern(System.Windows.Automation.Peers.PatternInterface.Toggle));
        Assert.Equal(System.Windows.Automation.ExpandCollapseState.Expanded, pattern.ExpandCollapseState);
        Assert.Equal(ShellHarness.English()[section.TitleKey], peer.GetName());
        pattern.Collapse();
        Assert.False(section.IsOpen);
        Assert.Equal(System.Windows.Automation.ExpandCollapseState.Collapsed, pattern.ExpandCollapseState);
        pattern.Expand();
        Assert.True(section.IsOpen);
        fold.Focus();
        foreach (var expectOpen in new[] { false, true })
        {
            System.Windows.Input.Mouse.Capture(null);
            TestKeyboard.Raise(fold, System.Windows.Input.Key.Enter);
            Assert.Equal(expectOpen, section.IsOpen);
        }
        // A button's Space is WPF's own (ButtonBase, untouched by Capsule): it clicks on the key's release only while the real
        // mouse's left button is up, and it holds the mouse capture until then. When this PC's mouse has the capture or the
        // button (the owner plays), the key is not judged: that is the PC's state, not the header's.
        foreach (var expectOpen in new[] { false, true })
        {
            System.Windows.Input.Mouse.Capture(null);
            TestKeyboard.Raise(fold, System.Windows.Input.Key.Space);
            if (fold.IsMouseCaptured) break;
            Assert.Equal(expectOpen, section.IsOpen);
        }
    });

    /// <summary>Capsule's fold header shows the pointer (Task 2 review: it had no hover): the bar in the hover colour, the
    /// triangle in the accent.</summary>
    [Fact]
    public void Capsule_TheFoldHeader_ShowsThePointer() => Sta.Run(() =>
    {
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), style: UiStyles.Capsule);
        h.Open("alerts.sounds");
        var fold = SurfaceHarness.Descendants(h.Root).OfType<ToggleButton>().First(b => b.DataContext is SectionVM { Def.Id: "alerts.sounds.main" });
        var bar = (W.Border)fold.Template.FindName("Bar", fold);
        var twisty = (System.Windows.Shapes.Path)fold.Template.FindName("Twisty", fold);
        var d = UiStyles.Capsule.Dictionary;
        Assert.Equal((Color)d["Fx.Header"], ((SolidColorBrush)bar.Background).Color);
        LookUsabilityTests.Hover(fold, true);
        try
        {
            Assert.Equal((Color)d["Fx.NavHover"], ((SolidColorBrush)bar.Background).Color);
            Assert.Equal((Color)d["Fx.Accent"], ((SolidColorBrush)twisty.Fill).Color);
        }
        finally { LookUsabilityTests.Hover(fold, false); }
    });

    /// <summary>A section's fold state lives on its view model, so a switch of look (and back) keeps it.</summary>
    [Fact]
    public void Capsule_ASectionsFoldState_SurvivesALookSwitch() => Sta.Run(() =>
    {
        try
        {
            using var h = new ShellHarness(_t.Service, ShellHarness.English(), style: UiStyles.Capsule);
            h.Open("alerts.sounds");
            var section = h.Shell.Vm.Current!.Sections.First(s => s.Def.Id == "alerts.sounds.main");
            section.IsOpen = false;
            UiStyles.Set(UiStyles.Windows11);
            ShellHarness.Pump(100);
            UiStyles.Set(UiStyles.Capsule);
            ShellHarness.Pump(100);
            h.Root.UpdateLayout();
            Assert.False(section.IsOpen, "the fold state is the view model's");
            var fold = SurfaceHarness.Descendants(h.Root).OfType<ToggleButton>().First(b => b.DataContext == section);
            Assert.False(fold.IsChecked, "the header drawn anew shows it folded");
        }
        finally { UiStyles.Set(UiStyles.Windows11); }
    });

    internal static IEnumerable<DependencyObject> Ancestors(DependencyObject e)
    {
        for (var n = System.Windows.Media.VisualTreeHelper.GetParent(e); n != null; n = System.Windows.Media.VisualTreeHelper.GetParent(n)) yield return n;
    }

    // ═══ High contrast (spec §7.7): what a player who needs it sees of the keyboard's focus, the pointer and a pick ═══

    public static IEnumerable<object[]> ContrastPages => new[]
    {
        "alerts.sounds", "alerts.events", "app.look", "clients.groups", "clients.hotkeys", "alerts.look",
    }.Select(id => new object[] { id });

    private static byte[] Pixels(System.Windows.Media.Imaging.RenderTargetBitmap b)
    {
        var px = new byte[b.PixelWidth * b.PixelHeight * 4];
        b.CopyPixels(px, b.PixelWidth * 4, 0);
        return px;
    }

    /// <summary>WPF draws a control's FocusVisualStyle when focus arrives while the keyboard was the last device used; no
    /// real key reaches a test, so the focus visual of the focused element is shown as WPF's own keyboard navigation shows
    /// it (KeyboardNavigation.ShowFocusVisual, internal: the adorner WPF itself adds, in the window's adorner layer), with
    /// WPF's "always show focus visuals" (Windows' keyboard-cues setting) on for that one call.</summary>
    internal static void ShowFocusVisual()
    {
        const System.Reflection.BindingFlags Internal = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
        var navigation = typeof(System.Windows.Input.KeyboardNavigation);
        var show = navigation.GetMethod("ShowFocusVisual", Internal, Type.EmptyTypes);
        var always = navigation.GetProperty("AlwaysShowFocusVisual", Internal);
        if (show == null || always?.SetMethod == null)
            throw new Xunit.Sdk.XunitException("WPF's KeyboardNavigation.ShowFocusVisual() / AlwaysShowFocusVisual changed: find how it shows a focus visual now");
        var was = always.GetValue(null);
        try
        {
            always.SetValue(null, true);
            show.Invoke(null, null);
        }
        finally { always.SetValue(null, was); }
    }

    internal static string Describe(W.Control c)
    {
        var name = System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(c)?.GetName();
        var text = SurfaceHarness.Descendants(c).OfType<W.TextBlock>().Select(t => t.Text).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));
        return $"{c.GetType().Name} '{name}' \"{text}\"";
    }

    /// <summary>Which of the four sides of <paramref name="c"/> show no focus outline: on each side, at a quarter, half
    /// and three quarters of its length, a pixel 2 to 4 px outside the control's bounds must be in the focus colour when
    /// the focus visual is shown and not when it is hidden (so a white line of the page behind it does not count).</summary>
    /// <remarks>An item of a list or a table (a ListBoxItem, a ListViewItem) draws its 2 px ring inside itself instead: its
    /// list scrolls, and the scroller would cut a ring outside it. For it the ring's pixels are 0 to 1 px inside its
    /// bounds, in the focus colour while it has the focus and not once the focus is gone. Any other control must show
    /// the outline WPF draws for its FocusVisualStyle.</remarks>
    private static List<string> SidesWithoutOutline(FrameworkElement renderRoot, W.Control c, Color focus)
    {
        System.Windows.Media.Imaging.RenderTargetBitmap on, off;
        bool inside = c is W.ListBoxItem && c.FocusVisualStyle == null;
        if (inside)
        {
            on = Snapshot.Render(renderRoot);
            System.Windows.Input.Keyboard.ClearFocus();
            renderRoot.UpdateLayout();
            off = Snapshot.Render(renderRoot);
        }
        else
        {
            var layer = System.Windows.Documents.AdornerLayer.GetAdornerLayer(c);
            var adorners = layer?.GetAdorners(c) ?? Array.Empty<System.Windows.Documents.Adorner>();
            if (adorners.Length == 0) return new List<string> { "no focus visual at all" };
            on = Snapshot.Render(renderRoot);
            foreach (var a in adorners) a.Visibility = Visibility.Hidden;
            renderRoot.UpdateLayout();
            off = Snapshot.Render(renderRoot);
            foreach (var a in adorners) a.Visibility = Visibility.Visible;
            renderRoot.UpdateLayout();
        }
        int w = on.PixelWidth, hgt = on.PixelHeight;
        byte[] pOn = Pixels(on), pOff = Pixels(off);
        bool Is(byte[] p, int x, int y)
        {
            if (x < 0 || y < 0 || x >= w || y >= hgt) return false;
            int i = (y * w + x) * 4;
            return Math.Abs(p[i + 2] - focus.R) < 40 && Math.Abs(p[i + 1] - focus.G) < 40 && Math.Abs(p[i] - focus.B) < 40;
        }
        bool Drawn(int x, int y) => Is(pOn, x, y) && !Is(pOff, x, y);
        var r = c.TransformToAncestor(renderRoot).TransformBounds(new Rect(c.RenderSize));
        int left = (int)Math.Floor(r.Left), right = (int)Math.Ceiling(r.Right) - 1, top = (int)Math.Floor(r.Top), bottom = (int)Math.Ceiling(r.Bottom) - 1;
        var along = new[] { 0.25, 0.5, 0.75 };
        // Outside: 2 to 4 px out; inside (an item's own ring): 0 to 1 px in.
        var away = inside ? new[] { 0, -1 } : new[] { 2, 3, 4 };
        var missing = new List<string>();
        if (!along.Any(t => away.Any(d => Drawn(left - d, (int)(r.Top + t * r.Height))))) missing.Add("left");
        if (!along.Any(t => away.Any(d => Drawn(right + d, (int)(r.Top + t * r.Height))))) missing.Add("right");
        if (!along.Any(t => away.Any(d => Drawn((int)(r.Left + t * r.Width), top - d)))) missing.Add("top");
        if (!along.Any(t => away.Any(d => Drawn((int)(r.Left + t * r.Width), bottom + d)))) missing.Add("bottom");
        return missing;
    }

    /// <summary>High contrast (spec §7.7): focus is a 2 px outline 2 px away on every control a keyboard reaches, drawn and
    /// not cut off. Every control of the page that takes the keyboard's focus (rows, cards, the mode buttons, navigation
    /// entries, the help link, key boxes, colour boxes) is focused, its focus visual shown, and the window rendered: the
    /// outline's pixels stand 2 to 4 px outside it on all four sides.</summary>
    [Theory]
    [MemberData(nameof(ContrastPages))]
    public void Contrast_FocusIsATwoPixelOutline_OnEveryControl(string page) => Sta.Run(() =>
    {
        using var eve = new TempDir();
        ShellHarness.ShowEverything(_t.Service.Settings, eve.Path, _t.Service.ConfigDirectory);
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), style: UiStyles.Contrast);
        h.Open(page);
        var focus = (Color)UiStyles.Contrast.Dictionary["Fx.Focus"];
        var renderRoot = (FrameworkElement)System.Windows.Media.VisualTreeHelper.GetChild(h.Shell, 0);
        // A gallery card's miniature holds controls of its own look, drawn and never reached (a card is one radio button).
        var reached = SurfaceHarness.Descendants(h.Root).OfType<W.Control>()
            .Where(c => c.Focusable && c.IsTabStop && c.IsVisible && c.IsEnabled && c.ActualWidth > 0 && c is not W.ScrollViewer
                        && !Ancestors(c).OfType<W.RadioButton>().Any())
            .ToList();
        Assert.True(reached.Count > 5, $"only {reached.Count} controls take the focus on {page}");
        var failures = new List<string>();
        foreach (var c in reached)
        {
            c.BringIntoView(new Rect(-8, -8, c.ActualWidth + 16, c.ActualHeight + 16));
            renderRoot.UpdateLayout();
            if (!c.Focus() || !c.IsKeyboardFocused) { failures.Add(Describe(c) + ": takes no keyboard focus"); continue; }
            ShowFocusVisual();
            renderRoot.UpdateLayout();
            var missing = SidesWithoutOutline(renderRoot, c, focus);
            if (missing.Count > 0) failures.Add(Describe(c) + ": " + string.Join("/", missing));
        }
        Assert.True(failures.Count == 0, $"{failures.Count} of {reached.Count} controls on {page} lack the outline: " + string.Join("; ", failures.Distinct()));
    });

    /// <summary>Hosts <paramref name="content"/> in an off-screen window of High contrast (a black page), laid out.</summary>
    private static Window ContrastWindow(UIElement content, double width = 300, double height = 220)
    {
        var window = TestStyles.Window(UiStyles.Current);
        window.Width = width;
        window.Height = height;
        window.Content = new W.Border { Background = new SolidColorBrush((Color)UiStyles.Contrast.Dictionary["Fx.Bg"]), Padding = new Thickness(12), Child = content };
        window.Show();
        ((FrameworkElement)window.Content).UpdateLayout();
        return window;
    }

    private sealed class PointedItem : W.ComboBoxItem { public void Point() => IsHighlighted = true; }
    private sealed class PointedMenuItem : W.MenuItem { public void Point() => IsHighlighted = true; }

    /// <summary>The pixels of <paramref name="e"/>'s bounds in a picture of <paramref name="root"/> (B, G, R, A each).</summary>
    private static byte[] Region(FrameworkElement root, FrameworkElement e)
    {
        var px = Pixels(Snapshot.Render(root));
        int w = (int)Math.Ceiling(root.ActualWidth);
        var r = e.TransformToAncestor(root).TransformBounds(new Rect(e.RenderSize));
        var region = new List<byte>();
        for (int y = (int)r.Top; y < (int)r.Bottom; y++)
            for (int x = (int)r.Left; x < (int)r.Right; x++)
                region.AddRange(px.AsSpan((y * w + x) * 4, 4).ToArray());
        return region.ToArray();
    }

    /// <summary>How much of <paramref name="e"/> is near white (its fill) and how much near black.</summary>
    private static (double White, double Black) Fill(FrameworkElement root, FrameworkElement e)
    {
        var px = Pixels(Snapshot.Render(root));
        int w = (int)Math.Ceiling(root.ActualWidth);
        var r = e.TransformToAncestor(root).TransformBounds(new Rect(e.RenderSize));
        int white = 0, black = 0, all = 0;
        for (int y = (int)r.Top + 1; y < (int)r.Bottom - 1; y++)
            for (int x = (int)r.Left + 1; x < (int)r.Right - 1; x++)
            {
                int i = (y * w + x) * 4;
                all++;
                if (px[i] > 0xE0 && px[i + 1] > 0xE0 && px[i + 2] > 0xE0) white++;
                else if (px[i] < 0x20 && px[i + 1] < 0x20 && px[i + 2] < 0x20) black++;
            }
        return (white / (double)all, black / (double)all);
    }

    /// <summary>High contrast, spec §7.7 "the pointed item inverted": the item a dropdown list and a menu point at is white
    /// with black text (not black on black), so arrowing through a list shows where the keyboard is.</summary>
    [Fact]
    public void Contrast_APointedDropdownOrMenuItem_IsInverted() => Sta.Run(() =>
    {
        using var look = TestStyles.Use(UiStyles.Contrast);
        var item = new PointedItem { Content = "Siren" };
        var menu = new PointedMenuItem { Header = "Copy" };
        var panel = new W.StackPanel();
        panel.Children.Add(item);
        panel.Children.Add(menu);
        var window = ContrastWindow(panel);
        try
        {
            item.Style = (Style)window.FindResource(typeof(W.ComboBoxItem));
            menu.Style = (Style)window.FindResource(typeof(W.MenuItem));
            panel.UpdateLayout();
            var root = (FrameworkElement)window.Content;
            Assert.True(Fill(root, item).Black > 0.6, "a dropdown item at rest is black");
            Assert.True(Fill(root, menu).Black > 0.6, "a menu item at rest is black");
            item.Point();
            menu.Point();
            panel.UpdateLayout();
            var (itemWhite, itemBlack) = Fill(root, item);
            var (menuWhite, menuBlack) = Fill(root, menu);
            Assert.True(itemWhite > 0.6 && itemBlack > 0.003, $"the pointed dropdown item is white with black text (white {itemWhite:P0}, black {itemBlack:P0})");
            Assert.True(menuWhite > 0.6 && menuBlack > 0.003, $"the pointed menu item is white with black text (white {menuWhite:P0}, black {menuBlack:P0})");
        }
        finally { window.Close(); }
    });

    /// <summary>The tray's menu (drawn in code, FluentMenu) in High contrast: the pointed item inverted, white with black
    /// text; the checked one cyan (Fx.Menu.Check = Invert).</summary>
    [Fact]
    public void Contrast_TheTrayMenusPointedItem_IsInverted() => Sta.Run(() =>
    {
        var before = UiPalette.Current;
        try
        {
            UiPalette.Use(UiPalette.From(UiStyles.Contrast.Dictionary));
            using var menu = new System.Windows.Forms.ContextMenuStrip();
            Views.FluentMenu.Style(menu, showIcons: false);
            var pointed = new System.Windows.Forms.ToolStripMenuItem("Settings");
            menu.Items.AddRange(new System.Windows.Forms.ToolStripItem[] { pointed, new System.Windows.Forms.ToolStripMenuItem("Pause hotkeys") });
            menu.PerformLayout();
            pointed.Select();
            Assert.True(pointed.Selected, "the item is pointed at");
            using var bmp = MenuSnapshot.Render(menu, "contrast-tray-pointed");
            var b = pointed.Bounds;
            int white = 0, black = 0, all = 0;
            for (int y = b.Top + 3; y < b.Bottom - 3; y++)
                for (int x = b.Left + menu.LogicalToDeviceUnits(8); x < b.Right - menu.LogicalToDeviceUnits(8); x++)
                {
                    var p = bmp.GetPixel(x, y);
                    all++;
                    if (p.R > 0xE0 && p.G > 0xE0 && p.B > 0xE0) white++;
                    else if (p.R < 0x20 && p.G < 0x20 && p.B < 0x20) black++;
                }
            Assert.True(white > all * 0.6 && black > 0, $"the pointed tray item is white with black text (white {white}/{all}, black {black})");
        }
        finally { UiPalette.Use(before); }
    });

    /// <summary>High contrast: a table's or list's row shows the keyboard's focus as the 2 px outline, and a picked row that
    /// has the focus looks different from a row that only has the focus (the pick does not vanish under the focus).</summary>
    [Fact]
    public void Contrast_ARowsFocus_IsTheOutline_AndAPickedFocusedRowDiffersFromAFocusedOne() => Sta.Run(() =>
    {
        using var look = TestStyles.Use(UiStyles.Contrast);
        var view = new W.GridView();
        view.Columns.Add(new W.GridViewColumn { Header = "Event", Width = 160, DisplayMemberBinding = new System.Windows.Data.Binding() });
        var table = new W.ListView { View = view, ItemsSource = new[] { "Under attack", "Warp scrambled", "Left behind" } };
        var list = new W.ListBox { ItemsSource = new[] { "Fixture One", "Fixture Two", "Fixture Three" }, Margin = new Thickness(0, 12, 0, 0) };
        var panel = new W.StackPanel();
        panel.Children.Add(table);
        panel.Children.Add(list);
        var window = ContrastWindow(panel, 320, 360);
        try
        {
            var root = (FrameworkElement)System.Windows.Media.VisualTreeHelper.GetChild(window, 0);
            var focus = (Color)UiStyles.Contrast.Dictionary["Fx.Focus"];
            foreach (W.ListBox box in new W.ListBox[] { table, list })
            {
                var row = (W.ListBoxItem)box.ItemContainerGenerator.ContainerFromIndex(1);
                Assert.True(row.Focus() && row.IsKeyboardFocused, $"{row.GetType().Name} takes the focus");
                ShowFocusVisual();
                root.UpdateLayout();
                var missing = SidesWithoutOutline(root, row, focus);
                Assert.True(missing.Count == 0, $"{row.GetType().Name}: no outline on {string.Join("/", missing)}");
                Assert.True(row.Focus() && row.IsKeyboardFocused, "the focus comes back");
                root.UpdateLayout();
                var focusedOnly = Region(root, row);
                row.IsSelected = true;
                root.UpdateLayout();
                var pickedAndFocused = Region(root, row);
                int differ = 0;
                for (int i = 0; i < Math.Min(focusedOnly.Length, pickedAndFocused.Length); i += 4)
                    if (Math.Abs(focusedOnly[i] - pickedAndFocused[i]) + Math.Abs(focusedOnly[i + 1] - pickedAndFocused[i + 1]) + Math.Abs(focusedOnly[i + 2] - pickedAndFocused[i + 2]) > 60) differ++;
                Assert.True(differ > 40, $"{row.GetType().Name}: a picked row with the focus looks like a focused one ({differ} px differ)");
            }
        }
        finally { window.Close(); }
    });

    /// <summary>The setters of every trigger on <paramref name="property"/> = True of a style (and the styles it is based
    /// on) and of its template.</summary>
    private static List<Setter> SettersOn(Style style, string property)
    {
        var found = new List<Setter>();
        bool On(TriggerBase t) => t is Trigger { Property.Name: var p, Value: true } && p == property;
        for (var s = style; s != null; s = s.BasedOn)
        {
            found.AddRange(s.Triggers.Where(On).SelectMany(t => ((Trigger)t).Setters.OfType<Setter>()));
            var template = s.Setters.OfType<Setter>().FirstOrDefault(x => x.Property == W.Control.TemplateProperty)?.Value as W.ControlTemplate;
            if (template != null) found.AddRange(template.Triggers.Where(On).SelectMany(t => ((Trigger)t).Setters.OfType<Setter>()));
        }
        return found;
    }

    /// <summary>High contrast, spec §7.7 "hover visible without colour": on black every hover shade is black, so each
    /// control the pointer can rest on changes a line's thickness or shows a mark (an outline, an underline) under it.</summary>
    [Fact]
    public void Contrast_EveryHover_ChangesAShapeNotOnlyAColour() => Sta.Run(() =>
    {
        using var look = TestStyles.Use(UiStyles.Contrast);
        var window = TestStyles.Window(UiStyles.Current);
        try
        {
            var styles = new Dictionary<string, Style>
            {
                ["Button"] = (Style)window.FindResource(typeof(W.Button)),
                ["ToggleButton"] = (Style)window.FindResource(typeof(ToggleButton)),
                ["ListViewItem"] = (Style)window.FindResource(typeof(W.ListViewItem)),
                ["ListBoxItem"] = (Style)window.FindResource(typeof(W.ListBoxItem)),
            };
            foreach (var key in new[] { "Fx.IconButton", "Fx.KeyCap", "Fx.Swatch", "Look.Card", "Look.Help", "Fx.Nav.Entry", "Contrast.Segment" })
                styles[key] = (Style)window.FindResource(key);
            bool Shape(Setter s) => s.Value is Thickness || s.Value is Visibility.Visible || s.Property.Name is "BorderThickness" or "TextDecorations";
            var colourOnly = styles.Where(kv => !SettersOn(kv.Value, "IsMouseOver").Any(Shape)).Select(kv => kv.Key).ToList();
            Assert.True(colourOnly.Count == 0, "a hover by colour alone (black on black): " + string.Join(", ", colourOnly));
        }
        finally { window.Close(); }
    });

    /// <summary>High contrast: a toggle button held in (on) is filled cyan with black text, not only an edge of another
    /// colour.</summary>
    [Fact]
    public void Contrast_AToggleButtonsOnState_IsAFill_NotAColouredEdge() => Sta.Run(() =>
    {
        using var look = TestStyles.Use(UiStyles.Contrast);
        var toggle = new ToggleButton { Content = "Mute", Width = 120 };
        var window = ContrastWindow(toggle);
        try
        {
            var root = (FrameworkElement)window.Content;
            var off = Fill(root, toggle);
            toggle.IsChecked = true;
            root.UpdateLayout();
            var on = Fill(root, toggle);
            Assert.True(off.Black > 0.6, "off: black inside");
            Assert.True(on.Black < 0.3, $"on: filled, not black inside ({on.Black:P0} black)");
        }
        finally { window.Close(); }
    });

    /// <summary>High contrast: the help link opens and closes the help with Tab to reach it, then Enter or Space, as a link
    /// and a button do; under the keyboard's focus it shows one ring, the 2 px outline (not its own 1 px edge as well).</summary>
    [Fact]
    public void Contrast_TheHelpLink_IsReachedByTab_AndEnterAndSpaceToggleIt_WithOneRing() => Sta.Run(() =>
    {
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), style: UiStyles.Contrast);
        h.Open("alerts.sounds");
        var link = SurfaceHarness.Descendants(h.Root).OfType<ToggleButton>().First(b => b.IsVisible && Loc.GetNameKey(b) == "L.S.Shell.Help");
        var first = SurfaceHarness.Descendants(h.Root).OfType<W.Control>().First(c => c.Focusable && c.IsTabStop && c.IsVisible && c.IsEnabled);
        Assert.True(first.Focus());
        for (int i = 0; i < 80 && !link.IsKeyboardFocused; i++) TestKeyboard.Press(System.Windows.Input.Key.Tab);
        Assert.True(link.IsKeyboardFocused, "Tab reaches the help link");
        Assert.DoesNotContain(SurfaceHarness.Descendants(link).OfType<W.Border>(), b => b.Name == "Edge" && b.IsVisible);
        var open = h.Shell.Vm.HelpOpen;
        System.Windows.Input.Mouse.Capture(null);
        TestKeyboard.Raise(link, System.Windows.Input.Key.Enter);
        Assert.Equal(!open, h.Shell.Vm.HelpOpen);
        TestKeyboard.Raise(link, System.Windows.Input.Key.Enter);
        Assert.Equal(open, h.Shell.Vm.HelpOpen);
        // Space is WPF's own (ButtonBase): it clicks on the key's release only while the real mouse's left button is up (see
        // Capsule's fold header); when this PC's mouse holds it, the key is not judged.
        System.Windows.Input.Mouse.Capture(null);
        TestKeyboard.Raise(link, System.Windows.Input.Key.Space);
        if (!link.IsMouseCaptured) Assert.Equal(!open, h.Shell.Vm.HelpOpen);
    });

    /// <summary>High contrast: a screen reader reads a severity as its word (Critical, Warning), from the automation tree
    /// of the severity part; the triangle is a drawing, with nothing for the reader; the page's title is the group and the
    /// page, without the "›" between them.</summary>
    [Fact]
    public void Contrast_AScreenReaderReadsTheSeverityWord_NotTheTriangle_NorTheTitlesSeparator() => Sta.Run(() =>
    {
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), style: UiStyles.Contrast);
        h.Open("alerts.events");
        var en = ShellHarness.English();
        var words = SurfaceHarness.Descendants(h.Root).OfType<W.TextBlock>().Where(t => t.IsVisible && t.Name == "Word").ToList();
        Assert.Contains(words, t => Loc.GetKey(t) == "L.S.Sev.critical");
        Assert.Contains(words, t => Loc.GetKey(t) == "L.S.Sev.warning");
        foreach (var word in words.Where(t => Loc.GetKey(t) is "L.S.Sev.critical" or "L.S.Sev.warning"))
        {
            var part = (FrameworkElement)System.Windows.Media.VisualTreeHelper.GetParent(word);
            // The reader walks the peers of the part's nearest ancestor that has one: the word is there, by its text.
            System.Windows.Automation.Peers.AutomationPeer? host = null;
            for (DependencyObject? n = part; n != null && host == null; n = System.Windows.Media.VisualTreeHelper.GetParent(n))
                if (n is UIElement u) host = System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(u);
            Assert.NotNull(host);
            var names = new List<string>();
            void Walk(System.Windows.Automation.Peers.AutomationPeer p, int depth)
            {
                if (depth > 6) return;
                p.ResetChildrenCache();   // WPF's cached list can be from mid-build (S5 final review I-1)
                foreach (var child in p.GetChildren() ?? new List<System.Windows.Automation.Peers.AutomationPeer>())
                {
                    if (child.IsContentElement() || child.IsControlElement()) names.Add(child.GetName());
                    Walk(child, depth + 1);
                }
            }
            Walk(host!, 0);
            Assert.Contains(en[Loc.GetKey(word)!], names);
            Assert.DoesNotContain(names, n => n.Contains('▲') || n.Contains('△'));
            var shape = SurfaceHarness.Descendants(part).OfType<System.Windows.Shapes.Path>().Single(p => p.Name == "Shape");
            var shapePeer = System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(shape);
            Assert.True(shapePeer == null || string.IsNullOrEmpty(shapePeer.GetName()), "the triangle has no name of its own");
        }
        var separator = SurfaceHarness.Descendants(h.Root).OfType<W.TextBlock>().First(t => t.IsVisible && t.Text.Contains('›'));
        var separatorPeer = System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(separator);
        Assert.True(separatorPeer == null || (!separatorPeer.IsContentElement() && !separatorPeer.IsControlElement()), "the title's › is not read");
    });

    /// <summary>High contrast: a long title (a translation, a big Windows text size) wraps instead of being cut off.</summary>
    [Fact]
    public void Contrast_ALongTitle_Wraps() => Sta.Run(() =>
    {
        var style = (Style)UiStyles.Contrast.Dictionary["Contrast.Title"];
        Assert.Contains(style.Setters.OfType<Setter>(), s => s.Property == W.TextBlock.TextWrappingProperty && Equals(s.Value, TextWrapping.Wrap));
    });

    /// <summary>High contrast: larger text; a section's rows in one outlined box; the on/off control a switch with the
    /// words On and Off; the slider's thumb three rings.</summary>
    [Fact]
    public void Contrast_RowsInOneOutlinedBox_ASwitchWithWords_ARingThumb() => Sta.Run(() =>
    {
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), style: UiStyles.Contrast);
        h.Open("alerts.sounds");
        var d = UiStyles.Contrast.Dictionary;
        Assert.Equal(15.0, (double)d["Fx.Size.Body"]);
        var enabled = SurfaceHarness.Descendants(h.Root).OfType<W.TextBlock>().First(x => x.IsVisible && Loc.GetKey(x) == "L.S.alerts.sounds.enabled");
        bool IsOutline(W.Border b) => b.BorderBrush is SolidColorBrush { Color: var c } && c == (Color)d["Fx.Border"]
                                      && b.BorderThickness == new Thickness(1) && b.CornerRadius == (CornerRadius)d["Fx.Radius"];
        Assert.Contains(Ancestors(enabled).OfType<W.Grid>(), g => g.Children.OfType<W.Border>().Any(IsOutline));
        var card = Ancestors(enabled).OfType<W.ContentPresenter>().First(p => p.DataContext is SettingVM);
        var toggle = SurfaceHarness.Descendants(card).OfType<W.CheckBox>().First();
        var state = (W.TextBlock)toggle.Template.FindName("State", toggle);
        Assert.Equal(toggle.IsChecked == true ? "L.S.On" : "L.S.Off", Loc.GetKey(state));
        var slider = SurfaceHarness.Descendants(h.Root).OfType<W.Slider>().First(s => s.IsVisible);
        var thumb = SurfaceHarness.Descendants(slider).OfType<Thumb>().First();
        Assert.Equal(3, SurfaceHarness.Descendants(thumb).OfType<System.Windows.Shapes.Ellipse>().Count(e => e.Name != "Ring"));
    });

    /// <summary>High contrast: severity by shape (▲ filled, △ outlined) and word; the help a link; the group in the title,
    /// in regular weight; the outlined profile; the picked mode button cyan.</summary>
    [Fact]
    public void Contrast_SeverityByShape_AHelpLink_TheGroupInTheTitle_JoinedModeButtons() => Sta.Run(() =>
    {
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), style: UiStyles.Contrast);
        h.Open("alerts.events");
        var d = UiStyles.Contrast.Dictionary;
        var all = SurfaceHarness.Descendants(h.Root).OfType<FrameworkElement>().Where(e => e.IsVisible).ToList();
        var shapes = all.OfType<System.Windows.Shapes.Path>().Where(p => p.Name == "Shape").ToList();
        Assert.Contains(shapes, p => p.Fill is SolidColorBrush);
        Assert.Contains(shapes, p => p.Fill == null && p.Stroke is SolidColorBrush);
        var help = all.OfType<ToggleButton>().First(b => Loc.GetNameKey(b) == "L.S.Shell.Help");
        var link = SurfaceHarness.Descendants(help).OfType<W.TextBlock>().First();
        Assert.Equal("L.S.Shell.Help", Loc.GetKey(link));
        Assert.True(link.TextDecorations is { Count: > 0 }, "the help is underlined");
        Assert.Equal((Color)d["Fx.Link"], ((SolidColorBrush)link.Foreground).Color);
        var group = all.OfType<W.TextBlock>().First(x => Loc.GetKey(x) == "L.S.Nav.Alerts" && x.FontSize == (double)d["Fx.Size.Title"]);
        Assert.Equal(FontWeights.Normal, group.FontWeight);
        Assert.Contains(all.OfType<W.TextBlock>(), x => Loc.GetKey(x) == "L.S.Shell.Profile");
        var picked = LookUsabilityTests.ModePill(h.Root).Single(r => r.IsVisible && r.IsChecked == true);
        Assert.Equal((Color)d["Fx.Accent"], ((SolidColorBrush)((W.Border)picked.Template.FindName("Bd", picked)).Background).Color);
    });

    /// <summary>Blueprint (spec §7.9): the navigation numbered (a group "04", a page "04.3"); a section's number in a circle,
    /// its title in capitals and a line; the on/off box crossed when on; the slider a ruler; Simple and All settings two
    /// crossed boxes.</summary>
    [Fact]
    public void Blueprint_NumberedIndexAndSections_CrossedBoxes_ARuler() => Sta.Run(() =>
    {
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), style: UiStyles.Blueprint);
        h.Open("alerts.sounds");
        var english = ShellHarness.English();
        var all = SurfaceHarness.Descendants(h.Root).OfType<FrameworkElement>().Where(e => e.IsVisible).ToList();
        var open = all.OfType<W.ContentPresenter>().First(p => p.DataContext is NavPageVM { IsSelected: true });
        var page = (NavPageVM)open.DataContext;
        var number = SurfaceHarness.Descendants(open).OfType<W.TextBlock>().First(t => t.Name == "Number");
        Assert.Equal($"{page.GroupOrdinal:00}.{page.Ordinal}", number.Text);
        var group = all.OfType<W.ContentPresenter>().First(p => p.DataContext is NavGroupVM { IsExpanded: true });
        Assert.Contains(SurfaceHarness.Descendants(group).OfType<W.TextBlock>(), t => t.Text == $"{((NavGroupVM)group.DataContext).Ordinal:00}");
        var heading = all.OfType<W.TextBlock>().First(t => Loc.GetKey(t) == "L.S.Sec.alerts.sounds.main");
        Assert.Equal(english["L.S.Sec.alerts.sounds.main"].ToUpperInvariant(), heading.Text);
        var section = Ancestors(heading).OfType<W.DockPanel>().First();
        Assert.Contains(SurfaceHarness.Descendants(section).OfType<W.TextBlock>(), t => t.Text == "1");
        Assert.Contains(SurfaceHarness.Descendants(section).OfType<System.Windows.Shapes.Ellipse>(), e => e.ActualWidth > 20);
        var box = all.OfType<W.CheckBox>().First(c => c.Style == h.Shell.FindResource("Fx.ToggleSwitch"));
        var cross = (FrameworkElement)box.Template.FindName("Cross", box);
        Assert.Equal(box.IsChecked == true, cross.IsVisible);
        // Both states, so the guard can fail whichever way the page opens: the cross shows exactly when the box is on.
        box.IsChecked = box.IsChecked != true;
        Assert.Equal(box.IsChecked == true, cross.IsVisible);
        box.IsChecked = box.IsChecked != true;
        Assert.Equal(box.IsChecked == true, cross.IsVisible);
        var slider = all.OfType<W.Slider>().First();
        Assert.Equal(3, SurfaceHarness.Descendants(slider).OfType<Thumb>().First().ActualWidth, 0.5);
        Assert.Contains(SurfaceHarness.Descendants(slider).OfType<System.Windows.Shapes.Rectangle>(), r => r.Name == "Ticks" && r.OpacityMask is System.Windows.Media.DrawingBrush);
        var showing = LookUsabilityTests.ModePill(h.Root).Where(r => r.IsVisible).ToList();
        Assert.Equal(2, showing.Count);
        Assert.All(showing, r => Assert.NotNull(r.Template.FindName("Cross", r)));
    });

    /// <summary>Blueprint: a drawn table (a line on every cell's left, a line above every row), its dropdowns without an
    /// outline; severity ▲ or △ and the word in capitals; "HELP" in the header.</summary>
    [Fact]
    public void Blueprint_ADrawnTable_SeverityInCapitals_AndHelp() => Sta.Run(() =>
    {
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), style: UiStyles.Blueprint);
        h.Open("alerts.events");
        var english = ShellHarness.English();
        var table = SurfaceHarness.Descendants(h.Root).OfType<EditorTable>().First(t => t.IsVisible);
        Assert.Equal(new Thickness(1), table.BorderThickness);
        var cells = table.Body.Children.OfType<W.Border>().Where(b => b.Style == h.Shell.FindResource("Fx.Table.Cell")).ToList();
        Assert.NotEmpty(cells);
        Assert.All(cells, b => Assert.Equal(new Thickness(1, 0, 0, 0), b.BorderThickness));
        var rows = table.Body.Children.OfType<W.Border>().Where(b => b.Style == h.Shell.FindResource("Fx.Table.Row")).ToList();
        Assert.All(rows, b => Assert.Equal(new Thickness(0, 1, 0, 0), b.BorderThickness));
        var dropdown = SurfaceHarness.Descendants(table).OfType<W.ComboBox>().FirstOrDefault(c => c.IsVisible);
        if (dropdown != null) Assert.Equal(new Thickness(0), dropdown.BorderThickness);
        var words = SurfaceHarness.Descendants(table).OfType<W.TextBlock>().Where(t => t.Name == "Word" && t.IsVisible).ToList();
        Assert.Contains(words, t => t.Text == english["L.S.Sev.critical"].ToUpperInvariant());
        Assert.Contains(SurfaceHarness.Descendants(table).OfType<System.Windows.Shapes.Path>(), p => p.Name == "Shape" && p.IsVisible);
        var help = SurfaceHarness.Descendants(h.Root).OfType<ToggleButton>().First(b => Loc.GetNameKey(b) == "L.S.Shell.Help" && b.IsVisible);
        Assert.Contains(SurfaceHarness.Descendants(help).OfType<W.TextBlock>(), t => t.Text == english["L.S.Shell.HelpShort"].ToUpperInvariant());
    });

    /// <summary>Blueprint: a 2 px frame 10 px inside the window with four centre marks; the sheet index; Home numbered 01;
    /// a title block whose cells follow the open page (O21).</summary>
    [Fact]
    public void Blueprint_AFrameWithCentreMarks_TheSheetIndex_AndATitleBlock() => Sta.Run(() =>
    {
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), style: UiStyles.Blueprint);
        h.Open("alerts.sounds");
        var english = ShellHarness.English();
        var vm = h.Shell.Vm;
        List<FrameworkElement> All() => SurfaceHarness.Descendants(h.Root).OfType<FrameworkElement>().Where(e => e.IsVisible).ToList();
        var all = All();
        var frame = all.OfType<W.Border>().First(b => b.Name == "Frame");
        Assert.Equal(new Thickness(2), frame.BorderThickness);
        Assert.Equal(new Thickness(10), frame.Margin);
        Assert.Equal(2, all.OfType<W.Border>().Count(b => b.ActualWidth == 1 && b.ActualHeight == 8));
        Assert.Equal(2, all.OfType<W.Border>().Count(b => b.ActualWidth == 8 && b.ActualHeight == 1));
        Assert.Contains(all.OfType<W.TextBlock>(), t => t.Text == english["L.S.Shell.SheetIndex"].ToUpperInvariant());
        var open = vm.Groups.SelectMany(g => g.Pages).Single(p => p.IsSelected);
        var group = vm.Groups.Single(g => g.Pages.Contains(open));
        Assert.Equal($"{open.GroupOrdinal:00}.{open.Ordinal}", vm.SheetNumber);
        Assert.Equal(string.Format(english["L.S.Shell.PlaceOf"], open.Ordinal, group.Pages.Count), vm.PlaceInGroup);
        Assert.Equal(string.Format(english["L.S.Shell.InGroup"], english[group.TitleKey]), vm.InGroupText);
        Assert.Equal(AboutActions.VersionText, vm.Version);
        Assert.Contains(all.OfType<W.TextBlock>(), t => t.Name == "SheetNumber" && t.Text == vm.SheetNumber);
        Assert.Contains(all.OfType<W.TextBlock>(), t => t.Text == vm.PlaceInGroup.ToUpperInvariant());
        Assert.Contains(all.OfType<W.TextBlock>(), t => t.Text == vm.Version);
        // A character page: its entry is its parent's (Characters, in Clients); the group named and the place counted are
        // the same group's (Task 9 review: it read "In Characters", "2 of 4" of Clients).
        h.Open("character/Fixture Alpha");
        var parent = vm.Groups.SelectMany(g => g.Pages).Single(p => p.IsSelected);
        var parentGroup = vm.Groups.Single(g => g.Pages.Contains(parent));
        Assert.Equal(string.Format(english["L.S.Shell.InGroup"], english[parentGroup.TitleKey]), vm.InGroupText);
        Assert.Equal(string.Format(english["L.S.Shell.PlaceOf"], parent.Ordinal, parentGroup.Pages.Count), vm.PlaceInGroup);
        h.Open("home");
        Assert.Equal("01", vm.SheetNumber);
        Assert.Contains(All().OfType<W.TextBlock>(), t => t.Text == "01");
    });

    /// <summary>Blueprint's profile button shows the pointer (fix round C re-review: it had no hover): an edge in the line
    /// blue, apart from the keyboard focus's white.</summary>
    [Fact]
    public void Blueprint_TheProfileButton_ShowsThePointer() => Sta.Run(() =>
    {
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), style: UiStyles.Blueprint);
        h.Open("alerts.sounds");
        var button = SurfaceHarness.Descendants(h.Root).OfType<W.Button>()
            .Single(b => b.IsVisible && ReferenceEquals(b.Command, h.Shell.Frame.ProfileMenuCommand));
        var edge = (W.Border)button.Template.FindName("Edge", button);
        Assert.False(edge.IsVisible);
        LookUsabilityTests.Hover(button, true);
        h.Root.UpdateLayout();
        try
        {
            Assert.True(edge.IsVisible, "no edge under the pointer");
            Assert.Equal((Color)UiStyles.Blueprint.Dictionary["Fx.Border"], ((SolidColorBrush)edge.BorderBrush).Color);
        }
        finally { LookUsabilityTests.Hover(button, false); }
    });

    /// <summary>Task 9 review (Important): a long profile name at the window's narrowest (960) ends in "…" and the title
    /// block's last cell, VERSION, stays inside the page.</summary>
    [Fact]
    public void Blueprint_ALongProfileName_KeepsTheTitleBlockInsideThePage() => Sta.Run(() =>
    {
        _t.Service.Settings.LastUsedProfile = "Fixture " + new string('W', 80);
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), style: UiStyles.Blueprint, width: 960);
        h.Open("alerts.sounds");
        var all = SurfaceHarness.Descendants(h.Root).OfType<FrameworkElement>().Where(e => e.IsVisible).ToList();
        var version = all.OfType<W.TextBlock>().Single(t => t.Text == h.Shell.Vm.Version);
        var name = all.OfType<W.TextBlock>().Single(t => t.Text == h.Shell.Vm.ProfileName.ToUpperInvariant());
        Assert.Equal(TextTrimming.CharacterEllipsis, name.TextTrimming);
        double right = version.TransformToAncestor(h.Root).TransformBounds(new Rect(version.RenderSize)).Right;
        Assert.True(right <= h.Root.ActualWidth, $"VERSION ends at {right:F0}, the window is {h.Root.ActualWidth:F0} wide");
    });

    /// <summary>Ink (spec §7.12): a section is two columns, its number over its title on the left (190 px), its rows on the
    /// right, a rule under it; the on/off box filled with an inset when on; a text box an underline, 3 px while focused (its template's
    /// trigger: an off-screen test window does not get the keyboard's focus).</summary>
    [Fact]
    public void Ink_TwoColumnSections_AnInsetBox_UnderlinedInputs() => Sta.Run(() =>
    {
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), style: UiStyles.Ink);
        h.Open("alerts.sounds");
        var d = UiStyles.Ink.Dictionary;
        var all = SurfaceHarness.Descendants(h.Root).OfType<FrameworkElement>().Where(e => e.IsVisible).ToList();
        var heading = all.OfType<W.TextBlock>().First(t => Loc.GetKey(t) == "L.S.Sec.alerts.sounds.main");
        var label = all.OfType<W.TextBlock>().First(t => Loc.GetKey(t) == "L.S.alerts.sounds.enabled");
        Assert.True(Left(label, h.Root) - Left(heading, h.Root) >= 189, "the rows stand right of the section's 190 px column");
        var column = Ancestors(heading).OfType<W.StackPanel>().First();
        Assert.Contains(SurfaceHarness.Descendants(column).OfType<W.TextBlock>(), t => t.Text == "1");
        var rule = Ancestors(heading).OfType<W.Border>().First(b => b.BorderThickness == new Thickness(0, 0, 0, 1));
        Assert.Equal((Color)d["Fx.Border"], ((SolidColorBrush)rule.BorderBrush).Color);
        var box = all.OfType<W.CheckBox>().First(c => c.Style == h.Shell.FindResource("Fx.ToggleSwitch"));
        var inset = (FrameworkElement)box.Template.FindName("Inset", box);
        Assert.Equal(box.IsChecked == true, inset.IsVisible);
        var input = all.OfType<W.TextBox>().First();
        Assert.Equal(new Thickness(0, 0, 0, 1), input.BorderThickness);
        var template = (W.ControlTemplate)((Style)UiStyles.Kit["Kit.TextBox.Underline"]).Setters.OfType<Setter>().First(s => s.Property == W.Control.TemplateProperty).Value;
        Assert.Contains(template.Triggers.OfType<Trigger>(), t => t.Property == UIElement.IsKeyboardFocusedProperty
                                                                  && t.Setters.OfType<Setter>().Any(s => s.Value is Thickness { Bottom: 3 }));
    });

    /// <summary>Ink: a 44 px headline over a 2 px black rule, "Help" a word; the open page's red square; "+" and "−" on the
    /// groups; the active word bold and underlined; ● for critical, ○ for warning.</summary>
    [Fact]
    public void Ink_AHeadline_ARedSquare_PlusAndMinus_WordTabs_DotSeverity() => Sta.Run(() =>
    {
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), style: UiStyles.Ink);
        h.Open("alerts.events");
        var d = UiStyles.Ink.Dictionary;
        var all = SurfaceHarness.Descendants(h.Root).OfType<FrameworkElement>().Where(e => e.IsVisible).ToList();
        var title = all.OfType<W.TextBlock>().First(t => t.FontSize == (double)d["Fx.Size.Title"]);
        var rule = Ancestors(title).OfType<W.Border>().First(b => b.BorderThickness == new Thickness(0, 0, 0, 2));
        Assert.Equal((Color)d["Fx.Border"], ((SolidColorBrush)rule.BorderBrush).Color);
        var help = all.OfType<ToggleButton>().First(b => Loc.GetNameKey(b) == "L.S.Shell.Help");
        Assert.Contains(SurfaceHarness.Descendants(help).OfType<W.TextBlock>(), t => Loc.GetKey(t) == "L.S.Shell.HelpShort" && t.TextDecorations is { Count: > 0 });
        var open = all.OfType<W.ContentPresenter>().First(p => p.DataContext is NavPageVM { IsSelected: true });
        var mark = SurfaceHarness.Descendants(open).OfType<System.Windows.Shapes.Rectangle>().First(r => r.Name == "Mark");
        Assert.True(mark.IsVisible);
        Assert.Equal((Color)d["Fx.NavMark"], ((SolidColorBrush)mark.Fill).Color);
        var signs = all.OfType<W.TextBlock>().Where(t => t.Name == "Sign").ToList();
        Assert.Contains(signs, t => t.Text == "−");
        Assert.Contains(signs, t => t.Text == "+");
        var picked = all.OfType<W.RadioButton>().Single(r => Equals(r.Style, d["Ink.Word"]) && r.IsChecked == true);
        Assert.True(((FrameworkElement)picked.Template.FindName("Under", picked)).IsVisible);
        Assert.Equal(FontWeights.Bold, picked.FontWeight);
        var dots = all.OfType<System.Windows.Shapes.Ellipse>().Where(e => e.Name == "Dot").ToList();
        Assert.Contains(dots, e => e.Fill != null);
        Assert.Contains(dots, e => e.Fill == null);
    });

    /// <summary>Terminal (spec §7.5): one size, 16; a grid of cells measured from the font; the on/off control "[x]" or
    /// "[ ]"; a section a box with its title in its line; the slider twenty cells; the labels in one column of cells.</summary>
    [Fact]
    public void Terminal_ACharacterGrid_TextControls_BlockSlider_BoxedSections() => Sta.Run(() =>
    {
        var d = UiStyles.Terminal.Dictionary;
        double cell = TerminalStyle.CellOf((System.Windows.Media.FontFamily)d["Fx.Font"]);
        Assert.InRange(cell, 6.0, 12.0);
        Assert.Equal(28 * cell, (double)d["Fx.Nav.Width"], 3);
        Assert.Equal(50 * cell, (double)d["Fx.Label.Width"], 3);
        Assert.Equal(4 * cell, (double)d["Look.BoxColumn"], 3);
        Assert.All(new[] { "Fx.Size.Title", "Fx.Size.Section", "Fx.Size.Body", "Fx.Size.Desc", "Fx.Size.Nav", "Fx.Size.Control" },
            k => Assert.Equal(TerminalStyle.TextSize, (double)d[k]));
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), style: UiStyles.Terminal);
        h.Open("alerts.sounds");
        var all = SurfaceHarness.Descendants(h.Root).OfType<FrameworkElement>().Where(e => e.IsVisible).ToList();
        var box = all.OfType<W.CheckBox>().First(c => c.Style == h.Shell.FindResource("Fx.ToggleSwitch"));
        Assert.Equal(box.IsChecked == true ? "[x]" : "[ ]", ((W.TextBlock)box.Template.FindName("Mark", box)).Text);
        var heading = all.OfType<W.TextBlock>().First(t => Loc.GetKey(t) == "L.S.Sec.alerts.sounds.main");
        Assert.Contains(Ancestors(heading).OfType<W.GroupBox>(), g => g.IsVisible);
        var slider = all.OfType<W.Slider>().First();
        Assert.Equal(20 * cell, slider.ActualWidth, 1);
        Assert.Contains(SurfaceHarness.Descendants(slider).OfType<System.Windows.Shapes.Rectangle>(), r => r.Name == "Hatch");
        var enabled = all.OfType<W.TextBlock>().First(t => Loc.GetKey(t) == "L.S.alerts.sounds.enabled");
        var volume = all.OfType<W.TextBlock>().First(t => Loc.GetKey(t) == "L.S.alerts.sounds.volume");
        Assert.True(Math.Abs(Left(enabled, h.Root) - Left(volume, h.Root)) < 2, "the labels stand in one column of cells");
        Assert.Equal(50 * cell, Left(slider, h.Root) - Left(volume, h.Root), 1.5);
    });

    /// <summary>Terminal: critical an inverted tag, warning plain.</summary>
    [Fact]
    public void Terminal_CriticalIsAnInvertedTag() => Sta.Run(() =>
    {
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), style: UiStyles.Terminal);
        h.Open("alerts.events");
        var d = UiStyles.Terminal.Dictionary;
        var tags = SurfaceHarness.Descendants(h.Root).OfType<W.Border>().Where(b => b.Name == "Tag" && b.IsVisible).ToList();
        Assert.Contains(tags, b => b.Background is SolidColorBrush { Color: var c } && c == (Color)d["Fx.Critical"]);
        Assert.Contains(tags, b => b.Background == null);
    });

    /// <summary>Terminal: a menu bar (the profile menu, the mode menu, the search), the navigation in a box titled Pages, the
    /// header on one line (the group dim, a slash), "&lt;Help&gt;", and the key bar's four hints.</summary>
    [Fact]
    public void Terminal_AMenuBar_APagesBox_TheHeaderOnOneLine_AKeyBar() => Sta.Run(() =>
    {
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), style: UiStyles.Terminal);
        h.Open("alerts.sounds");
        var d = UiStyles.Terminal.Dictionary;
        var all = SurfaceHarness.Descendants(h.Root).OfType<FrameworkElement>().Where(e => e.IsVisible).ToList();
        var bar = all.OfType<W.Border>().First(b => b.Name == "MenuBar");
        Assert.Equal((Color)d["Fx.Accent"], ((SolidColorBrush)bar.Background).Color);
        var buttons = SurfaceHarness.Descendants(bar).OfType<W.Button>().ToList();
        Assert.NotNull(h.Shell.Frame.ModeMenuCommand);
        Assert.Contains(buttons, b => b.Command == h.Shell.Frame.ProfileMenuCommand);
        Assert.Contains(buttons, b => b.Command == h.Shell.Frame.ModeMenuCommand);
        Assert.Contains(SurfaceHarness.Descendants(bar).OfType<SearchBox>(), s => s.IsVisible);
        var pages = all.OfType<W.GroupBox>().First(g => g.Header is W.TextBlock t && Loc.GetKey(t) == "L.S.Shell.Pages");
        Assert.Contains(SurfaceHarness.Descendants(pages).OfType<W.ContentPresenter>(), p => p.DataContext is NavPageVM { IsSelected: true });
        var keys = all.OfType<W.StackPanel>().First(p => p.Name == "KeyBar");
        Assert.Equal(new[] { "L.S.Shell.Keys.Next", "L.S.Shell.Keys.Space", "L.S.Shell.Keys.Switch", "L.S.Shell.Keys.Change", "L.S.Shell.Keys.Open" },
            SurfaceHarness.Descendants(keys).OfType<W.TextBlock>().Select(Loc.GetKey).Where(k => k != null).ToArray());
        var group = all.OfType<W.TextBlock>().First(t => Loc.GetKey(t) == "L.S.Nav.Alerts" && Ancestors(t).OfType<W.WrapPanel>().Any());
        Assert.Equal((Color)d["Fx.TextSecondary"], ((SolidColorBrush)group.Foreground).Color);
        Assert.Contains(all.OfType<W.TextBlock>(), t => t.Text == " / ");
        var help = all.OfType<ToggleButton>().First(b => Loc.GetNameKey(b) == "L.S.Shell.Help");
        Assert.Contains(SurfaceHarness.Descendants(help).OfType<W.TextBlock>(), t => Loc.GetKey(t) == "L.S.Shell.HelpShort");
    });

    /// <summary>Terminal's mode menu (owner decision S4-14: Simple / All settings as a menu, not a pill): the two entries, the
    /// one shown checked and only that one, whichever is picked and however often; a pick saves the mode as the pill does
    /// (ShellVM.IsSimple); the button's name for a screen reader says which is shown. The menu is built and its entries
    /// clicked; it is never opened (a pop-up is a window on the screen).</summary>
    [Fact]
    public void Terminal_TheModeMenu_IsExclusive_SavesLikeThePill_AndNamesTheModeShown() => Sta.Run(() =>
    {
        var english = ShellHarness.English();
        using var h = new ShellHarness(_t.Service, english, style: UiStyles.Terminal);
        h.Open("alerts.sounds");
        Assert.NotNull(h.Shell.Frame.ModeMenuCommand);
        var modeButton = SurfaceHarness.Descendants(h.Root).OfType<W.Button>().First(b => b.IsVisible && b.Command == h.Shell.Frame.ModeMenuCommand);
        string Name() => System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(modeButton)!.GetName();
        Assert.False(h.Shell.Vm.IsSimple);
        Assert.Equal(english["L.S.Shell.Show.All"], Name());

        var menu = h.Shell.BuildModeMenu(modeButton);
        var entries = menu.Items.OfType<W.MenuItem>().ToList();
        Assert.Equal(new[] { "L.S.Shell.Simple", "L.S.Nav.AllSettings" }, entries.Select(Loc.GetKey).ToArray());
        Assert.All(entries, e => Assert.True(e.IsCheckable));
        string Checked() => string.Join(",", entries.Select(e => e.IsChecked ? "x" : "-"));
        Assert.Equal("-,x", Checked());

        // A click, as a checkable item takes it: it flips itself, then its handler runs.
        void Click(W.MenuItem item)
        {
            item.IsChecked = !item.IsChecked;
            item.RaiseEvent(new RoutedEventArgs(W.MenuItem.ClickEvent));
        }
        Click(entries[0]);
        Assert.True(h.Shell.Vm.IsSimple);
        Assert.True(_t.Service.Settings.SimpleMode, "the pick is the saved setting");
        Assert.Equal("x,-", Checked());
        Click(entries[0]);   // the one already shown: it must stay checked, not toggle off
        Assert.True(h.Shell.Vm.IsSimple);
        Assert.Equal("x,-", Checked());
        h.Root.UpdateLayout();
        ShellHarness.Pump(60);
        Assert.Equal(english["L.S.Shell.Show.Simple"], Name());
        Assert.Equal("x,-", string.Join(",", h.Shell.BuildModeMenu(modeButton).Items.OfType<W.MenuItem>().Select(e => e.IsChecked ? "x" : "-")));

        Click(entries[1]);
        Assert.False(h.Shell.Vm.IsSimple);
        Assert.False(_t.Service.Settings.SimpleMode);
        Assert.Equal("-,x", Checked());
        h.Root.UpdateLayout();
        ShellHarness.Pump(60);
        Assert.Equal(english["L.S.Shell.Show.All"], Name());
    });

    /// <summary>Spec 20, item 18: the menu bar's two menus and the search work with the keyboard. Tab goes from the profile
    /// menu to the mode menu to the search; Enter and Space on a menu button run its command with the button as the place
    /// the menu opens under (the command is swapped for one that only records: nothing opens).</summary>
    [Fact]
    public void Terminal_TheMenuBar_IsReachedByTab_AndTheMenuButtonsAnswerEnterAndSpace() => Sta.Run(() =>
    {
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), style: UiStyles.Terminal);
        h.Open("alerts.sounds");
        var bar = SurfaceHarness.Descendants(h.Root).OfType<W.Border>().First(b => b.Name == "MenuBar");
        Assert.NotNull(h.Shell.Frame.ModeMenuCommand);
        var asked = new List<object?>();
        var profileCommand = h.Shell.Frame.ProfileMenuCommand;
        h.Shell.Frame.ProfileMenuCommand = new RelayCommand(p => asked.Add(p));
        h.Shell.Frame.ModeMenuCommand = new RelayCommand(p => asked.Add(p));
        h.Root.UpdateLayout();
        var buttons = SurfaceHarness.Descendants(bar).OfType<W.Button>().Where(b => b.IsVisible).ToList();
        Assert.Equal(2, buttons.Count);
        var search = SurfaceHarness.Descendants(bar).OfType<SearchBox>().Single();
        var field = SurfaceHarness.Descendants(search).OfType<W.TextBox>().First();

        System.Windows.Input.Keyboard.Focus(buttons[0]);
        Assert.True(buttons[0].IsKeyboardFocused);
        TestKeyboard.Press(System.Windows.Input.Key.Tab);
        Assert.True(buttons[1].IsKeyboardFocused, "Tab goes from the profile menu to the mode menu");
        TestKeyboard.Press(System.Windows.Input.Key.Tab);
        Assert.True(field.IsKeyboardFocused, "and on to the search");

        TestKeyboard.Raise(buttons[1], System.Windows.Input.Key.Enter);
        TestKeyboard.Raise(buttons[0], System.Windows.Input.Key.Space);
        Assert.Equal(new object?[] { buttons[1], buttons[0] }, asked);
        Assert.NotNull(profileCommand);
    });

    /// <summary>Terminal draws a group as "+ Name" / "- Name", Ink as "Name +" / "Name −"; the sign is decoration, so the
    /// button tells a screen reader whether the group is open (expanded / collapsed, from the group itself, live), with the
    /// group's name, and cannot be collapsed from there (a group closes when another opens: InvalidOperation, not "not
    /// enabled", Task 13 review). Ink's were plain buttons (Task 11 review).</summary>
    [Theory]
    [InlineData("terminal")]
    [InlineData("ink")]
    public void ANavGroup_TellsAScreenReaderWhetherItIsOpen(string id) => Sta.Run(() =>
    {
        var english = ShellHarness.English();
        using var h = new ShellHarness(_t.Service, english, style: UiStyles.Find(id));
        h.Open("alerts.sounds");
        string States()
        {
            var buttons = SurfaceHarness.Descendants(h.Root).OfType<NavGroupButton>().Where(b => b.IsVisible).ToList();
            Assert.True(buttons.Count >= 4, $"{buttons.Count} group buttons");
            return string.Join(",", buttons.Select(b =>
            {
                var peer = System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(b)!;
                var pattern = (System.Windows.Automation.Provider.IExpandCollapseProvider)peer.GetPattern(System.Windows.Automation.Peers.PatternInterface.ExpandCollapse)!;
                var group = (NavGroupVM)b.DataContext;
                Assert.Equal(english[group.TitleKey], peer.GetName());
                Assert.Equal(group.IsExpanded ? System.Windows.Automation.ExpandCollapseState.Expanded : System.Windows.Automation.ExpandCollapseState.Collapsed, pattern.ExpandCollapseState);
                Assert.Throws<InvalidOperationException>(() => pattern.Collapse());
                return group.IsExpanded ? "+" : "-";
            }));
        }
        var first = States();
        Assert.Contains("+", first);
        Assert.Contains("-", first);
        h.Open("clients.groups");
        var second = States();
        Assert.NotEqual(first, second);
        var signs = SurfaceHarness.Descendants(h.Root).OfType<W.TextBlock>().Where(t => t.Name == "Sign" && t.IsVisible).ToList();
        Assert.NotEmpty(signs);
        foreach (var sign in signs)
        {
            Assert.IsType<DecorativeText>(sign);
            Assert.False(System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(sign)!.IsControlElement());
        }
    });

    /// <summary>The profile button says what it is to a screen reader: its name, or the label it is labelled by, holds the
    /// word "Profile" (High contrast and Terminal named it by the profile's name alone: "Default, button").</summary>
    [Theory]
    [MemberData(nameof(Looks))]
    public void TheProfileButton_IsHeardAsTheProfile(string id) => Sta.Run(() =>
    {
        var english = ShellHarness.English();
        using var h = new ShellHarness(_t.Service, english, style: UiStyles.Find(id));
        h.Open("alerts.sounds");
        var button = SurfaceHarness.Descendants(h.Root).OfType<W.Button>()
            .Single(b => b.IsVisible && b.Command != null && ReferenceEquals(b.Command, h.Shell.Frame.ProfileMenuCommand));
        var peer = System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(button)!;
        var label = System.Windows.Automation.AutomationProperties.GetLabeledBy(button) as W.TextBlock;
        string heard = peer.GetName() + " | " + label?.Text;
        Assert.Contains(h.Shell.Vm.ProfileName, peer.GetName());
        Assert.True(heard.Contains(english["L.S.Shell.Profile"], StringComparison.OrdinalIgnoreCase), $"{id}: heard \"{heard}\"");
    });

    private static byte[] PixelsOf(FrameworkElement e)
    {
        var bitmap = Snapshot.Render(e);
        var bytes = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
        bitmap.CopyPixels(bytes, bitmap.PixelWidth * 4, 0);
        return bytes;
    }

    /// <summary>One of each of Terminal's text shapes in a window of its own look, off-screen, and the controls.</summary>
    private static (W.Border Root, W.Control[] Controls) TerminalShapes(Window window) => ControlsOf(window, UiStyles.Terminal);

    /// <summary>One of each control a page draws, in a window of <paramref name="style"/>, off-screen, and the controls: check
    /// box, radio button, button, toggle button, key cap, text box, dropdown, slider (and, with <paramref name="keyed"/>, an
    /// icon button and the help button).</summary>
    private static (W.Border Root, W.Control[] Controls) ControlsOf(Window window, UiStyle style, bool keyed = false)
    {
        var keyCap = new W.Button { Content = new W.TextBlock { Text = "Ctrl + D" } };   // as EditorCard.HotkeyButton makes it
        keyCap.SetResourceReference(FrameworkElement.StyleProperty, "Fx.KeyCap");
        var controls = new W.Control[]
        {
            new W.CheckBox { Content = "Enabled", IsChecked = true },
            new W.RadioButton { Content = "Loud", IsChecked = true },
            new W.Button { Content = "Browse" },
            new ToggleButton { Content = "Help", IsChecked = true },
            keyCap,
            new W.TextBox { Text = "value", Width = 120, HorizontalAlignment = System.Windows.HorizontalAlignment.Left },
            new W.ComboBox { ItemsSource = new[] { "Siren", "Bell" }, SelectedIndex = 0, Width = 120, HorizontalAlignment = System.Windows.HorizontalAlignment.Left },
            new W.Slider { Minimum = 0, Maximum = 10, Value = 4, Width = 160, HorizontalAlignment = System.Windows.HorizontalAlignment.Left },
        };
        if (keyed)
        {
            var icon = new W.Button { Content = new W.TextBlock { Text = "", FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets") } };
            icon.SetResourceReference(FrameworkElement.StyleProperty, "Fx.IconButton");
            var help = new ToggleButton { Content = new W.TextBlock { Text = "Help" } };
            help.SetResourceReference(FrameworkElement.StyleProperty, "Look.Help");
            controls = controls.Concat(new W.Control[] { icon, help }).ToArray();
        }
        var panel = new W.StackPanel { Margin = new Thickness(8) };
        foreach (var c in controls) { c.Margin = new Thickness(0, 0, 0, 6); c.HorizontalAlignment = System.Windows.HorizontalAlignment.Left; panel.Children.Add(c); }
        var root = new W.Border { Background = new SolidColorBrush((Color)style.Dictionary["Fx.Bg"]), Child = panel };
        window.Width = 300;
        window.Height = 520;
        window.Content = root;
        return (root, controls);
    }

    /// <summary>In every look, every kind of control a page draws is drawn differently switched off than switched on
    /// (Task 12 review: Terminal's toggle button and key cap had no such state, a switched-off key cap was drawn live; the
    /// test was Terminal's only).</summary>
    public static IEnumerable<object[]> EveryLook => UiStyles.All.Select(s => new object[] { s.Id });

    /// <summary>A look's control ("look|Type", "|icon" for an icon button) whose switched-off state is not this test's to
    /// change, with the reason.</summary>
    public static readonly Dictionary<string, string> SwitchedOffGaps = new(StringComparer.Ordinal)
    {
        ["windows11|Slider"] = "Fluent's own slider (S1 pins Windows 11 to Fluent): off-screen its switched-off greys differ by less than the test's 30",
        ["windows11|Button|icon"] = "Fluent's own icon button (S1 pins Windows 11 to Fluent): off-screen its switched-off glyph differs by less than the test's 30",
        ["windows11|Button|key"] = "Fluent's own button as a key cap with its text in a TextBlock (S1 pins Windows 11 to Fluent): 0 px off-screen; owner's check on a real PC",
    };

    [Theory]
    [MemberData(nameof(EveryLook))]
    public void ASwitchedOffControl_IsDrawnDifferentlyFromASwitchedOnOne_InEveryLook(string id) => Sta.Run(() =>
    {
        var style = UiStyles.Find(id);
        using var look = TestStyles.Use(style);
        var window = TestStyles.Window(style);
        var (root, controls) = ControlsOf(window, style, keyed: true);
        window.Show();
        try
        {
            root.UpdateLayout();
            var problems = new List<string>();
            foreach (var c in controls)
            {
                var on = PixelsOf(root);
                c.IsEnabled = false;
                root.UpdateLayout();
                var off = PixelsOf(root);
                c.IsEnabled = true;
                root.UpdateLayout();
                var r = c.TransformToAncestor(root).TransformBounds(new Rect(c.RenderSize));
                int width = (int)Math.Ceiling(root.ActualWidth), changed = 0;
                for (int y = (int)r.Top; y < (int)Math.Ceiling(r.Bottom); y++)
                    for (int x = (int)r.Left; x < (int)Math.Ceiling(r.Right); x++)
                    {
                        int i = (y * width + x) * 4;
                        if (Math.Abs(on[i] - off[i]) + Math.Abs(on[i + 1] - off[i + 1]) + Math.Abs(on[i + 2] - off[i + 2]) >= 30) changed++;
                    }
                string gap = $"{id}|{c.GetType().Name}" + (c is W.Button { Content: W.TextBlock { Text: "" } } ? "|icon" : c is W.Button { Content: W.TextBlock { Text: "Ctrl + D" } } ? "|key" : "");
                if (changed < 8 && !SwitchedOffGaps.ContainsKey(gap)) problems.Add($"{c.GetType().Name} ({Describe(c)}) changes {changed} px when switched off");
            }
            Assert.True(problems.Count == 0, id + ": " + string.Join("; ", problems));
        }
        finally { window.Close(); }
    });

    /// <summary>The glyphs of Terminal's text shapes ("[x]", "( )", "&lt;", "&gt;", "[", "]", "▼") are decoration: a screen
    /// reader gets the control, with its own name and state, not the characters.</summary>
    [Fact]
    public void Terminal_TheGlyphsOfTheTextShapes_AreDecoration_AndTheControlKeepsItsName() => Sta.Run(() =>
    {
        using var look = TestStyles.Use(UiStyles.Terminal);
        var window = TestStyles.Window(UiStyles.Terminal);
        var (root, controls) = TerminalShapes(window);
        window.Show();
        try
        {
            root.UpdateLayout();
            var glyphs = new System.Text.RegularExpressions.Regex(@"^[\[\]()<>•x\- ▼]+$");
            var found = SurfaceHarness.Descendants(root).OfType<W.TextBlock>()
                .Where(t => t.Text is { Length: > 0 } && glyphs.IsMatch(t.Text) && SurfaceHarness.Descendants(root).OfType<W.Control>().Any(c => controls.Contains(c) && Ancestors(t).Contains(c)))
                .ToList();
            Assert.True(found.Count >= 12, $"only {found.Count} glyph elements found");
            var problems = found.Where(t => t is not DecorativeText || System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(t)!.IsControlElement())
                .Select(t => $"'{t.Text}' in {Ancestors(t).OfType<W.Control>().First().GetType().Name}").ToList();
            Assert.True(problems.Count == 0, "drawn as text a screen reader reads: " + string.Join("; ", problems));
            var check = System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(controls[0])!;
            Assert.Equal("Enabled", check.GetName());
            Assert.Equal("Loud", System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(controls[1])!.GetName());
        }
        finally { window.Close(); }
    });

    /// <summary>A list's item in Terminal (the search results): the kit's item marked the keyboard's focus with a border of the
    /// controls' line, which is 0 here, so nothing showed. Now a line in the focus colour all round it; the picked item
    /// carries "&gt; ".</summary>
    [Fact]
    public void Terminal_AListItem_ShowsTheKeyboardsFocus_AndThePickedOneIsMarked() => Sta.Run(() =>
    {
        using var look = TestStyles.Use(UiStyles.Terminal);
        var list = new W.ListBox { ItemsSource = new[] { "Sounds", "Events", "Look" }, Width = 240, HorizontalAlignment = System.Windows.HorizontalAlignment.Left, Margin = new Thickness(8) };
        var window = TestStyles.Window(UiStyles.Terminal);
        var root = new W.Border { Background = new SolidColorBrush((Color)UiStyles.Terminal.Dictionary["Fx.Bg"]), Child = list };
        window.Content = root;
        window.Show();
        try
        {
            root.UpdateLayout();
            list.SelectedIndex = 0;
            root.UpdateLayout();
            var picked = (W.ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0);
            Assert.Equal("> ", ((W.TextBlock)picked.Template.FindName("Mark", picked)).Text);
            var other = (W.ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(1);
            Assert.Equal("  ", ((W.TextBlock)other.Template.FindName("Mark", other)).Text);
            var mark = LookUsabilityTests.FocusMark(root, other);
            Assert.True(mark != null, "the item takes no keyboard focus");
            Assert.True(mark.Value.Changed >= mark.Value.Needed, $"the focused item shows {mark.Value.Changed} changed pixels, a mark needs {mark.Value.Needed}");
        }
        finally { window.Close(); }
    });

    /// <summary>The S3 carry: Dusk's severity a pill (critical on its badge's tint), Neon's a dot in the status colour,
    /// Carbon's the word in its slanted title face, in capitals.</summary>
    [Theory]
    [InlineData("dusk")]
    [InlineData("neon")]
    [InlineData("carbon")]
    public void TheS3Looks_DrawASeverityAsTheirMockUps(string id) => Sta.Run(() =>
    {
        var style = UiStyles.Find(id);
        var d = style.Dictionary;
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), style: style);
        h.Open("alerts.events");
        var english = ShellHarness.English();
        var all = SurfaceHarness.Descendants(h.Root).OfType<FrameworkElement>().Where(e => e.IsVisible).ToList();
        var critical = all.OfType<W.TextBlock>().First(t => t.Name == "Word" && Loc.GetKey(t) == "L.S.Sev.critical");
        switch (id)
        {
            case "dusk":
                var pill = Ancestors(critical).OfType<W.Border>().First(b => b.Name == "Pill");
                Assert.Equal((Color)d["Fx.OnAlertBadge"], ((SolidColorBrush)pill.Background).Color);
                Assert.Equal((CornerRadius)d["Fx.Radius.Check"], pill.CornerRadius);
                Assert.Equal((Color)d["Fx.Critical"], ((SolidColorBrush)critical.Foreground).Color);
                break;
            case "neon":
                var dot = SurfaceHarness.Descendants(Ancestors(critical).OfType<W.StackPanel>().First()).OfType<System.Windows.Shapes.Ellipse>().Single();
                Assert.Equal((Color)d["Fx.Critical"], ((SolidColorBrush)dot.Fill).Color);
                Assert.Equal((Color)d["Fx.Critical"], ((SolidColorBrush)critical.Foreground).Color);
                break;
            case "carbon":
                Assert.Equal(english["L.S.Sev.critical"].ToUpperInvariant(), critical.Text);
                Assert.Equal(FontStyles.Italic, critical.FontStyle);
                Assert.Equal(((System.Windows.Media.FontFamily)d["Fx.TitleFont"]).Source, critical.FontFamily.Source);
                break;
        }
    });

    /// <summary>The look's Look.Severity drawn for each severity in an off-screen window: the presenter of each, in order.</summary>
    private static List<W.ContentPresenter> DrawSeverities(Window window, params string[] severities)
    {
        var panel = new W.StackPanel();
        var presenters = severities.Select(s =>
        {
            var p = new W.ContentPresenter { Content = s, Margin = new Thickness(4) };
            p.SetResourceReference(W.ContentPresenter.ContentTemplateProperty, "Look.Severity");
            panel.Children.Add(p);
            return p;
        }).ToList();
        window.Content = panel;
        window.Show();
        panel.UpdateLayout();
        return presenters;
    }

    /// <summary>Task 16 review: Dusk's three pills, written out (spec §7.11): critical on the badge's tint, warning on its
    /// dark yellow #554720 (no token is that tint), info on the picked surface; each word in its status colour, readable on
    /// its tint at 4.5:1, and the word is the severity's.</summary>
    [Fact]
    public void Dusk_EachSeverityPill_IsItsTint_AndItsWordReadsOnIt() => Sta.Run(() =>
    {
        var style = UiStyles.Find("dusk");
        var d = style.Dictionary;
        using var look = TestStyles.Use(style);
        var window = TestStyles.Window(style);
        try
        {
            var expected = new (string Severity, Color Tint, string Word)[]
            {
                ("critical", (Color)d["Fx.OnAlertBadge"], "Fx.Critical"),
                ("warning", Color.FromArgb(0xFF, 0x55, 0x47, 0x20), "Fx.Warning"),
                ("info", (Color)d["Fx.AccentSoft"], "Fx.InfoColor"),
            };
            var presenters = DrawSeverities(window, expected.Select(e => e.Severity).ToArray());
            for (int i = 0; i < expected.Length; i++)
            {
                var (severity, tint, wordKey) = expected[i];
                var pill = SurfaceHarness.Descendants(presenters[i]).OfType<W.Border>().Single(b => b.Name == "Pill");
                var word = SurfaceHarness.Descendants(presenters[i]).OfType<W.TextBlock>().Single(t => t.Name == "Word");
                Assert.Equal(tint, ((SolidColorBrush)pill.Background).Color);
                var ink = ((SolidColorBrush)word.Foreground).Color;
                Assert.Equal((Color)d[wordKey], ink);
                Assert.Equal("L.S.Sev." + severity, Loc.GetKey(word));
                double ratio = LookUsabilityTests.Ratio(ink, tint);
                Assert.True(ratio >= 4.5, $"{severity}: the word on its pill is {ratio:F2}:1 (needs 4.5)");
            }
        }
        finally { window.Close(); }
    });

    /// <summary>Task 16 review: Carbon's severity word is bold, in its title face, in capitals; slanted, but upright in
    /// Chinese, Japanese and Korean (O28: Fx.Style.Title).</summary>
    [Theory]
    [InlineData("en")]
    [InlineData("ja")]
    public void Carbon_TheSeverityWord_IsBold_AndUprightInCjk(string lang) => Sta.Run(() =>
    {
        var style = UiStyles.Find("carbon");
        using var look = TestStyles.Use(style);
        UiStyles.UseLanguage(lang);
        var window = TestStyles.Window(style);
        try
        {
            var presenters = DrawSeverities(window, "critical", "warning", "info");
            foreach (var p in presenters)
            {
                var word = SurfaceHarness.Descendants(p).OfType<W.TextBlock>().Single(t => t.Name == "Word");
                Assert.Equal(FontWeights.Bold, word.FontWeight);
                Assert.Equal(lang == "ja" ? FontStyles.Normal : FontStyles.Italic, word.FontStyle);
                Assert.Equal(((System.Windows.Media.FontFamily)style.Dictionary["Fx.TitleFont"]).Source, word.FontFamily.Source);
            }
        }
        finally
        {
            window.Close();
            UiStyles.UseLanguage("en");
        }
    });

    /// <summary>Spec §2: the twelve looks, each once, Classic first; the gallery (and the wizard's, which is the same) has a
    /// card for each and builds every one.</summary>
    [Fact]
    public void TheTwelve_AreRegistered_AndTheGalleryHasACardForEach() => Sta.Run(() =>
    {
        var twelve = new[] { "classic", "windows11", "capsule", "compact", "terminal", "daylight", "contrast", "neon", "blueprint", "carbon", "dusk", "ink" };
        Assert.Equal(twelve.OrderBy(i => i, StringComparer.Ordinal), UiStyles.All.Select(s => s.Id).OrderBy(i => i, StringComparer.Ordinal));
        Assert.Same(UiStyles.Classic, UiStyles.All[0]);
        var gallery = new LookGallery(() => "classic", _ => { });
        var window = TestStyles.Window(UiStyles.Current);
        window.Content = gallery;
        window.Width = 1240;
        window.Height = 900;
        window.Show();
        try
        {
            ShellHarness.Pump(400);
            for (int i = 0; i < 60 && !UiStyles.All.All(gallery.IsBuilt); i++) ShellHarness.Pump(100);
            Assert.Equal(12, gallery.Cards.Count);
            Assert.All(UiStyles.All, s => Assert.True(gallery.IsBuilt(s), $"`{s.Id}` still shows its placeholder"));
        }
        finally { window.Close(); }
    });

    // (Each look's facts follow, in the order the looks land.)
}
