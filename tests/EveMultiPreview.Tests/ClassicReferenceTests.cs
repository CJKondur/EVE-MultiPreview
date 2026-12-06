using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using EveMultiPreview.SettingsUi;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using FontFamily = System.Windows.Media.FontFamily;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Size = System.Windows.Size;
using W = System.Windows.Controls;

namespace EveMultiPreview.Tests;

/// <summary>Spec §2, criterion 1, and §7.1: Classic draws the old window's controls. Each standard control the old
/// window had is drawn under the old window's own resources and in a window of Classic, and the two are the same to the
/// pixel (part 1 of the Classic pixel check; plan S2, Task 3).</summary>
public class ClassicReferenceTests
{
    private static readonly Color Page = Color.FromRgb(0x1A, 0x1A, 0x2E);

    /// <summary>The pixels of <paramref name="e"/> as its window drew it: the window's content is rendered whole (a child
    /// rendered alone is drawn at its offset, outside its own picture) and the child's box is cut out of it.</summary>
    public static byte[] Pixels(FrameworkElement root, FrameworkElement e, out int width, out int height)
    {
        var whole = Snapshot.Render(root);
        var box = e.TransformToAncestor(root).TransformBounds(new Rect(e.RenderSize));
        int x = (int)Math.Floor(box.X), y = (int)Math.Floor(box.Y);
        width = Math.Min((int)Math.Ceiling(box.Right) - x, whole.PixelWidth - x);
        height = Math.Min((int)Math.Ceiling(box.Bottom) - y, whole.PixelHeight - y);
        var bytes = new byte[width * height * 4];
        whole.CopyPixels(new Int32Rect(x, y, width, height), bytes, width * 4, 0);
        return bytes;
    }

    /// <summary>The controls, made the same way for both sides. <paramref name="iconButton"/> gives the small button its
    /// style: the old window's IconBtn, or Classic's Fx.IconButton.</summary>
    private static List<(string Name, FrameworkElement Control)> Controls(Action<W.Button> iconButton)
    {
        var combo = new W.ComboBox { Width = 160 };
        combo.Items.Add(new W.ComboBoxItem { Content = "Siren" });
        combo.SelectedIndex = 0;
        var button = new W.Button { Content = "x" };
        iconButton(button);
        return new List<(string, FrameworkElement)>
        {
            ("check on", new W.CheckBox { Content = "Play alert sounds", IsChecked = true }),
            ("check off", new W.CheckBox { Content = "Repeat a critical alert" }),
            ("radio on", new W.RadioButton { Content = "All settings", IsChecked = true, GroupName = "a" }),
            ("radio off", new W.RadioButton { Content = "Simple", GroupName = "b" }),
            ("slider", new W.Slider { Width = 180, Maximum = 100, Value = 70 }),
            ("text box", new W.TextBox { Text = "5", Width = 35 }),
            ("dropdown", combo),
            ("icon button", button),
        };
    }

    private static Window Host(IEnumerable<FrameworkElement> controls, Window window)
    {
        var panel = new W.StackPanel { Background = new SolidColorBrush(Page) };
        foreach (var c in controls) { c.HorizontalAlignment = HorizontalAlignment.Left; c.Margin = new Thickness(4); panel.Children.Add(c); }
        window.Content = panel;
        window.Left = -10000;
        window.Top = -10000;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.ShowActivated = false;
        window.ShowInTaskbar = false;
        window.SizeToContent = SizeToContent.WidthAndHeight;
        window.FontFamily = new FontFamily("Segoe UI");
        window.FontSize = 12;
        window.Show();
        panel.UpdateLayout();
        ShellHarness.Pump(400);   // a thumb and a check mark settle
        panel.UpdateLayout();
        return window;
    }

    [Fact]
    public void EachStandardControl_DrawsAsTheOldWindowDrewIt() => Sta.Run(() =>
    {
        var old = new Window();
        old.Resources.MergedDictionaries.Add(OldWindow.Resources());
        var oldControls = Controls(b => b.Style = (Style)old.FindResource("IconBtn"));
        // The old window gave a radio button no style: its label took the window's text colour, white there.
        foreach (var r in oldControls.Select(c => c.Control).OfType<W.RadioButton>()) r.Foreground = Brushes.White;
        Host(oldControls.Select(c => c.Control), old);

        using var look = TestStyles.Use(UiStyles.Classic);
        var classic = TestStyles.Window(UiStyles.Classic);
        var classicControls = Controls(b => b.SetResourceReference(FrameworkElement.StyleProperty, "Fx.IconButton"));
        Host(classicControls.Select(c => c.Control), classic);
        try
        {
            var problems = new List<string>();
            Snapshot.Save((FrameworkElement)old.Content, "classic-ref-old-window");     // for people to look at
            Snapshot.Save((FrameworkElement)classic.Content, "classic-ref-classic");
            foreach (var ((name, before), (_, now)) in oldControls.Zip(classicControls))
            {
                var a = Pixels((FrameworkElement)old.Content, before, out int aw, out int ah);
                var b = Pixels((FrameworkElement)classic.Content, now, out int bw, out int bh);
                if (aw != bw || ah != bh)
                    problems.Add($"{name}: {aw}x{ah} in the old window, {bw}x{bh} in Classic");
                else if (!a.AsSpan().SequenceEqual(b))
                    problems.Add($"{name}: {Enumerable.Range(0, a.Length / 4).Count(i => a[4 * i] != b[4 * i] || a[4 * i + 1] != b[4 * i + 1] || a[4 * i + 2] != b[4 * i + 2] || a[4 * i + 3] != b[4 * i + 3])} pixels differ");
            }
            // The pictures hold drawn pixels: a control that drew nothing would pass the comparison above.
            var check = Pixels((FrameworkElement)classic.Content, classicControls[0].Control, out _, out _);
            Assert.True(Enumerable.Range(0, check.Length / 4).Count(i => check[4 * i + 2] > 0xF0) > 20, "the check box drew no white box");
            Assert.True(problems.Count == 0, string.Join(" | ", problems));
        }
        finally { old.Close(); classic.Close(); }
    });

    /// <summary>Spec §7.1: a section is a group box, one 1 px line in the border colour with its title set into the top
    /// edge (the mock-up, not WPF's etched group box: owner decision S2-6).</summary>
    [Fact]
    public void TheGroupBox_IsOneLine_WithItsTitleInTheTopEdge() => Sta.Run(() =>
    {
        using var look = TestStyles.Use(UiStyles.Classic);
        var window = TestStyles.Window(UiStyles.Classic);
        var title = new W.TextBlock { Text = "Alert sounds" };
        var box = new W.GroupBox { Header = title, Content = new W.TextBlock { Text = "Play alert sounds" }, Width = 300 };
        Host(new[] { box }, window);
        try
        {
            var root = (FrameworkElement)window.Content;
            var bitmap = Snapshot.Render(root);
            Color At(double x, double y)
            {
                var px = new byte[4];
                bitmap.CopyPixels(new Int32Rect((int)Math.Round(x), (int)Math.Round(y), 1, 1), px, 4, 0);   // a box may end between pixels
                return Color.FromRgb(px[2], px[1], px[0]);
            }
            var at = box.TransformToAncestor(root).Transform(new System.Windows.Point(0, 0));
            var border = Color.FromRgb(0x3A, 0x3A, 0x50);
            var titleAt = title.TransformToAncestor(root).Transform(new System.Windows.Point(0, 0));
            double lineY = at.Y + 8;   // the line runs through the middle of the title's line
            Assert.Equal(border, At(at.X, at.Y + 40));                       // the left edge, below the title
            Assert.Equal(border, At(at.X + 150, at.Y + box.ActualHeight - 1));   // the bottom edge
            Assert.Equal(border, At(at.X + 280, lineY));                    // the top edge, past the title
            Assert.Equal(Page, At(titleAt.X - 2, lineY));                   // the title's gap in the line
            Assert.Equal(Page, At(at.X + 1, at.Y + 41));                    // nothing etched inside the line
            Assert.True(titleAt.X - at.X is >= 10 and <= 16, $"the title starts {titleAt.X - at.X} px in");
        }
        finally { window.Close(); }
    });

    /// <summary>Classic's on/off control of a setting is the old window's check box (spec §7.1), and a window of a look
    /// without Fluent writes its text in the look's colour (Fluent's window style did it for Windows 11).</summary>
    [Fact]
    public void TheSwitch_IsTheCheckBox_AndTheWindowsTextIsTheLooks() => Sta.Run(() =>
    {
        var fluent = TestStyles.Window(UiStyles.Windows11);
        Assert.Equal(DependencyProperty.UnsetValue, fluent.ReadLocalValue(W.Control.ForegroundProperty));   // Windows 11: as before
        Window window;
        using (TestStyles.Use(UiStyles.Classic))
        {
            window = TestStyles.Window(UiStyles.Classic);
            var toggle = (Style)window.FindResource("Fx.ToggleSwitch");
            Assert.Same(window.FindResource("Kit.Check.BoxTick"), toggle.BasedOn);
            Assert.Equal(Colors.White, ((SolidColorBrush)window.Foreground).Color);
            Assert.Equal(Colors.White, ((SolidColorBrush)fluent.Foreground).Color);   // switched live too
        }
        Assert.Equal(DependencyProperty.UnsetValue, window.ReadLocalValue(W.Control.ForegroundProperty));   // back to Fluent's
        Assert.Equal(DependencyProperty.UnsetValue, fluent.ReadLocalValue(W.Control.ForegroundProperty));
        window.Close();
        fluent.Close();
    });

    private static Color PixelOf(FrameworkElement root, FrameworkElement e, double x, double y)
    {
        var bitmap = Snapshot.Render(root);
        var at = e.TransformToAncestor(root).Transform(new System.Windows.Point(x, y));
        var px = new byte[4];
        bitmap.CopyPixels(new Int32Rect((int)Math.Round(at.X), (int)Math.Round(at.Y), 1, 1), px, 4, 0);
        return Color.FromRgb(px[2], px[1], px[0]);
    }

    /// <summary>A menu or a tool tip has no parent (WPF refuses one): it is drawn on its own, with the window's
    /// dictionaries and the style a window of the look finds for it, laid out and never opened.</summary>
    private static T Alone<T>(T element, Window window) where T : FrameworkElement
    {
        foreach (var d in window.Resources.MergedDictionaries) element.Resources.MergedDictionaries.Add(d);
        element.Style = (Style)window.FindResource(typeof(T));
        element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        element.Arrange(new Rect(element.DesiredSize));
        element.UpdateLayout();
        return element;
    }

    /// <summary>Spec §20, item 2: a menu and a tool tip are in the look, not in WPF's grey. Drawn without opening
    /// anything.</summary>
    [Fact]
    public void AMenuAndAToolTip_AreInTheLook() => Sta.Run(() =>
    {
        using var look = TestStyles.Use(UiStyles.Classic);
        var window = TestStyles.Window(UiStyles.Classic);
        try
        {
            var d = UiStyles.Classic.Dictionary;
            Assert.Same(window.FindResource("Kit.Menu.Box"), ((Style)window.FindResource(typeof(W.ContextMenu))).BasedOn);
            Assert.Same(window.FindResource("Kit.ToolTip.Box"), ((Style)window.FindResource(typeof(W.ToolTip))).BasedOn);
            var menu = new W.ContextMenu();
            var checkedItem = new W.MenuItem { Header = "Default", IsCheckable = true, IsChecked = true };
            menu.Items.Add(checkedItem);
            menu.Items.Add(new W.Separator());
            menu.Items.Add(new W.MenuItem { Header = "Back up now" });
            Alone(menu, window);
            var flyout = (Color)d["Fx.Flyout"];
            Assert.Equal(flyout, PixelOf(menu, menu, menu.ActualWidth - 4, menu.ActualHeight / 2));
            Assert.Equal((double)d["Fx.Menu.RowHeight"], checkedItem.ActualHeight);
            var separator = (W.Separator)menu.Items[1];
            Assert.Equal((Color)d["Fx.Divider"], PixelOf(menu, separator, separator.ActualWidth / 2, separator.ActualHeight / 2));
            var tick = SurfaceHarness.Descendants(checkedItem).OfType<W.TextBlock>().First(t => t.Text == "\uE73E");
            Assert.Equal(Visibility.Visible, tick.Visibility);
            var tip = Alone(new W.ToolTip { Content = "Help" }, window);
            Assert.Equal(flyout, PixelOf(tip, tip, tip.ActualWidth - 3, tip.ActualHeight / 2));
        }
        finally { window.Close(); }
    });

    /// <summary>Spec §7.1: the scroll bar takes its own column (it does not float over the page), WPF's own bar as the old
    /// window had it: the bar is drawn beside the content, the wheel moves the page, the thumb's track has a size, and the
    /// kit's three scroll styles replace no template (a later look that does must change this test and say so).</summary>
    [Fact]
    public void TheScrollBar_TakesItsOwnColumn() => Sta.Run(() =>
    {
        using var look = TestStyles.Use(UiStyles.Classic);
        var window = TestStyles.Window(UiStyles.Classic);
        var viewer = new W.ScrollViewer { Width = 200, Height = 100, VerticalScrollBarVisibility = W.ScrollBarVisibility.Auto, Content = new W.Border { Height = 400 } };
        Host(new[] { viewer }, window);
        try
        {
            Assert.Equal(Visibility.Visible, viewer.ComputedVerticalScrollBarVisibility);
            var bar = SurfaceHarness.Descendants(viewer).OfType<W.Primitives.ScrollBar>().First(b => b.Orientation == W.Orientation.Vertical);
            Assert.True(bar.ActualWidth > 0, "the bar drew nothing");
            Assert.True(bar.TransformToAncestor(viewer).Transform(new System.Windows.Point(0, 0)).X >= viewer.ViewportWidth - 0.5,
                $"the bar starts at {bar.TransformToAncestor(viewer).Transform(new System.Windows.Point(0, 0)).X}, over the content (width {viewer.ViewportWidth})");
            Assert.True(viewer.ViewportWidth <= 200 - bar.ActualWidth + 0.5, "the content runs under the bar");

            Assert.Equal(0, viewer.VerticalOffset);
            viewer.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount, -120)
            { RoutedEvent = UIElement.MouseWheelEvent });
            viewer.UpdateLayout();
            ShellHarness.Pump(100);
            Assert.True(viewer.VerticalOffset > 0, "the mouse wheel did not move the page");

            bar.ApplyTemplate();
            var track = bar.Template.FindName("PART_Track", bar) as W.Primitives.Track;
            Assert.NotNull(track);
            Assert.True(track!.ActualWidth > 0 && track.ActualHeight > 0, $"the thumb's track has no size ({track.ActualWidth} x {track.ActualHeight})");

            foreach (var type in new[] { typeof(W.Primitives.ScrollBar), typeof(W.ScrollViewer), typeof(W.Primitives.RepeatButton) })
            {
                var style = (Style)window.Resources[type];
                Assert.NotNull(style);
                for (var s = style; s != null; s = s.BasedOn)
                    Assert.DoesNotContain(s.Setters.OfType<Setter>(), x => x.Property == W.Control.TemplateProperty);
            }
        }
        finally { window.Close(); }
    });

    /// <summary>A segmented choice (a list box) and the alert history's list draw in the look's colours.</summary>
    [Fact]
    public void AListAndATable_AreInTheLook() => Sta.Run(() =>
    {
        using var look = TestStyles.Use(UiStyles.Classic);
        var window = TestStyles.Window(UiStyles.Classic);
        var list = new W.ListBox { ItemsPanel = new W.ItemsPanelTemplate(new FrameworkElementFactory(typeof(W.StackPanel))) };
        list.Items.Add("Off");
        list.Items.Add("On");
        list.SelectedIndex = 1;
        var grid = new W.GridView();
        grid.Columns.Add(new W.GridViewColumn { Header = "Character", Width = 120 });
        var table = new W.ListView { View = grid, Height = 80, Width = 200 };
        table.Items.Add("Fixture Alpha");
        Host(new FrameworkElement[] { list, table }, window);
        try
        {
            var root = (FrameworkElement)window.Content;
            var d = UiStyles.Classic.Dictionary;
            var selected = (W.ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(1);
            Assert.Equal((Color)d["Fx.AccentSoft"], PixelOf(root, selected, 2, selected.ActualHeight / 2));
            Assert.Equal((Color)d["Fx.Control"], PixelOf(root, list, 1, list.ActualHeight / 2));   // inside its edge, outside its items
            var header = SurfaceHarness.Descendants(table).OfType<W.GridViewColumnHeader>().First(h => Equals(h.Content, "Character"));
            Assert.Equal((Color)d["Fx.Header"], PixelOf(root, header, 3, header.ActualHeight / 2));
        }
        finally { window.Close(); }
    });
}
