using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;
using Xunit.Abstractions;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using Button = System.Windows.Controls.Button;
using Control = System.Windows.Controls.Control;
using DataGrid = System.Windows.Controls.DataGrid;
using Orientation = System.Windows.Controls.Orientation;
using Forms = System.Windows.Forms;
using Panel = System.Windows.Controls.Panel;
using Size = System.Windows.Size;
using TextBox = System.Windows.Controls.TextBox;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P3 (Plan 37, Task 12): a verified pass, not a new theme. With Windows light and "Follow Windows' app theme" on,
/// every surface drawn in code takes Daylight. Each test here draws one surface with Daylight current, renders it to a bitmap,
/// and checks that the frame is not uniform (the RDP black-frame guard), that it is drawn in Daylight's surface colours, that
/// every text on it reads at 4.5 to 1 on what lies behind it (the pairs are read from the surface's own brushes, or from its
/// pixels for the WinForms menus), and that its edges can be seen. The player's own colours (thumbnail borders, overlay text,
/// a severity bar, the alert flash) are not look-driven and are not checked. Snapshots land in the test bin's snapshots folder
/// as daylight-*.png (the one deliberately bad menu of the can-fail test is negative-bad-menu.png, so no daylight-* picture is a bad one).</summary>
public class ShellRenderDaylightSurfacesTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly Func<bool> _isLight = WindowsAppTheme.IsLight;
    private readonly Func<bool> _contrastOn = WindowsContrast.IsOn;

    public ShellRenderDaylightSurfacesTests(ITestOutputHelper output)
    {
        _out = output;
        WindowsContrast.IsOn = () => false;   // pinned: a machine with a Windows contrast theme on would draw its colours, not Daylight's (as FollowWindowsThemeTests)
    }

    public void Dispose()
    {
        WindowsAppTheme.IsLight = _isLight;
        WindowsContrast.IsOn = _contrastOn;
        UiStyles.FollowsWindowsTheme = false;
    }

    /// <summary>Daylight current until disposed, then the look the test found (set and restored in a finally).</summary>
    private sealed class DaylightScope : IDisposable
    {
        private readonly UiStyle _pick = UiStyles.Current;
        public DaylightScope() => UiStyles.Set(UiStyles.Daylight);

        public void Dispose()
        {
            UiStyles.FollowsWindowsTheme = false;
            UiStyles.Set(_pick);
            UiStyles.Refresh();
        }
    }

    private static void InDaylight(Action body) => Sta.Run(() =>
    {
        using var scope = new DaylightScope();
        body();
    });

    private static Color Daylight(string key) => (Color)UiStyles.Daylight.Dictionary[key];

    /// <summary>The colours a Daylight surface is filled with: a frame whose most common opaque colour is none of them was not
    /// drawn in Daylight.</summary>
    private static readonly string[] SurfaceTokens = { "Fx.Bg", "Fx.Flyout", "Fx.CardColor", "Fx.Header", "Fx.Control", "Fx.AccentSoft", "Fx.Accent" };

    private const double TextRatio = 4.5, GraphicRatio = 3.0, EdgeRatio = 1.1;

    private static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    private static double Ratio(Color a, Color b) => StyleContrastTests.Ratio(a, b);

    // ── the frame ──

    private readonly record struct Frame(bool Uniform, Color? Dominant, int Distinct);

    private static Frame Census(BitmapSource bmp)
    {
        var px = new byte[bmp.PixelWidth * bmp.PixelHeight * 4];
        bmp.CopyPixels(px, bmp.PixelWidth * 4, 0);
        var counts = new Dictionary<int, int>();
        for (int i = 0; i < px.Length; i += 4)
        {
            int key = (px[i + 3] << 24) | (px[i + 2] << 16) | (px[i + 1] << 8) | px[i];
            counts[key] = counts.GetValueOrDefault(key) + 1;
        }
        int total = px.Length / 4;
        bool uniform = counts.Values.Max() >= total * 0.995;
        var opaque = counts.Where(kv => (kv.Key >>> 24) == 255).OrderByDescending(kv => kv.Value).Select(kv => (int?)kv.Key).FirstOrDefault();
        Color? dominant = opaque is { } k ? Color.FromRgb((byte)(k >> 16), (byte)(k >> 8), (byte)k) : null;
        return new Frame(uniform, dominant, counts.Count);
    }

    private static void CheckFrame(string surface, Frame frame, List<string> problems)
    {
        if (frame.Uniform) problems.Add($"{surface}: the frame is one colour (a black or blank frame)");
        else if (frame.Dominant is not { } dominant) problems.Add($"{surface}: nothing opaque was drawn");
        else if (!SurfaceTokens.Any(t => Daylight(t) == dominant))
            problems.Add($"{surface}: the most common colour {Hex(dominant)} is none of Daylight's surfaces ({string.Join(", ", SurfaceTokens.Select(t => t + " " + Hex(Daylight(t))))})");
    }

    // ── WPF surfaces: the pairs, read from the brushes ──

    private readonly record struct Pair(string Text, Color Fg, Color Bg, double Ratio);

    private static DependencyObject? Parent(DependencyObject n) =>
        n is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(n) : null;

    private static Color Over(Color top, double alpha, Color under) => Color.FromRgb(
        (byte)Math.Round(top.R * alpha + under.R * (1 - alpha)),
        (byte)Math.Round(top.G * alpha + under.G * (1 - alpha)),
        (byte)Math.Round(top.B * alpha + under.B * (1 - alpha)));

    /// <summary>What lies behind <paramref name="from"/> (its own background first, then its ancestors'): the nearest opaque
    /// background, with the see-through ones above it laid over. Null where nothing opaque is behind it, or a background is not
    /// a plain colour.</summary>
    private static Color? Backdrop(DependencyObject? from)
    {
        var layers = new List<(Color Colour, double Alpha)>();
        for (var n = from; n != null; n = Parent(n))
        {
            var brush = n switch { Border b => b.Background, Panel p => p.Background, Control c => c.Background, _ => null };
            if (brush == null) continue;
            if (brush is not SolidColorBrush s) return null;
            double alpha = s.Color.A / 255.0 * s.Opacity;
            if (alpha <= 0) continue;
            layers.Add((s.Color, alpha));
            if (alpha >= 0.999)
            {
                var result = s.Color;
                for (int i = layers.Count - 2; i >= 0; i--) result = Over(layers[i].Colour, layers[i].Alpha, result);
                return result;
            }
        }
        return null;
    }

    private static bool Shown(DependencyObject e, DependencyObject root)
    {
        for (var n = e; n != null; n = Parent(n))
        {
            if (n is UIElement { Visibility: not Visibility.Visible }) return false;
            if (n == root) return true;
        }
        return true;
    }

    /// <summary>Every visible text of <paramref name="root"/> (a TextBlock with words, a text box) with its foreground laid over
    /// what is behind it. A text with no plain foreground or no opaque backdrop is a problem (the pair cannot be read).</summary>
    private static List<Pair> TextPairs(string surface, DependencyObject root, List<string> problems)
    {
        var pairs = new List<Pair>();
        void Add(string text, Brush foreground, DependencyObject backdropFrom, bool enabled)
        {
            string name = text.Length > 28 ? text[..28] + "…" : text;
            if (foreground is not SolidColorBrush s) { problems.Add($"{surface}: '{name}' has a foreground that is not a plain colour"); return; }
            if (Backdrop(backdropFrom) is not { } bg) { problems.Add($"{surface}: '{name}' has no opaque backdrop"); return; }
            if (!enabled) return;   // switched-off text is reported by the token test, not required
            var fg = Over(s.Color, s.Color.A / 255.0 * s.Opacity, bg);
            pairs.Add(new Pair(name, fg, bg, Ratio(fg, bg)));
        }

        foreach (var t in SurfaceHarness.Texts(root)) Add(t.Text, t.Foreground, t, t.IsEnabled);
        foreach (var box in SurfaceHarness.Descendants(root).OfType<TextBox>().Where(b => b.ActualWidth > 0 && Shown(b, root)))
        {
            var host = box.Template?.FindName("PART_ContentHost", box) as DependencyObject ?? box;
            Add(box.Text.Length > 0 ? box.Text : "(text box)", box.Foreground, host, box.IsEnabled);
        }
        return pairs;
    }

    /// <summary>Borders with a plain edge colour that a person is meant to see: each differs from what is inside or outside it
    /// by 1.1 to 1 (the project's gate for "seen at all").</summary>
    private static void CheckEdges(string surface, DependencyObject root, List<string> problems, List<string> notes)
    {
        foreach (var b in new[] { root }.Concat(SurfaceHarness.Descendants(root)).OfType<Border>()
                     .Where(b => b.ActualWidth >= 24 && b.ActualHeight >= 24 && (b.BorderThickness.Left > 0 || b.BorderThickness.Top > 0) && Shown(b, root)))
        {
            if (b.BorderBrush is not SolidColorBrush { Color.A: > 0 } edge) continue;
            var inside = b.Background is SolidColorBrush { Color.A: 255 } own ? own.Color : Backdrop(Parent(b));
            var outside = Backdrop(Parent(b));
            // A control of the picker floats on the desktop (its window is see-through, nothing opaque lies outside it), and its
            // "current" button has its fill as its edge: the shape is the fill, so an edge equal to the fill is nothing to see.
            if (outside == null && inside == edge.Color) continue;
            double best = Math.Max(inside is { } i ? Ratio(edge.Color, i) : 0, outside is { } o ? Ratio(edge.Color, o) : 0);
            if (inside is { } fill && outside is { } around) best = Math.Max(best, Ratio(fill, around));   // the fill itself stands out
            notes.Add($"{surface} edge {Hex(edge.Color)}: {best:F2}");
            if (best < EdgeRatio) problems.Add($"{surface}: an edge {Hex(edge.Color)} cannot be told from what lies beside it ({best:F2} to 1)");
        }
    }

    private void CheckWpf(string surface, FrameworkElement root, List<string> problems, bool saveSnapshot = true)
    {
        root.UpdateLayout();
        var frame = Census(Snapshot.Render(root));
        CheckFrame(surface, frame, problems);
        if (saveSnapshot) _out.WriteLine($"{surface}: {Snapshot.Save(root, "daylight-" + surface)}");
        var pairs = TextPairs(surface, root, problems);
        Assert.True(pairs.Count > 0, $"{surface}: no text was found to check (the surface drew nothing, or was not laid out)");
        var notes = new List<string>();
        CheckEdges(surface, root, problems, notes);
        foreach (var low in pairs.Where(p => p.Ratio < TextRatio))
            problems.Add($"{surface}: '{low.Text}' {Hex(low.Fg)} on {Hex(low.Bg)} is {low.Ratio:F2} to 1 (needs {TextRatio})");
        var lowest = pairs.OrderBy(p => p.Ratio).First();
        _out.WriteLine($"{surface}: {pairs.Count} texts, lowest '{lowest.Text}' {lowest.Ratio:F2} to 1; {string.Join("; ", notes)}");
    }

    // ── WinForms menus: the same checks, read from the pixels ──

    private static Color[,] Grab(System.Drawing.Bitmap bmp)
    {
        var px = new Color[bmp.Width, bmp.Height];
        for (int y = 0; y < bmp.Height; y++)
            for (int x = 0; x < bmp.Width; x++)
            {
                var c = bmp.GetPixel(x, y);
                px[x, y] = Color.FromRgb(c.R, c.G, c.B);
            }
        return px;
    }

    /// <summary>The colour that covers most of a region (its fill) and the colour in it farthest from that one (its ink).</summary>
    private static (Color Fill, Color Ink) FillAndInk(Color[,] px, int left, int top, int right, int bottom)
    {
        right = Math.Min(right, px.GetLength(0));
        bottom = Math.Min(bottom, px.GetLength(1));
        var counts = new Dictionary<Color, int>();
        for (int y = Math.Max(0, top); y < bottom; y++)
            for (int x = Math.Max(0, left); x < right; x++) counts[px[x, y]] = counts.GetValueOrDefault(px[x, y]) + 1;
        var fill = counts.MaxBy(kv => kv.Value).Key;
        return (fill, counts.Keys.MaxBy(c => Ratio(c, fill)));
    }

    private static bool IsRow(Forms.ToolStripItem item) =>
        item is Forms.ToolStripMenuItem or Forms.ToolStripLabel && item.Available && item.Bounds.Height > 0;

    /// <summary>One look at a menu: the frame, the page colour, every text row's ink on its fill, every glyph's ink on its
    /// fill, and the hints at the right.</summary>
    private void CheckMenuPixels(string surface, Forms.ToolStripDropDown menu, string snapshot, List<string> problems, out Color[,] px,
        out List<(Forms.ToolStripItem Item, Color Fill)> fills)
    {
        using var bmp = MenuSnapshot.Render(menu, snapshot);
        px = Grab(bmp);
        fills = new List<(Forms.ToolStripItem, Color)>();
        CheckFrame(surface, Census(ToWpf(bmp)), problems);
        var flyout = Daylight("Fx.Flyout");
        if (px[bmp.Width / 2, 1] != flyout) problems.Add($"{surface}: the menu is {Hex(px[bmp.Width / 2, 1])}, not Daylight's flyout {Hex(flyout)}");
        bool icons = menu is Forms.ToolStripDropDownMenu { ShowImageMargin: true };
        int inset = menu.LogicalToDeviceUnits(8), iconColumn = menu.LogicalToDeviceUnits(FluentMenu.IconColumn);
        double lowest = 99;
        foreach (Forms.ToolStripItem item in menu.Items.Cast<Forms.ToolStripItem>().Where(IsRow))
        {
            var b = item.Bounds;
            var (fill, ink) = FillAndInk(px, b.Left + inset + (icons ? iconColumn : 0), b.Top + 3, b.Right - inset, b.Bottom - 3);
            fills.Add((item, fill));
            double r = Ratio(fill, ink);
            if (!item.Enabled) { _out.WriteLine($"{surface}: disabled '{item.Text}' {r:F2} to 1 (reported only)"); continue; }
            lowest = Math.Min(lowest, r);
            if (r < TextRatio) problems.Add($"{surface}: '{item.Text}' {Hex(ink)} on {Hex(fill)} is {r:F2} to 1 (needs {TextRatio})");
            if (item is Forms.ToolStripMenuItem { ShortcutKeyDisplayString: { Length: > 0 } hint })
            {
                var (hf, hi) = FillAndInk(px, b.Right - (int)(b.Width * 0.2), b.Top + 3, b.Right - inset / 2, b.Bottom - 3);
                if (Ratio(hf, hi) < TextRatio) problems.Add($"{surface}: the hint '{hint}' {Hex(hi)} on {Hex(hf)} is {Ratio(hf, hi):F2} to 1 (needs {TextRatio})");
            }
            if (icons && FluentMenu.GlyphOf(item) != null)
            {
                var (gf, gi) = FillAndInk(px, b.Left + inset, b.Top + 3, b.Left + inset + iconColumn, b.Bottom - 3);
                if (Ratio(gf, gi) < GraphicRatio) problems.Add($"{surface}: the icon of '{item.Text}' {Hex(gi)} on {Hex(gf)} is {Ratio(gf, gi):F2} to 1 (needs {GraphicRatio})");
            }
        }
        _out.WriteLine($"{surface}: {fills.Count} rows, lowest {lowest:F2} to 1");
    }

    private static BitmapSource ToWpf(System.Drawing.Bitmap bmp)
    {
        var data = bmp.LockBits(new System.Drawing.Rectangle(0, 0, bmp.Width, bmp.Height), System.Drawing.Imaging.ImageLockMode.ReadOnly,
            System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        try { return BitmapSource.Create(bmp.Width, bmp.Height, 96, 96, PixelFormats.Pbgra32, null, data.Scan0, data.Stride * bmp.Height, data.Stride); }
        finally { bmp.UnlockBits(data); }
    }

    /// <summary>A menu, then it with one row pointed at: the pointed row's fill differs from the rest and its ink still reads.</summary>
    private void CheckMenu(string surface, Forms.ToolStripDropDown menu, List<string> problems, bool point = true)
    {
        CheckMenuPixels(surface, menu, "daylight-" + surface, problems, out var _, out var resting);
        if (!point) return;
        var targets = resting.Select(r => r.Item).OfType<Forms.ToolStripMenuItem>().Where(i => i.Enabled).ToList();
        var chosen = new[]
        {
            targets.FirstOrDefault(i => !i.Checked && !i.HasDropDownItems && !FluentMenu.IsDestructive(i)),
            targets.FirstOrDefault(i => i.Checked),
            targets.FirstOrDefault(FluentMenu.IsDestructive),
            targets.FirstOrDefault(i => i.HasDropDownItems),
        }.OfType<Forms.ToolStripMenuItem>().Distinct().ToList();
        foreach (var item in chosen)
        {
            item.Select();
            string what = $"{surface} pointed '{item.Text}'";
            CheckMenuPixels(what, menu, $"daylight-{surface}-pointed-{chosen.IndexOf(item)}", problems, out _, out var now);
            var before = resting.First(r => r.Item == item).Fill;
            var after = now.First(r => r.Item == item).Fill;
            if (Ratio(before, after) < EdgeRatio) problems.Add($"{what}: the pointed row {Hex(after)} cannot be told from the resting row {Hex(before)}");
        }
    }

    private static void NoProblems(List<string> problems) =>
        Assert.True(problems.Count == 0, Environment.NewLine + string.Join(Environment.NewLine, problems));

    // ── the surfaces ──

    private static TrayMenuActions TrayActions(AppSettings s) => new()
    {
        Settings = () => s,
        ProfileNames = () => new[] { "Default", "Mining" },
        IsSuspended = () => true,
        DoNotDisturbOn = () => true,
        ThumbnailsHidden = () => true,
        ClickThroughOn = () => true,
        SecondaryHidden = () => false,
    };

    private static AppSettings TraySettings()
    {
        var s = new AppSettings
        {
            SuspendHotkey = "^Pause", LockPositionsHotkey = "^l", HideShowThumbnailsHotkey = "^h", ClickThroughHotkey = "^t",
            LastUsedProfile = "Default",
        };
        s.SecondaryThumbnails["Fixture Logi"] = new SecondaryThumbnailSettings { Enabled = 1 };
        return s;
    }

    [Fact]
    public void TheTrayMenu_ReadsWellInDaylight() => InDaylight(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        using var tray = new TrayMenu(TrayActions(TraySettings()));
        tray.Refresh();
        var problems = new List<string>();
        CheckMenu("tray-menu", tray.Strip, problems);
        CheckMenu("tray-profiles", tray.Find(TrayCommands.Profiles).DropDown, problems, point: false);
        CheckMenu("tray-secondary", tray.Find(TrayCommands.Secondary).DropDown, problems, point: false);
        NoProblems(problems);
    });

    [Fact]
    public void TheThumbnailMenu_ReadsWellInDaylight() => InDaylight(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var menu = new ThumbnailMenu(editLabel: () => { }, mute: _ => { }, audio: _ => { }, openSettings: () => { }, closeClient: () => { });
        using (menu)
        {
            // Frozen shows the destructive "End this frozen client" as well as "Close client"; the volume is not at its default.
            menu.Refresh(new ThumbnailMenuState("Fixture Pilot", "Jita", new DateTime(2026, 10, 8, 12, 30, 0), 80, new DateTime(2026, 10, 8, 12, 0, 0))
            { Frozen = true });
            var problems = new List<string>();
            CheckMenu("thumbnail-menu", menu.Strip, problems);
            CheckMenu("thumbnail-mute", ((Forms.ToolStripMenuItem)menu.Find(ThumbnailCommands.Mute)).DropDown, problems, point: false);
            NoProblems(problems);
        }
    });

    [Fact]
    public void TheHub_TheToasts_ThePicker_AndTheToastMenu_ReadWellInDaylight() => InDaylight(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var settings = new AppSettings();
        var problems = new List<string>();

        var hub = AlertHubVisuals.BuildHub();
        AlertHubVisuals.SetBadge(hub, 3);
        CheckWpf("hub", h.Lay(hub.Root), problems);

        foreach (var severity in new[] { "critical", "warning", "info" })
        {
            var colour = ThumbnailManager.ParseColor(AlertColours.Resolve(settings, "", severity));
            CheckWpf($"toast-{severity}", h.Lay(AlertHubVisuals.BuildToast("Fixture Alpha", "attack", colour, "Jita", soundHeld: severity == "critical")), problems);
        }

        var picker = new StackPanel { Orientation = Orientation.Horizontal, Children =
        {
            AlertHubVisuals.BuildPickerButton(AlertHubVisuals.Glyphs.Up, current: true),
            AlertHubVisuals.BuildPickerButton(AlertHubVisuals.Glyphs.Right, current: false),
            AlertHubVisuals.BuildPickerAction(AlertHubVisuals.Glyphs.DismissAll, "Dismiss all"),
        } };
        CheckWpf("picker", h.Lay(picker), problems);

        using var toastMenu = new ToastMenu("Fixture Alpha", "Under attack", () => { }, _ => { });
        CheckMenu("toast-menu", toastMenu.Strip, problems);
        NoProblems(problems);
    });

    [Fact]
    public void TheQuickSwitchWheel_ReadsWellInDaylight() => InDaylight(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var settings = new AppSettings();
        var names = new List<string> { "Fixture Alpha", "Fixture Bravo", "Fixture Charlie", "Fixture Delta", "Fixture Echo" };
        var wheel = h.Show(new QuickSwitchWheel());
        wheel.Populate(names, _ => "Jita", n => n switch
        {
            "Fixture Bravo" => (3, "critical"),
            "Fixture Charlie" => (2, "warning"),
            "Fixture Delta" => (1, "info"),
            _ => null,
        }, settings);
        var problems = new List<string>();
        CheckWpf("wheel", wheel, problems);
        // The badge sits on the player's own colour, with ink chosen for it: that pair is read from the card itself.
        foreach (var (text, colour, ink) in wheel.CardBadges.Where(b => b.Text.Length > 0))
            if (Ratio(colour, ink) < TextRatio) problems.Add($"wheel: the badge '{text}' {Hex(ink)} on {Hex(colour)} is {Ratio(colour, ink):F2} to 1");
        Assert.Equal(3, wheel.CardBadges.Count(b => b.Text.Length > 0));

        var edit = (Button)wheel.FindName("BtnEdit");
        edit.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        CheckWpf("wheel-edit", wheel, problems);
        NoProblems(problems);
    });

    [Fact]
    public void TheHotkeySheet_ReadsWellInDaylight() => InDaylight(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var rows = Enumerable.Range(1, 8).Select(i => new HotkeySheetRow("Action " + i, "Ctrl + F" + i)).ToList();
        var problems = new List<string>();
        CheckWpf("hotkey-sheet", h.Show(new HotkeySheetWindow(rows, new Rect(0, 0, 1400, 900))), problems);
        CheckWpf("hotkey-sheet-empty", h.Show(new HotkeySheetWindow(Array.Empty<HotkeySheetRow>(), new Rect(0, 0, 1400, 900))), problems);
        NoProblems(problems);
    });

    [Fact]
    public void TheCommandPalette_ReadsWellInDaylight() => InDaylight(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var entries = CommandPalette.Entries(new[] { "Fixture Alpha", "Fixture Bravo", "Fixture Charlie" },
            new Dictionary<string, string> { ["Fixture Charlie"] = "Logi" }, new[] { "Miners" }, new[] { "Roam" });
        var palette = h.Show(new CommandPaletteWindow(entries, _ => { }, null, () => true));
        var problems = new List<string>();
        Assert.True(palette.PlaceholderShown);
        CheckWpf("palette-empty", palette, problems);                 // the hint text and the full list, the first row picked
        palette.Query = "fixture";
        palette.UpdateLayout();
        Assert.False(palette.PlaceholderShown);
        CheckWpf("palette-typed", palette, problems);                 // typed text in the box
        palette.Query = "zzzzzz";
        palette.UpdateLayout();
        CheckWpf("palette-none", palette, problems);                  // "nothing found"
        NoProblems(problems);
    });

    [Fact]
    public void TheFleetBoard_ReadsWellInDaylight() => InDaylight(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var now = new DateTime(2026, 10, 20, 12, 0, 0, DateTimeKind.Utc);
        FleetBoardInput In(string name, string system, double cpu) => new(name, system, now.AddMinutes(-20), now.AddHours(-2),
            new ProcessMonitorService.ProcessStats(cpu, 1234, 0),
            new[] { AlertHistory.Entry(now.AddSeconds(-30), name, "attack", "critical", system, AlertOutcome.Shown) }, false);
        var inputs = new List<FleetBoardInput> { In("Fixture Alpha", "Jita", 5), In("Fixture Bravo", "Amarr", 50), In("Fixture Charlie", "Dodixie", 20) };
        using var culture = new CultureScope();
        var board = h.Show(new FleetBoardWindow(new FleetBoardActions { Inputs = () => inputs, NowUtc = () => now }));
        var problems = new List<string>();
        board.UpdateLayout();
        CheckWpf("fleet-board", board, problems);
        var grid = SurfaceHarness.Descendants(board).OfType<DataGrid>().Single();
        grid.SelectedIndex = 0;
        board.UpdateLayout();
        CheckWpf("fleet-board-selected", board, problems);            // the picked row's text on the picked row's fill
        inputs.Clear();
        board.Refresh();
        board.UpdateLayout();
        CheckWpf("fleet-board-empty", board, problems);
        NoProblems(problems);
    });

    private sealed class CultureScope : IDisposable
    {
        private readonly CultureInfo _before = CultureInfo.CurrentCulture;
        public CultureScope() => CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        public void Dispose() => CultureInfo.CurrentCulture = _before;
    }

    // ── the scenario: Windows light, the switch on, the player's own pick another look ──

    [Fact]
    public void WithTheFollowSwitchOn_AndWindowsLight_TheSurfacesDrawnInCodeTakeDaylight() => Sta.Run(() =>
    {
        var pick = UiStyles.Current;
        try
        {
            UiStyles.Set(UiStyles.Neon);
            UiStyles.FollowsWindowsTheme = true;
            WindowsAppTheme.IsLight = () => true;   // injected: nothing here reads or writes the registry
            UiStyles.Refresh();
            Assert.Same(UiStyles.Daylight, UiStyles.Effective);
            Assert.Same(UiStyles.Neon, UiStyles.Current);

            using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
            using var tray = new TrayMenu(TrayActions(TraySettings()));
            tray.Refresh();
            var problems = new List<string>();
            CheckMenuPixels("follow-tray-menu", tray.Strip, "daylight-follow-tray-menu", problems, out _, out _);

            var sheet = h.Show(new HotkeySheetWindow(new[] { new HotkeySheetRow("Pause hotkeys", "Ctrl + Pause") }, new Rect(0, 0, 1400, 900)));
            CheckWpf("follow-hotkey-sheet", sheet, problems);
            NoProblems(problems);

            // Windows goes dark: the player's own look comes back on the same surfaces.
            WindowsAppTheme.IsLight = () => false;
            UiStyles.Refresh();
            Assert.Same(UiStyles.Neon, UiStyles.Effective);
            using var bmp = MenuSnapshot.Render(tray.Strip);
            Assert.Equal((Color)UiStyles.Neon.Dictionary["Fx.Flyout"], Color.FromRgb(bmp.GetPixel(bmp.Width / 2, 1).R, bmp.GetPixel(bmp.Width / 2, 1).G, bmp.GetPixel(bmp.Width / 2, 1).B));
        }
        finally
        {
            WindowsAppTheme.IsLight = _isLight;
            UiStyles.FollowsWindowsTheme = false;
            UiStyles.Set(pick);
            UiStyles.Refresh();
        }
    });

    // ── the guards can fail ──

    [Fact]
    public void TheChecks_CanFail() => InDaylight(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        // A toast whose first line is drawn in the toast's own colour: the pair check names it.
        var toast = h.Lay(AlertHubVisuals.BuildToast("Fixture Alpha", "attack", Color.FromRgb(0xFF, 0x55, 0x55), "Jita"));
        var first = SurfaceHarness.Texts(toast).First(t => t.FontSize == 13);
        first.Foreground = new SolidColorBrush(Daylight("Fx.Flyout"));
        var problems = new List<string>();
        CheckWpf("bad-toast", toast, problems, saveSnapshot: false);
        Assert.Contains(problems, p => p.StartsWith("bad-toast: 'Fixture Alpha", StringComparison.Ordinal) && p.Contains("to 1"));

        // A blank frame is uniform, and a frame in another look's colours is not Daylight's.
        var blank = new Border { Width = 60, Height = 40, Background = new SolidColorBrush(Colors.Black) };
        blank.Measure(new Size(60, 40));
        blank.Arrange(new Rect(0, 0, 60, 40));
        Assert.True(Census(Snapshot.Render(blank)).Uniform);
        var wrong = new List<string>();
        CheckFrame("not-daylight", new Frame(false, Color.FromRgb(0x12, 0x34, 0x56), 3), wrong);
        Assert.Contains(wrong, p => p.Contains("none of Daylight's surfaces"));

        // An edge drawn in the colour of what lies on both sides of it cannot be seen.
        var bad = new Border { Width = 60, Height = 40, Background = new SolidColorBrush(Daylight("Fx.Flyout")), BorderBrush = new SolidColorBrush(Daylight("Fx.Flyout")), BorderThickness = new Thickness(1) };
        var page = new Border { Background = new SolidColorBrush(Daylight("Fx.Flyout")), Child = bad };
        page.Measure(new Size(60, 40));
        page.Arrange(new Rect(0, 0, 60, 40));
        var edges = new List<string>();
        CheckEdges("no-edge", page, edges, new List<string>());
        Assert.Single(edges);

        // A menu whose text colour is its flyout's colour: the pixel check names the row.
        var broken = new ResourceDictionary();
        broken.MergedDictionaries.Add(UiStyles.Daylight.Dictionary);
        broken["Fx.Text"] = Daylight("Fx.Flyout");
        var before = UiPalette.Current;
        try
        {
            UiPalette.Use(UiPalette.From(broken));
            using var menu = new Forms.ContextMenuStrip();
            FluentMenu.Style(menu, showIcons: false);
            menu.Items.Add(new Forms.ToolStripMenuItem("Settings"));
            var menuProblems = new List<string>();
            CheckMenuPixels("bad-menu", menu, "negative-bad-menu", menuProblems, out _, out _);
            Assert.Contains(menuProblems, p => p.StartsWith("bad-menu: 'Settings'", StringComparison.Ordinal));
        }
        finally { UiPalette.Use(before); }
    });

    // ── no literal colour is left in the files that draw these surfaces ──

    private static readonly string[] DrawnInCode =
    {
        "AlertHub.cs", "AlertHubVisuals.cs", "FluentMenu.cs", "TrayMenu.cs", "ThumbnailMenu.cs", "ToastMenu.cs",
        "QuickSwitchWheel.xaml.cs", "QuickSwitchWheel.xaml", "HotkeySheetWindow.cs", "CommandPaletteWindow.cs", "FleetBoardWindow.cs", "FleetBoardRows.cs", "NameBarWindow.cs", "NameBarPreview.cs",
    };

    private static readonly Regex Literal = new(
        @"\b(?:Brushes|Colors|SystemColors|SystemBrushes)\.\w+|(?<![.\w])Color\.(?!From)[A-Z]\w+|\bFrom(?:Argb|Rgb)\(|""#[0-9A-Fa-f]{3,8}""|=""(?:Transparent|White|Black|Gray)""|\b0x[0-9A-Fa-f]{6,8}\b");

    /// <summary>The literal colours that are left, with why each is not look-driven. The list may only shrink.</summary>
    private static readonly Dictionary<(string File, string Text), (int Count, string Why)> Known = new()
    {
        [("AlertHub.cs", "Brushes.Transparent")] = (3, "windows that take the mouse over nothing (hit testing)"),
        [("AlertHubVisuals.cs", "Colors.White")] = (2, "the badge's pulse: white only where it shows 2.5 to 1 on the look's badge, else the look's own ink (PulseTo)"),
        [("FluentMenu.cs", "FromArgb(")] = (1, "a tint matrix built from a look colour"),
        [("QuickSwitchWheel.xaml", "\"#01000000\"")] = (1, "the overlay's near-invisible fill that takes the mouse"),
        [("QuickSwitchWheel.xaml", "=\"Transparent\"")] = (1, "the wheel's window is see-through; its cards and header draw the surfaces"),
        [("QuickSwitchWheel.xaml.cs", "Brushes.Black")] = (1, "the alert badge's ink on the player's own severity colour, by contrast"),
        [("QuickSwitchWheel.xaml.cs", "Brushes.White")] = (1, "the alert badge's ink on the player's own severity colour, by contrast"),
    };

    [Fact]
    public void NoCodeDrawnSurface_HoldsALiteralColour()
    {
        var found = new Dictionary<(string, string), int>();
        foreach (var file in DrawnInCode)
        {
            var text = SourceText.Code("Views", file);
            text = Regex.Replace(text, "<!--.*?-->", "", RegexOptions.Singleline);
            foreach (var line in text.Split('\n'))
            {
                int comment = line.IndexOf("//", StringComparison.Ordinal);
                var code = comment >= 0 ? line[..comment] : line;
                foreach (Match m in Literal.Matches(code))
                    found[(file, m.Value)] = found.GetValueOrDefault((file, m.Value)) + 1;
            }
        }
        var problems = new List<string>();
        foreach (var (key, n) in found)
        {
            int allowed = Known.TryGetValue(key, out var k) ? k.Count : 0;
            if (n != allowed) problems.Add($"{key.Item1}: {n} x {key.Item2}, the list says {allowed}");
        }
        foreach (var key in Known.Keys.Where(k => !found.ContainsKey(k)))
            problems.Add($"{key.File}: no {key.Text} left: take it off the list");
        Assert.True(problems.Count == 0, string.Join(" | ", problems));
    }
}
