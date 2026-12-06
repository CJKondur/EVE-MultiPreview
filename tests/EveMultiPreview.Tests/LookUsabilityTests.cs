using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using EveMultiPreview.SettingsUi;
using Color = System.Windows.Media.Color;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;
using Visual = System.Windows.Media.Visual;
using W = System.Windows.Controls;

namespace EveMultiPreview.Tests;

/// <summary>UI styles plan S4, fix round C: what a player must be able to see in EVERY registered look (a look added later
/// is held to it the day it registers): the item a dropdown or a menu points at stands out from the list and its text
/// reads; the keyboard's focus shows on every control, the open page's navigation entry included; a button under the
/// pointer looks different; the section numbers count only the sections shown; and Simple / All settings stays as the
/// player left it through new windows and changes of look.</summary>
public class LookUsabilityTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();

    public static IEnumerable<object[]> Looks => UiStyles.All.Select(s => new object[] { s.Id });

    /// <summary>The pages of High contrast's focus test (fix round B), in every look.</summary>
    public static readonly string[] FocusPages = { "alerts.sounds", "alerts.events", "app.look", "clients.groups", "clients.hotkeys", "alerts.look" };

    public static IEnumerable<object[]> LooksAndPages => from s in UiStyles.All from p in FocusPages select new object[] { s.Id, p };

    /// <summary>A kind of control of a look ("look|Type") that shows no measurable focus mark here, with the reason it is
    /// accepted for now. Anything not listed must show one.</summary>
    public static readonly Dictionary<string, string> FocusGaps = new(StringComparer.Ordinal)
    {
        // Windows 11 is Fluent's own TextBox (S1 pins Windows 11 to Fluent's pixels): off-screen in an inactive window only
        // its caret changes (0 to 31 px measured on the search box, the two log folders and the border width). Whether
        // Fluent's accent underline shows on screen is for the owner's check, not changed here.
        ["windows11|TextBox"] = "Fluent's own text box: its focus underline does not draw in the off-screen test window",
    };

    /// <summary>A look whose button hover is not this test's to change, with the reason.</summary>
    public static readonly Dictionary<string, string> HoverGaps = new(StringComparer.Ordinal)
    {
        ["windows11"] = "Fluent's own button and its own hover (a fill one step lighter, as Windows 11's); S1 pins Windows 11 to Fluent",
    };

    // ── Colours ──

    private static double Luminance(Color c)
    {
        static double Lin(byte v) { double s = v / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
        return 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);
    }

    /// <summary>WCAG's contrast ratio of two colours (1 to 21).</summary>
    public static double Ratio(Color a, Color b)
    {
        double x = Luminance(a), y = Luminance(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    private static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    private static byte[] Pixels(System.Windows.Media.Imaging.BitmapSource b)
    {
        var px = new byte[b.PixelWidth * b.PixelHeight * 4];
        b.CopyPixels(px, b.PixelWidth * 4, 0);
        return px;
    }

    private static Color At(byte[] px, int width, int x, int y)
    {
        int i = (y * width + x) * 4;
        return Color.FromRgb(px[i + 2], px[i + 1], px[i]);
    }

    /// <summary>The colour that covers most of a rectangle (its fill) and the colour in it farthest from that one (its
    /// text, a glyph's core pixels).</summary>
    private static (Color Fill, Color Ink) FillAndInk(Func<int, int, Color> at, int left, int top, int right, int bottom)
    {
        var counts = new Dictionary<Color, int>();
        for (int y = top; y < bottom; y++)
            for (int x = left; x < right; x++) { var c = at(x, y); counts[c] = counts.GetValueOrDefault(c) + 1; }
        var fill = counts.MaxBy(kv => kv.Value).Key;
        var ink = counts.Keys.MaxBy(c => Ratio(c, fill));
        return (fill, ink);
    }

    private static Rect Bounds(FrameworkElement e, Visual root) => e.TransformToAncestor(root).TransformBounds(new Rect(e.RenderSize));

    // ── (a) The pointed item of a dropdown and of a menu ──

    private sealed class PointedItem : W.ComboBoxItem { public void Point() => IsHighlighted = true; }
    private sealed class PointedMenuItem : W.MenuItem { public void Point() => IsHighlighted = true; }

    /// <summary>Arrowing through a dropdown's list or a menu moves the "pointed" item: in every look its fill must differ
    /// from the list's own colour (Fx.Flyout) and its text must read on that fill at 4.5:1 (an item drawn in the flyout's
    /// own colour is invisible: Blueprint's AccentSoft was its Flyout, High contrast's black was black). Both items are
    /// drawn with the look's own styles on the flyout's colour, pointed, in an off-screen window, and pictured.</summary>
    [Theory]
    [MemberData(nameof(Looks))]
    public void APointedDropdownOrMenuItem_StandsOutFromTheList_AndItsTextReads(string id) => Sta.Run(() =>
    {
        var style = UiStyles.Find(id);
        using var look = TestStyles.Use(style);
        var flyout = (Color)style.Dictionary["Fx.Flyout"];
        var item = new PointedItem { Content = "Siren", Width = 220 };
        var menu = new PointedMenuItem { Header = "Copy", Width = 220, Margin = new Thickness(0, 12, 0, 0) };
        var panel = new W.StackPanel();
        panel.Children.Add(item);
        panel.Children.Add(menu);
        var window = TestStyles.Window(style);
        window.Width = 300;
        window.Height = 200;
        window.Content = new W.Border { Background = new SolidColorBrush(flyout), Padding = new Thickness(12), Child = panel };
        window.Show();
        try
        {
            if (window.TryFindResource(typeof(W.ComboBoxItem)) is Style itemStyle) item.Style = itemStyle;
            if (window.TryFindResource(typeof(W.MenuItem)) is Style menuStyle) menu.Style = menuStyle;
            item.Point();
            menu.Point();
            var root = (FrameworkElement)window.Content;
            root.UpdateLayout();
            Snapshot.Save(root, $"pointed-{id}");
            var bitmap = Snapshot.Render(root);
            var px = Pixels(bitmap);
            var problems = new List<string>();
            foreach (var (what, e) in new (string, FrameworkElement)[] { ("dropdown item", item), ("menu item", menu) })
            {
                var r = Bounds(e, root);
                var (fill, ink) = FillAndInk((x, y) => At(px, bitmap.PixelWidth, x, y), (int)r.Left + 2, (int)r.Top + 2, (int)r.Right - 2, (int)r.Bottom - 2);
                if (Ratio(fill, flyout) < 1.1) problems.Add($"the pointed {what} is {Hex(fill)} on the list's {Hex(flyout)} ({Ratio(fill, flyout):F2}:1, needs 1.1)");
                if (Ratio(fill, ink) < 4.5) problems.Add($"the pointed {what}'s text {Hex(ink)} on {Hex(fill)} is {Ratio(fill, ink):F2}:1 (needs 4.5)");
                // A look that inverts its menus (Fx.Menu.Check = Invert: High contrast, Blueprint, Ink, Terminal; spec §7.5,
                // §7.7, §7.9, §7.12) inverts the pointed item: filled in its text colour (final wave I-2: Ink's was a grey
                // 1.14:1 on its white list, which the 1.1 gate let through).
                var text = (Color)style.Dictionary["Fx.Text"];
                if ((MenuCheck)style.Dictionary["Fx.Menu.Check"] == MenuCheck.Invert && fill != text)
                    problems.Add($"the pointed {what} is {Hex(fill)}, not inverted (the text colour {Hex(text)})");
            }
            Assert.True(problems.Count == 0, $"{id}: " + string.Join("; ", problems));
        }
        finally { window.Close(); }
    });

    /// <summary>The menus drawn in code (the tray's, FluentMenu) in every look: the pointed row's fill differs from the
    /// rows around it and its text reads on it at 4.5:1. The menu is drawn to a bitmap, never shown.</summary>
    [Theory]
    [MemberData(nameof(Looks))]
    public void TheTrayMenusPointedItem_StandsOut_AndItsTextReads(string id) => Sta.Run(() =>
    {
        var before = UiPalette.Current;
        try
        {
            UiPalette.Use(UiPalette.From(UiStyles.Find(id).Dictionary));
            using var menu = new System.Windows.Forms.ContextMenuStrip();
            Views.FluentMenu.Style(menu, showIcons: false);
            var pointed = new System.Windows.Forms.ToolStripMenuItem("Settings");
            var other = new System.Windows.Forms.ToolStripMenuItem("Pause hotkeys");
            menu.Items.AddRange(new System.Windows.Forms.ToolStripItem[] { pointed, other });
            menu.PerformLayout();
            pointed.Select();
            Assert.True(pointed.Selected, "the item is pointed at");
            using var bmp = MenuSnapshot.Render(menu, $"tray-pointed-{id}");
            Color At(int x, int y) { var p = bmp.GetPixel(x, y); return Color.FromRgb(p.R, p.G, p.B); }
            int inset = menu.LogicalToDeviceUnits(8);
            (Color Fill, Color Ink) Row(System.Drawing.Rectangle b) => FillAndInk(At, b.Left + inset, b.Top + 3, b.Right - inset, b.Bottom - 3);
            var (fill, ink) = Row(pointed.Bounds);
            var (rest, _) = Row(other.Bounds);
            var problems = new List<string>();
            if (Ratio(fill, rest) < 1.1) problems.Add($"the pointed row is {Hex(fill)} beside rows of {Hex(rest)} ({Ratio(fill, rest):F2}:1, needs 1.1)");
            if (Ratio(fill, ink) < 4.5) problems.Add($"its text {Hex(ink)} on {Hex(fill)} is {Ratio(fill, ink):F2}:1 (needs 4.5)");
            Assert.True(problems.Count == 0, $"{id}: " + string.Join("; ", problems));
        }
        finally { UiPalette.Use(before); }
    });

    /// <summary>How many pixels of two equally sized rows differ visibly (1.1:1 or more in lightness, the pointed fill's own
    /// gate, or 60 or more over the three channels), each row read from its own top-left corner.</summary>
    private static int Differ(Func<int, int, Color> a, Func<int, int, Color> b, int width, int height)
    {
        int n = 0;
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                Color p = a(x, y), q = b(x, y);
                if (Ratio(p, q) >= 1.1 || Math.Abs(p.R - q.R) + Math.Abs(p.G - q.G) + Math.Abs(p.B - q.B) >= 60) n++;
            }
        return n;
    }

    /// <summary>The pixels a mark needs to tell two rows apart: a tick's strokes or a bar, not a pixel of smoothing.</summary>
    private const int RowsApart = 12;

    private static void PairwiseApart(string id, string menu, (string Name, Func<int, int, Color> At)[] rows, int width, int height)
    {
        var problems = new List<string>();
        for (int i = 0; i < rows.Length; i++)
            for (int j = i + 1; j < rows.Length; j++)
            {
                int n = Differ(rows[i].At, rows[j].At, width, height);
                if (n < RowsApart) problems.Add($"the {rows[i].Name} row and the {rows[j].Name} row differ in {n} pixels (a mark needs {RowsApart})");
            }
        Assert.True(problems.Count == 0, $"{id}, {menu}: " + string.Join("; ", problems));
    }

    /// <summary>Final wave I-1: in every look a menu's pointed row, a checked row and a pointed checked row are three
    /// different pictures (Blueprint, Ink and Terminal filled a checked row with the accent, which is their text colour,
    /// so it was the inverted pointed row's twin; and a pointed checked row lost its check). The tray's menu (FluentMenu)
    /// is drawn to bitmaps, never shown; every row has the same text.</summary>
    [Theory]
    [MemberData(nameof(Looks))]
    public void TheTrayMenus_PointedCheckedAndBoth_AreThreeDifferentRows(string id) => Sta.Run(() =>
    {
        var before = UiPalette.Current;
        try
        {
            UiPalette.Use(UiPalette.From(UiStyles.Find(id).Dictionary));
            System.Drawing.Bitmap Draw(bool firstChecked, bool secondChecked, out System.Drawing.Rectangle first, out System.Drawing.Rectangle second)
            {
                using var menu = new System.Windows.Forms.ContextMenuStrip();
                Views.FluentMenu.Style(menu, showIcons: false);
                var a = new System.Windows.Forms.ToolStripMenuItem("Lock positions") { Checked = firstChecked };
                var b = new System.Windows.Forms.ToolStripMenuItem("Lock positions") { Checked = secondChecked };
                menu.Items.AddRange(new System.Windows.Forms.ToolStripItem[] { a, b });
                menu.PerformLayout();
                a.Select();
                Assert.True(a.Selected, "the item is pointed at");
                var bmp = MenuSnapshot.Render(menu, $"tray-checked-{id}-{(firstChecked ? "both" : "apart")}");
                (first, second) = (a.Bounds, b.Bounds);
                return bmp;
            }
            using var apart = Draw(false, true, out var pointed, out var checkedRow);
            using var both = Draw(true, false, out var pointedChecked, out _);
            Func<int, int, Color> Row(System.Drawing.Bitmap bmp, System.Drawing.Rectangle r) =>
                (x, y) => { var p = bmp.GetPixel(r.Left + x, r.Top + y); return Color.FromRgb(p.R, p.G, p.B); };
            int width = Math.Min(pointed.Width, Math.Min(checkedRow.Width, pointedChecked.Width));
            int height = Math.Min(pointed.Height, Math.Min(checkedRow.Height, pointedChecked.Height));
            PairwiseApart(id, "the tray's menu", new[]
            {
                ("pointed", Row(apart, pointed)), ("checked", Row(apart, checkedRow)), ("pointed and checked", Row(both, pointedChecked)),
            }, width, height);
        }
        finally { UiPalette.Use(before); }
    });

    /// <summary>Final wave I-1 in the WPF menus (the profile menu, the mode menu): a pointed row, a checked row and a pointed
    /// checked row differ in every look. Drawn with the look's own MenuItem style in an off-screen window.</summary>
    [Theory]
    [MemberData(nameof(Looks))]
    public void TheWindowsMenus_PointedCheckedAndBoth_AreThreeDifferentRows(string id) => Sta.Run(() =>
    {
        var style = UiStyles.Find(id);
        using var look = TestStyles.Use(style);
        var flyout = (Color)style.Dictionary["Fx.Flyout"];
        var pointed = new PointedMenuItem { Header = "Lock positions", Width = 220 };
        var checkedRow = new PointedMenuItem { Header = "Lock positions", Width = 220, IsCheckable = true, IsChecked = true };
        var both = new PointedMenuItem { Header = "Lock positions", Width = 220, IsCheckable = true, IsChecked = true };
        var panel = new W.StackPanel();
        foreach (var item in new[] { pointed, checkedRow, both }) panel.Children.Add(item);
        var window = TestStyles.Window(style);
        window.Width = 300;
        window.Height = 220;
        window.Content = new W.Border { Background = new SolidColorBrush(flyout), Padding = new Thickness(12), Child = panel, UseLayoutRounding = true };
        window.Show();
        try
        {
            if (window.TryFindResource(typeof(W.MenuItem)) is Style menuStyle)
                foreach (var item in new[] { pointed, checkedRow, both }) item.Style = menuStyle;
            pointed.Point();
            both.Point();
            var root = (FrameworkElement)window.Content;
            root.UpdateLayout();
            Snapshot.Save(root, $"menu-checked-{id}");
            var bitmap = Snapshot.Render(root);
            var px = Pixels(bitmap);
            Func<int, int, Color> Row(FrameworkElement e)
            {
                var r = Bounds(e, root);
                return (x, y) => At(px, bitmap.PixelWidth, (int)r.Left + x, (int)r.Top + y);
            }
            var size = Bounds(pointed, root);
            PairwiseApart(id, "a window's menu", new[]
            {
                ("pointed", Row(pointed)), ("checked", Row(checkedRow)), ("pointed and checked", Row(both)),
            }, (int)size.Width, (int)size.Height);
        }
        finally { window.Close(); }
    });

    // ── (b) and the generalised focus test: a focus mark that can be seen ──

    /// <summary>How many pixels in and around <paramref name="c"/> (4 px out) change visibly (by 60 or more over the three
    /// channels) when it has the keyboard's focus, against the same window with no focus; and how many a mark needs: a
    /// quarter of its outline's length (a 1 px ring is the whole outline, an underline about a third of it), at least 8
    /// and at most 32 (a check box's ring around its 16 px box is a mark, however long its label).
    /// The focus is given as the keyboard gives it (Keyboard.Focus, and WPF's focus visual shown as its keyboard
    /// navigation shows it). Returns null when the control takes no keyboard focus.</summary>
    internal static (int Changed, int Needed)? FocusMark(FrameworkElement renderRoot, W.Control c)
    {
        c.BringIntoView(new Rect(-8, -8, c.ActualWidth + 16, c.ActualHeight + 16));
        renderRoot.UpdateLayout();
        // A text box's blinking caret alone changed up to 31 px, the cap is 32: hide it, so only the focus mark counts
        // (fix round C re-review).
        var caret = c is System.Windows.Controls.Primitives.TextBoxBase box ? box.ReadLocalValue(System.Windows.Controls.Primitives.TextBoxBase.CaretBrushProperty) : null;
        if (c is System.Windows.Controls.Primitives.TextBoxBase hidden) hidden.CaretBrush = System.Windows.Media.Brushes.Transparent;
        try { return FocusMarkShown(renderRoot, c); }
        finally
        {
            if (c is System.Windows.Controls.Primitives.TextBoxBase shown)
            {
                if (caret == DependencyProperty.UnsetValue) shown.ClearValue(System.Windows.Controls.Primitives.TextBoxBase.CaretBrushProperty);
                else shown.SetValue(System.Windows.Controls.Primitives.TextBoxBase.CaretBrushProperty, caret);
            }
        }
    }

    private static (int Changed, int Needed)? FocusMarkShown(FrameworkElement renderRoot, W.Control c)
    {
        Keyboard.Focus(c);
        if (!c.IsKeyboardFocused) return null;
        MovingLooksTests.ShowFocusVisual();
        renderRoot.UpdateLayout();
        var onBitmap = Snapshot.Render(renderRoot);
        var r = Bounds(c, renderRoot);
        Keyboard.ClearFocus();
        renderRoot.UpdateLayout();
        var off = Pixels(Snapshot.Render(renderRoot));
        var on = Pixels(onBitmap);
        int w = onBitmap.PixelWidth, h = onBitmap.PixelHeight, changed = 0;
        int left = Math.Max(0, (int)Math.Floor(r.Left) - 4), right = Math.Min(w, (int)Math.Ceiling(r.Right) + 4);
        int top = Math.Max(0, (int)Math.Floor(r.Top) - 4), bottom = Math.Min(h, (int)Math.Ceiling(r.Bottom) + 4);
        for (int y = top; y < bottom; y++)
            for (int x = left; x < right; x++)
            {
                int i = (y * w + x) * 4;
                if (Math.Abs(on[i] - off[i]) + Math.Abs(on[i + 1] - off[i + 1]) + Math.Abs(on[i + 2] - off[i + 2]) >= 60) changed++;
            }
        return (changed, Math.Clamp((int)(0.5 * (r.Width + r.Height)), 8, 32));
    }

    /// <summary>The navigation entry of the open page, focused (the usual state right after clicking it or arrowing to it),
    /// shows a focus mark apart from its fill: Blueprint's edge was the open page's own white, so nothing showed.</summary>
    [Theory]
    [MemberData(nameof(Looks))]
    public void TheOpenPagesEntry_ShowsTheKeyboardsFocus_ApartFromItsFill(string id) => Sta.Run(() =>
    {
        var style = UiStyles.Find(id);
        using var eve = new TempDir();
        ShellHarness.ShowEverything(_t.Service.Settings, eve.Path, _t.Service.ConfigDirectory);
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), style: style == UiStyles.Current ? null : style);
        h.Open("alerts.sounds");
        var renderRoot = (FrameworkElement)System.Windows.Media.VisualTreeHelper.GetChild(h.Shell, 0);
        var entry = SurfaceHarness.Descendants(h.Root).OfType<System.Windows.Controls.Primitives.ButtonBase>()
            .First(b => b.DataContext is NavPageVM { IsSelected: true } && b.IsVisible && b.Focusable);
        var mark = FocusMark(renderRoot, entry);
        Assert.True(mark != null, $"{id}: the open page's entry takes no keyboard focus");
        Assert.True(mark.Value.Changed >= mark.Value.Needed,
            $"{id}: the focused open page's entry shows {mark.Value.Changed} changed pixels, a mark needs {mark.Value.Needed}");
    });

    /// <summary>Fix round B's focus test for every look: every control of the page that the keyboard reaches (rows, cards,
    /// mode buttons, navigation entries, help, key boxes, colour boxes, dropdowns, text boxes, sliders) is focused, the
    /// window pictured with and without the focus, and the pixels in and around it must change by a measurable amount
    /// (<see cref="FocusMark"/>). High contrast keeps its stricter 2 px outline test (MovingLooksTests).</summary>
    [Theory]
    [MemberData(nameof(LooksAndPages))]
    public void EveryControlTheKeyboardReaches_ShowsAFocusMark(string id, string page) => Sta.Run(() =>
    {
        var style = UiStyles.Find(id);
        using var eve = new TempDir();
        ShellHarness.ShowEverything(_t.Service.Settings, eve.Path, _t.Service.ConfigDirectory);
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), style: style == UiStyles.Current ? null : style);
        h.Open(page);
        var renderRoot = (FrameworkElement)System.Windows.Media.VisualTreeHelper.GetChild(h.Shell, 0);
        // A gallery card's miniature holds controls of its own look, drawn and never reached (a card is one radio button).
        var reached = SurfaceHarness.Descendants(h.Root).OfType<W.Control>()
            .Where(c => c.Focusable && c.IsTabStop && c.IsVisible && c.IsEnabled && c.ActualWidth > 0 && c is not W.ScrollViewer
                        && !MovingLooksTests.Ancestors(c).OfType<W.RadioButton>().Any())
            .ToList();
        Assert.True(reached.Count > 5, $"only {reached.Count} controls take the focus on {page}");
        var failures = new List<string>();
        foreach (var c in reached)
        {
            var what = MovingLooksTests.Describe(c);
            if (FocusGaps.ContainsKey($"{id}|{c.GetType().Name}")) continue;
            var mark = FocusMark(renderRoot, c);
            if (mark == null) failures.Add(what + ": takes no keyboard focus");
            else if (mark.Value.Changed < mark.Value.Needed) failures.Add($"{what}: {mark.Value.Changed} of {mark.Value.Needed} px");
        }
        Assert.True(failures.Count == 0, $"{id}: {failures.Count} of {reached.Count} controls on {page} show no focus mark: " + string.Join("; ", failures.Distinct()));
    });

    // ── (c) A button under the pointer ──

    /// <summary>Sets the read-only IsMouseOver as WPF's mouse sets it (UIElement.IsMouseOverPropertyKey, internal), so a
    /// look's hover triggers run without real input. Fails loudly if WPF renames it.</summary>
    internal static void Hover(UIElement e, bool over)
    {
        var key = typeof(UIElement).GetField("IsMouseOverPropertyKey", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null) as DependencyPropertyKey
                  ?? throw new Xunit.Sdk.XunitException("WPF's UIElement.IsMouseOverPropertyKey changed: find how IsMouseOver is set now");
        if (over) e.SetValue(key, true);
        else e.ClearValue(key);
    }

    /// <summary>A button under the pointer is visibly distinct from one at rest in every look: in and around it, at least
    /// a third of its outline's length of pixels change by 1.3:1 or more in lightness, or by 90 or more over the three
    /// channels in colour (a fill a visible step lighter or darker changes all of them; an outline the hover adds or
    /// recolours changes its line, as Classic's grey edge turning blue). Fx.ButtonHover was within 1.25:1 of Fx.Button in
    /// every look, so a look whose hover is only that fill fails.</summary>
    [Theory]
    [MemberData(nameof(Looks))]
    public void AButtonUnderThePointer_LooksDifferent(string id) => Sta.Run(() =>
    {
        // A look on the gap list is skipped: Fluent's own hover does not draw in the off-screen window at all (0 px measured
        // in the final wave), so "some change" cannot be asserted there either.
        if (HoverGaps.TryGetValue(id, out var why)) { Assert.True(why.Length > 0); return; }
        HoverChanges(id, "Button", new W.Button { Content = "Browse" });
    });

    /// <summary>The other buttons a player points at (fix round C re-review, Task 7 F3): the help button (Look.Help), an icon
    /// button (Fx.IconButton: a chip's, a row's) and a toggle button, each held to the plain button's rule in every look.
    /// They were a fill one step lighter only (about 1.1:1) in the flat looks.</summary>
    public static IEnumerable<object[]> LooksAndButtons =>
        from s in UiStyles.All where !HoverGaps.ContainsKey(s.Id) from k in new[] { "Look.Help", "Fx.IconButton", "ToggleButton" } select new object[] { s.Id, k };

    [Theory]
    [MemberData(nameof(LooksAndButtons))]
    public void AnyButtonUnderThePointer_LooksDifferent(string id, string kind) => Sta.Run(() =>
    {
        W.Control button = kind switch
        {
            "Look.Help" => new W.Primitives.ToggleButton { Content = new W.TextBlock { Text = "Help" } },
            "Fx.IconButton" => new W.Button { Content = new W.TextBlock { Text = "", FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets") } },
            _ => new W.Primitives.ToggleButton { Content = "Pause" },
        };
        if (kind != "ToggleButton") button.SetResourceReference(FrameworkElement.StyleProperty, kind);
        HoverChanges(id, kind, button);
    });

    /// <summary>Points at <paramref name="button"/>, drawn in look <paramref name="id"/> on the page colour, and counts the
    /// pixels in and around it that change visibly (1.3:1 or more in lightness, or 90 or more over the three channels); a
    /// third of its outline's length must.</summary>
    private static void HoverChanges(string id, string kind, W.Control button)
    {
        var style = UiStyles.Find(id);
        using var look = TestStyles.Use(style);
        button.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
        button.VerticalAlignment = System.Windows.VerticalAlignment.Top;
        var window = TestStyles.Window(style);
        window.Width = 260;
        window.Height = 120;
        window.Content = new W.Border { Background = new SolidColorBrush((Color)style.Dictionary["Fx.Bg"]), Padding = new Thickness(16), Child = button };
        window.Show();
        try
        {
            var root = (FrameworkElement)window.Content;
            root.UpdateLayout();
            var rest = Snapshot.Render(root);
            Hover(button, true);
            root.UpdateLayout();
            var over = Snapshot.Render(root);
            Snapshot.Save(root, $"hover-{id}-{kind}");
            Hover(button, false);
            byte[] a = Pixels(rest), b = Pixels(over);
            var r = Bounds(button, root);
            int changed = 0;
            for (int y = Math.Max(0, (int)r.Top - 2); y < Math.Min(rest.PixelHeight, (int)r.Bottom + 2); y++)
                for (int x = Math.Max(0, (int)r.Left - 2); x < Math.Min(rest.PixelWidth, (int)r.Right + 2); x++)
                {
                    Color p = At(a, rest.PixelWidth, x, y), q = At(b, rest.PixelWidth, x, y);
                    if (Ratio(p, q) >= 1.3 || Math.Abs(p.R - q.R) + Math.Abs(p.G - q.G) + Math.Abs(p.B - q.B) >= 90) changed++;
                }
            int needed = (int)(2 * (r.Width + r.Height) / 3);
            Assert.True(changed >= needed, $"{id}, {kind}: the hovered button changes {changed} pixels visibly, it needs {needed}");
        }
        finally { window.Close(); }
    }

    // ── (d) Section numbers ──

    /// <summary>A look that numbers its sections (Blueprint) counts the sections shown: Home's "Simple mode" section is
    /// there in Simple and gone in All settings, so in All settings the first section shown is 1, not 2. The numbers are
    /// read as drawn on the page, top to bottom.</summary>
    [Fact]
    public void SectionNumbers_CountOnlyTheSectionsShown_InSimpleAndInAllSettings() => Sta.Run(() =>
    {
        using var eve = new TempDir();
        ShellHarness.ShowEverything(_t.Service.Settings, eve.Path, _t.Service.ConfigDirectory);
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), style: UiStyles.Blueprint);
        foreach (var simple in new[] { true, false })
        {
            h.Shell.Vm.IsSimple = simple;
            h.Open("home");
            var sections = h.Shell.Vm.Current!.Sections;
            Assert.True(sections.Any(s => !s.IsVisible) == !simple, simple ? "Simple shows every section of Home" : "All settings hides Home's Simple section");
            var shown = sections.Where(s => s.IsVisible).Select(s => s.Ordinal).ToList();
            Assert.Equal(Enumerable.Range(1, shown.Count), shown);
            var drawn = SurfaceHarness.Descendants(h.Shell.SectionList).OfType<DecorativeText>()
                .Where(t => t.DataContext is SectionVM && t.IsVisible)
                .OrderBy(t => t.TransformToAncestor(h.Root).Transform(new System.Windows.Point()).Y)
                .Select(t => t.Text).ToList();
            Assert.Equal(Enumerable.Range(1, shown.Count).Select(n => n.ToString()), drawn);
        }
    });

    // ── The live-switch flake: Simple / All settings changed under the player ──

    /// <summary>The Simple / All settings pair of radio buttons. Found by what they bind (fix round C took their group name
    /// away).</summary>
    internal static List<W.RadioButton> ModePill(DependencyObject root) =>
        SurfaceHarness.Descendants(root).OfType<W.RadioButton>()
            .Where(r => BindingOperations.GetBinding(r, ToggleButton.IsCheckedProperty)?.Path?.Path is "IsSimple" or "IsAdvanced").ToList();

    /// <summary>Opening a window, or switching the look, never changes Simple / All settings. It did, now and then
    /// (LookRowsTests' live switch failed with Home in Simple in one picture and in All settings in the other): every
    /// look's pill was two radio buttons in ONE named group, "Fx.Shell.Mode", and WPF unchecks the other buttons of a named
    /// group that share the checked one's root, a root that is "none" for a closed window's buttons and for a template's
    /// buttons before the window holds them. The old window's "All settings" button, unchecked so, wrote "Simple" through
    /// its binding into the shared settings. WPF keeps a group's buttons by weak reference, so whether an old button was
    /// still alive (the flake) depended on the garbage collector: here every window's buttons are kept alive, which makes
    /// the fault certain if it is there.</summary>
    [Fact]
    public void SimpleOrAllSettings_StaysAsTheyWere_ThroughNewWindowsAndLookSwitches() => Sta.Run(() =>
    {
        using var eve = new TempDir();
        ShellHarness.ShowEverything(_t.Service.Settings, eve.Path, _t.Service.ConfigDirectory);
        var kept = new List<W.RadioButton>();
        var problems = new List<string>();
        string Mode(bool simple) => simple ? "Simple" : "All settings";
        // One window per look, as LookRowsTests opens them: Home, then a page of All settings (which turns All settings on).
        foreach (var style in UiStyles.All)
        {
            bool before = _t.Service.Settings.SimpleMode;
            using var h = new ShellHarness(_t.Service, ShellHarness.English(), style: style == UiStyles.Current ? null : style);
            h.Open("home");
            kept.AddRange(ModePill(h.Root));
            if (h.Shell.Vm.IsSimple != before) problems.Add($"a new window in {style.Id} turned {Mode(before)} into {Mode(!before)}");
            h.Open("alerts.sounds");
            kept.AddRange(ModePill(h.Root));
            // Back to Simple every other look, so both states meet a new window.
            if (UiStyles.All.ToList().IndexOf(style) % 2 == 0) h.Shell.Vm.IsSimple = true;
        }
        // A live switch in one window, in Simple and in All settings.
        var start = UiStyles.Current;
        foreach (var simple in new[] { true, false })
        {
            using var h = new ShellHarness(_t.Service, ShellHarness.English());
            h.Shell.Vm.IsSimple = simple;
            h.Open("home");
            try
            {
                foreach (var style in UiStyles.All.Where(s => s != start).Append(start))
                {
                    kept.AddRange(ModePill(h.Root));
                    UiStyles.Set(style);
                    h.Root.UpdateLayout();
                    ShellHarness.Pump(100);
                    if (h.Shell.Vm.IsSimple != simple) { problems.Add($"switching to {style.Id} turned {Mode(simple)} into {Mode(!simple)}"); h.Shell.Vm.IsSimple = simple; }
                }
            }
            finally { UiStyles.Set(start); }
        }
        GC.KeepAlive(kept);
        Assert.True(problems.Count == 0, string.Join("; ", problems));
    });
}
