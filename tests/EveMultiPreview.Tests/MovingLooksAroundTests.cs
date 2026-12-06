using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using EveMultiPreview.Models;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;
using Color = System.Windows.Media.Color;
using W = System.Windows.Controls;

namespace EveMultiPreview.Tests;

/// <summary>UI styles spec §8 and §16, "every surface follows" (plan S4, Task 15): around the settings window, each of the
/// five looks of S4 is drawn as it says.</summary>
public class MovingLooksAroundTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();

    public static IEnumerable<object[]> Looks => MovingLooksTests.Looks;

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int val, int size);

    private static int Dwm(Window w, int attribute)
    {
        Assert.Equal(0, DwmGetWindowAttribute(new WindowInteropHelper(w).Handle, attribute, out int value, 4));
        return value;
    }

    /// <summary>Each look's caption, caption text and edge (Fx.CaptionColor, Fx.CaptionText, Fx.WindowBorder) and its corners,
    /// written out (Task 15 review: compared with its own dictionary, a wrong value in the dictionary passed). Spec §8.5:
    /// square corners for Capsule, Blueprint, Ink and Terminal, Windows' round ones for High contrast.</summary>
    public static readonly Dictionary<string, (uint Caption, uint Text, uint Edge, WindowCorners Corners)> Captions = new()
    {
        ["capsule"] = (0xFF0F1316, 0xFFDDE2E6, 0xFF3A444D, WindowCorners.Square),
        ["contrast"] = (0xFF000000, 0xFFFFFFFF, 0xFFFFFFFF, WindowCorners.Round),
        ["blueprint"] = (0xFF0F3168, 0xFFF2F7FF, 0xFF8FB4EA, WindowCorners.Square),
        ["ink"] = (0xFFFFFFFF, 0xFF111111, 0xFF111111, WindowCorners.Square),
        ["terminal"] = (0xFF171206, 0xFFB8861F, 0xFF3A2C0C, WindowCorners.Square),
    };

    /// <summary>Each look's menus, written out (spec §8.2): row height, corner radius, the checked item's mark, the font (a
    /// chain: the first family Windows has, M-7), and whether the bell is round. Invert for High contrast, Blueprint, Ink
    /// and Terminal; a bar for Capsule.</summary>
    public static readonly Dictionary<string, (double Row, double Radius, MenuCheck Check, string Font, bool HubRound)> Menus = new()
    {
        ["capsule"] = (26, 0, MenuCheck.Bar, "Barlow", false),
        ["contrast"] = (34, 4, MenuCheck.Invert, "Segoe UI", true),
        ["blueprint"] = (28, 0, MenuCheck.Invert, "Overpass", false),
        ["ink"] = (30, 0, MenuCheck.Invert, "Archivo", true),
        ["terminal"] = (24, 0, MenuCheck.Invert, "Cascadia Mono, Cascadia Code, Consolas", false),
    };

    /// <summary>Spec §8.5: the caption, its text, the edge and the corners are the look's; the caption buttons are dark on a
    /// light caption (Ink) and light on a dark one; no Mica.</summary>
    [Theory]
    [MemberData(nameof(Looks))]
    public void TheTitleBar_IsTheLooks(string id) => Sta.Run(() =>
    {
        var style = UiStyles.Find(id);
        var d = style.Dictionary;
        using var look = TestStyles.Use(style);
        var window = new Window
        {
            Left = -10000, Top = -10000, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false,
        };
        UiStyles.Attach(window);
        window.Show();
        try
        {
            ShellHarness.Pump(50);
            static int ColorRef(uint argb) => (int)(((argb >> 16) & 0xFF) | (argb & 0xFF00) | ((argb & 0xFF) << 16));
            var want = Captions[id];
            var set = TitleBar.Attributes(UiPalette.Current).ToDictionary(a => a.Attribute, a => a.Value);
            Assert.Equal(ColorRef(want.Caption), set[TitleBar.CaptionColour]);
            Assert.Equal(ColorRef(want.Text), set[TitleBar.TextColour]);
            Assert.Equal(ColorRef(want.Edge), set[TitleBar.BorderColour]);
            const int Square = 1;   // DWMWCP_DONOTROUND; a round look leaves Windows' own corners (0, not set)
            Assert.Equal(want.Corners == WindowCorners.Square ? Square : 0, set[TitleBar.CornerPreference]);
            Assert.Equal(id == "ink" ? 0 : 1, Dwm(window, TitleBar.DarkMode));
            if (Environment.OSVersion.Version.Build >= 22621) Assert.Equal(TitleBar.NoBackdrop, Dwm(window, TitleBar.Backdrop));
        }
        finally { window.Close(); }
    });

    /// <summary>Spec §8.2 and §8.3: the dialogs, the wheel, a new toast, the hub and the menus take the look's colours and
    /// shapes, and the surfaces its text colour.</summary>
    [Theory]
    [MemberData(nameof(Looks))]
    public void EverySurface_FollowsIntoTheLook(string id) => Sta.Run(() =>
    {
        var style = UiStyles.Find(id);
        var d = style.Dictionary;
        Color Of(string key) => (Color)d[key];
        using var h = new SurfaceHarness(ShellHarness.English(), style: style);
        var dialog = h.Show(new ChoiceDialog("T", "B", "Yes thing", "No thing"));
        Assert.Equal(Of("Fx.Bg"), ((SolidColorBrush)dialog.Background).Color);
        Assert.Same(d[typeof(W.Button)], dialog.FindResource(typeof(W.Button)));
        var wheel = h.Show(new QuickSwitchWheel());
        wheel.Populate(new List<string> { "Fixture Alpha" }, _ => "Jita");
        var card = SurfaceHarness.Descendants(wheel).OfType<W.Border>().First(b => b.Width == QuickSwitchLayout.CardWidth);
        Assert.Equal(Of("Fx.CardColor"), ((SolidColorBrush)card.Background).Color);
        Assert.Equal(Of("Fx.Text"), ((SolidColorBrush)wheel.Foreground).Color);
        var toast = h.Lay(AlertHubVisuals.BuildToast("Fixture Alpha", "attack", Color.FromRgb(0xFF, 0x55, 0x55), "Jita"));
        Assert.Equal(Of("Fx.Flyout"), ((SolidColorBrush)toast.Background).Color);
        Assert.Equal((CornerRadius)d["Fx.FlyoutRadius"], ((W.Border)toast).CornerRadius);
        var hub = new AlertHub(new AppSettings());
        try { Assert.Equal(Of("Fx.Flyout"), ((SolidColorBrush)hub.Parts.Bell.Background).Color); }
        finally { hub.Dispose(); }
        var palette = UiPalette.Current;
        Assert.Equal(Menus[id], (palette.MenuRowHeight, palette.MenuRadius, palette.MenuCheck, palette.MenuFont, palette.HubRound));
        Assert.Equal(Of("Fx.Flyout"), FluentPalette.Color("Fx.Flyout"));
    });

    /// <summary>High contrast inverts the pointed row (filled in the text colour): the tray's white icon bitmaps must not
    /// vanish on it. The menu is drawn to a bitmap, never shown.</summary>
    [Fact]
    public void HighContrast_APointedRowsIcon_StandsOutFromItsInvertedFill() => Sta.Run(() =>
    {
        var before = UiPalette.Current;
        try
        {
            UiPalette.Use(UiPalette.From(UiStyles.Find("contrast").Dictionary));
            using var menu = new System.Windows.Forms.ContextMenuStrip();
            FluentMenu.Style(menu, showIcons: true);
            using var white = new System.Drawing.Bitmap(16, 16);
            using (var g = System.Drawing.Graphics.FromImage(white)) g.Clear(System.Drawing.Color.White);
            var pointed = new System.Windows.Forms.ToolStripMenuItem("Settings", white);
            menu.Items.Add(pointed);
            menu.PerformLayout();
            pointed.Select();
            Assert.True(pointed.Selected);
            using var bmp = MenuSnapshot.Render(menu, "tray-pointed-icon-contrast");
            var fill = bmp.GetPixel(pointed.Bounds.Left + menu.LogicalToDeviceUnits(8), pointed.Bounds.Top + 3);
            int left = pointed.Bounds.Left + menu.LogicalToDeviceUnits(8), right = left + menu.LogicalToDeviceUnits(FluentMenu.IconColumn);
            bool seen = false;   // any pixel of the icon column that is not the fill
            for (int y = pointed.Bounds.Top + 3; y < pointed.Bounds.Bottom - 3 && !seen; y++)
                for (int x = left; x < right && !seen; x++) seen = bmp.GetPixel(x, y).ToArgb() != fill.ToArgb();
            Assert.True(seen, "the icon is drawn in the fill's own colour");
        }
        finally { UiPalette.Use(before); }
    });

    /// <summary>A menu row's icon, an opaque magenta square (no look's colour), in each case: how many of the icon column's
    /// pixels are magenta and how many are <paramref name="tint"/> (within 1 a channel). The menu is drawn to a bitmap, never shown.</summary>
    private static (int Own, int Tinted) IconPixels(string id, bool pointed, bool isChecked, bool enabled, System.Drawing.Color tint)
    {
        var before = UiPalette.Current;
        try
        {
            UiPalette.Use(UiPalette.From(UiStyles.Find(id).Dictionary));
            using var menu = new System.Windows.Forms.ContextMenuStrip();
            FluentMenu.Style(menu, showIcons: true);
            using var magenta = new System.Drawing.Bitmap(16, 16);
            using (var g = System.Drawing.Graphics.FromImage(magenta)) g.Clear(System.Drawing.Color.Magenta);
            var item = new System.Windows.Forms.ToolStripMenuItem("Lock positions", magenta) { Checked = isChecked, Enabled = enabled };
            var other = new System.Windows.Forms.ToolStripMenuItem("Settings");
            menu.Items.AddRange(new System.Windows.Forms.ToolStripItem[] { item, other });
            menu.PerformLayout();
            (pointed ? item : other).Select();
            using var bmp = MenuSnapshot.Render(menu);
            int left = item.Bounds.Left, right = left + menu.LogicalToDeviceUnits(FluentMenu.IconColumn + 8), own = 0, tinted = 0;
            for (int y = item.Bounds.Top + 2; y < item.Bounds.Bottom - 2; y++)
                for (int x = left; x < right; x++)
                {
                    var c = bmp.GetPixel(x, y);
                    if (c.ToArgb() == System.Drawing.Color.Magenta.ToArgb()) own++;
                    else if (!tint.IsEmpty && Math.Abs(c.R - tint.R) <= 1 && Math.Abs(c.G - tint.G) <= 1 && Math.Abs(c.B - tint.B) <= 1) tinted++;   // GDI+'s float matrix may round by 1
                }
            return (own, tinted);
        }
        finally { UiPalette.Use(before); }
    }

    public static IEnumerable<object[]> InvertLooks => new[] { "contrast", "blueprint", "ink", "terminal" }.Select(id => new object[] { id });

    /// <summary>Task 15 review: on a row an Invert look inverts, the icon takes exactly that row's text colour: the pointed
    /// row's page colour (Fx.Bg); High contrast's accent-filled checked row, Fx.OnAccent. Blueprint, Ink and Terminal tick a
    /// checked row instead of filling it (final wave I-1), so its icon keeps its colours, as a disabled row's does (no
    /// tint), and a look that does not invert (Capsule) never tints.</summary>
    [Theory]
    [MemberData(nameof(InvertLooks))]
    public void AnInvertedRowsIcon_TakesExactlyTheRowsTextColour(string id) => Sta.Run(() =>
    {
        var d = UiStyles.Find(id).Dictionary;
        System.Drawing.Color Of(string key) { var c = (Color)d[key]; return System.Drawing.Color.FromArgb(c.R, c.G, c.B); }
        int area = 16 * 16 / 2;   // at least half the icon's 16 px square

        var pointed = IconPixels(id, pointed: true, isChecked: false, enabled: true, Of("Fx.Bg"));
        Assert.True(pointed.Own == 0 && pointed.Tinted >= area, $"{id}, pointed: {pointed.Own} own, {pointed.Tinted} in Fx.Bg");

        var pointedChecked = IconPixels(id, pointed: true, isChecked: true, enabled: true, Of("Fx.Bg"));
        Assert.True(pointedChecked.Own == 0 && pointedChecked.Tinted >= area, $"{id}, pointed and checked: {pointedChecked.Own} own, {pointedChecked.Tinted} in Fx.Bg");

        var checkedRow = IconPixels(id, pointed: false, isChecked: true, enabled: true, Of("Fx.OnAccent"));
        if (id == "contrast")
            Assert.True(checkedRow.Own == 0 && checkedRow.Tinted >= area, $"{id}, checked: {checkedRow.Own} own, {checkedRow.Tinted} in Fx.OnAccent");
        else
            Assert.True(checkedRow.Own >= area, $"{id}, checked (ticked, not filled): only {checkedRow.Own} of the icon's own pixels");

        // A disabled row is never inverted: its icon is drawn as WinForms draws a disabled image (grey), never tinted.
        if (Of("Fx.Bg").ToArgb() != Of("Fx.Flyout").ToArgb())
        {
            var disabled = IconPixels(id, pointed: true, isChecked: false, enabled: false, Of("Fx.Bg"));
            Assert.True(disabled.Tinted < 8, $"{id}, disabled: {disabled.Tinted} pixels in Fx.Bg");
        }
    });

    [Fact]
    public void ALookThatDoesNotInvert_KeepsTheIconsColours() => Sta.Run(() =>
    {
        foreach (var (pointed, isChecked) in new[] { (true, false), (false, true), (true, true) })
        {
            var px = IconPixels("capsule", pointed, isChecked, enabled: true, System.Drawing.Color.Empty);
            Assert.True(px.Own >= 16 * 16 / 2, $"capsule, pointed {pointed}, checked {isChecked}: only {px.Own} of the icon's own pixels");
        }
    });
}
