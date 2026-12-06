using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;
using CornerRadius = System.Windows.CornerRadius;
using Bitmap = System.Drawing.Bitmap;
using DrawingColor = System.Drawing.Color;
using Style = System.Windows.Style;
using WpfColor = System.Windows.Media.Color;

namespace EveMultiPreview.Tests;

/// <summary>Plan 4 Task 1: the Phase 2 tokens, the palette that hands them to the surfaces around the settings window, and
/// the Fluent menu look shared by the tray and thumbnail menus.</summary>
public class FluentMenuTests
{
    [Fact]
    public void Theme_DefinesThePhase2Tokens() => Sta.Run(() =>
    {
        var t = UiStyles.Windows11.Dictionary;
        Assert.Equal(WpfColor.FromRgb(0x2C, 0x2C, 0x2C), (WpfColor)t["Fx.Flyout"]);
        Assert.Equal(WpfColor.FromRgb(0x45, 0x45, 0x45), (WpfColor)t["Fx.FlyoutBorder"]);
        Assert.Equal(WpfColor.FromRgb(0xD0, 0xD0, 0xD0), (WpfColor)t["Fx.Icon"]);
        Assert.Equal(WpfColor.FromRgb(0x78, 0x78, 0x78), (WpfColor)t["Fx.TextDisabled"]);
        Assert.Equal(WpfColor.FromRgb(0x5A, 0x5A, 0x5A), (WpfColor)t["Fx.ControlEdge"]);
        Assert.Equal(WpfColor.FromRgb(0x2F, 0x3A, 0x42), (WpfColor)t["Fx.AccentSoft"]);
        Assert.Equal(WpfColor.FromRgb(0x00, 0x20, 0x2F), (WpfColor)t["Fx.OnAccent"]);
        Assert.Equal(WpfColor.FromRgb(0xFF, 0x6B, 0x57), (WpfColor)t["Fx.AlertBadge"]);
        Assert.Equal(WpfColor.FromRgb(0x2A, 0x0A, 0x05), (WpfColor)t["Fx.OnAlertBadge"]);
        Assert.Equal(new CornerRadius(8), (CornerRadius)t["Fx.FlyoutRadius"]);
        Assert.IsType<Style>(UiStyles.Base["Fx.PrimaryButton"]);
        Assert.IsType<Style>(UiStyles.Base["Fx.QuietButton"]);
    });

    [Fact]
    public void Palette_HandsOutTheThemesColours() => Sta.Run(() =>
    {
        Assert.Equal(WpfColor.FromRgb(0x2C, 0x2C, 0x2C), FluentPalette.Color("Fx.Flyout"));
        Assert.Equal(FluentPalette.Color("Fx.CardColor"), FluentPalette.Color("Fx.CardBrush"));   // a brush key gives its colour
        Assert.Equal(DrawingColor.FromArgb(0x4C, 0xC2, 0xFF).ToArgb(), FluentPalette.Drawing("Fx.Accent").ToArgb());
        Assert.True(FluentPalette.Brush("Fx.AccentBrush").IsFrozen);
        Assert.Throws<KeyNotFoundException>(() => FluentPalette.Color("Fx.NoSuchToken"));
    });

    /// <summary>Every Sta.Run is a new thread, as the app's menus (UI thread) and tests are: the palette is read once and
    /// then serves colour values, never objects tied to the thread that first read the theme.</summary>
    [Fact]
    public void Palette_ServesAnyThread()
    {
        WpfColor first = default, second = default;
        Sta.Run(() => first = FluentPalette.Brush("Fx.FlyoutBrush").Color);
        Sta.Run(() => second = FluentPalette.Brush("Fx.FlyoutBrush").Color);
        Assert.Equal(first, second);
    }

    [Fact]
    public void Menu_PaintsTheReferenceLook() => Sta.Run(() =>
    {
        using var menu = new ContextMenuStrip();
        FluentMenu.Style(menu, showIcons: true);
        var plain = new ToolStripMenuItem("Settings");
        FluentMenu.SetGlyph(plain, FluentMenu.Glyphs.Settings);
        var check = new ToolStripMenuItem("Pause hotkeys") { Checked = true, ShortcutKeyDisplayString = "Ctrl + Pause" };
        FluentMenu.SetGlyph(check, FluentMenu.Glyphs.Pause);
        var off = new ToolStripMenuItem("Snap to slots") { Enabled = false };
        var close = new ToolStripMenuItem("Close all EVE clients…");
        FluentMenu.SetGlyph(close, FluentMenu.Glyphs.Close);
        FluentMenu.MarkDestructive(close);
        menu.Items.AddRange(new ToolStripItem[] { plain, check, new ToolStripSeparator(), off, close });

        using var bmp = MenuSnapshot.Render(menu, "fluent-menu-sample");

        Assert.Equal(FluentPalette.Drawing("Fx.Flyout").ToArgb(), bmp.GetPixel(bmp.Width / 2, 1).ToArgb());
        Assert.Equal(FluentPalette.Drawing("Fx.FlyoutBorder").ToArgb(), bmp.GetPixel(0, bmp.Height / 2).ToArgb());
        // The checked row's accent bar: 3 px wide, 4 px in from the left edge.
        var bar = bmp.GetPixel(menu.LogicalToDeviceUnits(4) + 1, check.Bounds.Top + check.Bounds.Height / 2);
        Assert.Equal(FluentPalette.Drawing("Fx.Accent").ToArgb(), bar.ToArgb());
        int row = menu.LogicalToDeviceUnits(FluentMenu.RowHeight);
        Assert.InRange(check.Bounds.Height, row - 2, row + 2);
        Assert.NotNull(plain.Image);
        Assert.Null(off.Image);
        Assert.True(FluentMenu.IsDestructive(close));
        Assert.False(FluentMenu.IsDestructive(plain));
    });

    [Fact]
    public void Glyphs_DrawInTheIconFont()
    {
        Assert.Contains(FluentMenu.IconFontName, new[] { "Segoe Fluent Icons", "Segoe MDL2 Assets" });
        using var bmp = FluentMenu.GlyphImage(FluentMenu.Glyphs.Settings, DrawingColor.White, 28, 16);
        int Alpha(int x0, int x1) => Enumerable.Range(x0, x1 - x0).SelectMany(x => Enumerable.Range(0, 16).Select(y => (int)bmp.GetPixel(x, y).A)).Max();
        Assert.True(Alpha(12, 28) > 128);   // the icon, 12 px in
        Assert.Equal(0, Alpha(0, 10));      // room for a checked row's accent bar
    }

    [Fact]
    public void Glyphs_AreSharedBetweenItemsWithTheSameLook() => Sta.Run(() =>
    {
        using var menu = new ContextMenuStrip();
        FluentMenu.Style(menu, showIcons: true);
        var a = new ToolStripMenuItem("A");
        var b = new ToolStripMenuItem("B");
        var c = new ToolStripMenuItem("C");
        FluentMenu.SetGlyph(a, FluentMenu.Glyphs.Settings);
        FluentMenu.SetGlyph(b, FluentMenu.Glyphs.Settings);
        FluentMenu.SetGlyph(c, FluentMenu.Glyphs.Settings);
        FluentMenu.MarkDestructive(c);
        menu.Items.AddRange(new ToolStripItem[] { a, b, c });
        Assert.Same(a.Image, b.Image);
        Assert.NotSame(a.Image, c.Image);   // another colour
    });

    /// <summary>A palette like Windows 11's with other "around" values (spec §6.1): rows, radius, check mark, font.</summary>
    private static UiPalette Around(double rowHeight, MenuCheck check, string font)
    {
        var style = new Windows11Style();
        style["Fx.Menu.RowHeight"] = rowHeight;
        style["Fx.Menu.Check"] = check;
        style["Fx.Menu.Font"] = font;
        return UiPalette.From(style);
    }

    private static Bitmap CheckedMenu(out ToolStripMenuItem check, out ContextMenuStrip menu)
    {
        menu = new ContextMenuStrip();
        FluentMenu.Style(menu, showIcons: true);
        check = new ToolStripMenuItem("Pause hotkeys") { Checked = true };
        menu.Items.AddRange(new ToolStripItem[] { new ToolStripMenuItem("Settings"), check });
        return MenuSnapshot.Render(menu);
    }

    /// <summary>Spec §8.2: the menus read the row height, the check mark and the font from the palette, which is replaced
    /// as a whole.</summary>
    [Fact]
    public void Menus_ReadRowsMarkAndFont_FromThePalette() => Sta.Run(() =>
    {
        var windows11 = UiPalette.Current;
        try
        {
            UiPalette.Use(Around(24, MenuCheck.Invert, "Consolas"));
            using var bmp = CheckedMenu(out var check, out var menu);
            using (menu)
            {
                Assert.InRange(check.Bounds.Height, menu.LogicalToDeviceUnits(24) - 2, menu.LogicalToDeviceUnits(24) + 2);
                Assert.Equal("Consolas", menu.Font.Name);
                // Inverted: the checked row is filled with the accent, under its text.
                var inside = bmp.GetPixel(menu.LogicalToDeviceUnits(12), check.Bounds.Top + 2);
                Assert.Equal(FluentPalette.Drawing("Fx.Accent").ToArgb(), inside.ToArgb());
            }
            UiPalette.Use(Around(32, MenuCheck.Tick, "Segoe UI"));
            using var ticked = CheckedMenu(out check, out menu);
            using (menu)
            {
                // A tick, not the accent bar: the bar's column (4 px in) holds the accent over 16 px of a 32 px row; a
                // tick's thin, smoothed strokes hold it in a few pixels at most.
                int x = menu.LogicalToDeviceUnits(4) + 1, accent = FluentPalette.Drawing("Fx.Accent").ToArgb();
                int run = Enumerable.Range(check.Bounds.Top, check.Bounds.Height).Count(y => ticked.GetPixel(x, y).ToArgb() == accent);
                Assert.True(run < menu.LogicalToDeviceUnits(8), $"{run} accent pixels in the bar's column: the bar is drawn");
            }
        }
        finally { UiPalette.Use(windows11); }
    });

    /// <summary>A menu styled before the palette changed takes the new font when it is restyled (Task 17 does it on a
    /// change of look).</summary>
    [Fact]
    public void Restyle_GivesAStyledMenuThePalettesFont() => Sta.Run(() =>
    {
        var windows11 = UiPalette.Current;
        using var menu = new ContextMenuStrip();
        FluentMenu.Style(menu, showIcons: false);
        try
        {
            UiPalette.Use(Around(32, MenuCheck.Bar, "Consolas"));
            FluentMenu.Restyle();
            Assert.Equal("Consolas", menu.Font.Name);
        }
        finally
        {
            UiPalette.Use(windows11);
            FluentMenu.Restyle();
        }
        Assert.Equal("Segoe UI", menu.Font.Name);
    });

    /// <summary>Final review M-1: a carried family Windows refused once leaves that menu in Segoe UI, and is not kept so: the
    /// next menu draws in the family. (Overpass Mono is no look's menu font, so no other test has these menus keep it.)</summary>
    [Fact]
    public void AFamilyRefusedOnce_GivesSegoeUiOnce_ThenTheFamily() => Sta.Run(() =>
    {
        const string family = "Overpass Mono";
        var windows11 = UiPalette.Current;
        int loads = 0;
        BundledFonts.Forget(family);
        BundledFonts.Loading = name =>
        {
            if (name == family && loads++ == 0) throw new System.Runtime.InteropServices.ExternalException("Fixture: a transient GDI+ failure");
        };
        try
        {
            UiPalette.Use(Around(32, MenuCheck.Bar, family));
            using var first = new ContextMenuStrip();
            FluentMenu.Style(first, showIcons: false);
            Assert.Equal("Segoe UI", first.Font.Name);
            using var second = new ContextMenuStrip();
            FluentMenu.Style(second, showIcons: false);
            Assert.True(second.Font.Name == family, $"the second menu is in {second.Font.Name}; Windows' last refusal: {BundledFonts.LastRefusal}");
        }
        finally
        {
            BundledFonts.Loading = null;
            FluentMenu.ForgetMenuFont(family);       // no cached menu font outlives a later BundledFonts.Forget
            UiPalette.Use(windows11);
        }
    });

    /// <summary>Final review M-7: a look's menu font is a chain; the menus take its first family Windows has (Terminal's
    /// "Cascadia Mono, Cascadia Code, Consolas" is Consolas on a PC without Cascadia), and Segoe UI when Windows has none,
    /// never GDI+'s own substitute (Microsoft Sans Serif).</summary>
    [Fact]
    public void AMenuFontChain_TakesTheFirstFamilyWindowsHas_ElseSegoeUi() => Sta.Run(() =>
    {
        var windows11 = UiPalette.Current;
        try
        {
            UiPalette.Use(Around(32, MenuCheck.Bar, "Fixture No Such Family, Consolas"));
            using (var menu = new ContextMenuStrip())
            {
                FluentMenu.Style(menu, showIcons: false);
                Assert.Equal("Consolas", menu.Font.Name);
            }
            UiPalette.Use(Around(32, MenuCheck.Bar, "Fixture No Such Family"));
            using (var menu = new ContextMenuStrip())
            {
                FluentMenu.Style(menu, showIcons: false);
                Assert.Equal("Segoe UI", menu.Font.Name);
            }
            Assert.EndsWith(", Consolas", (string)UiStyles.Terminal.Dictionary["Fx.Menu.Font"]);
        }
        finally { UiPalette.Use(windows11); }
    });

    [Fact]
    public void ThePalette_IsWindows11s_UntilReplaced_AndAnyThreadReadsIt()
    {
        UiPalette? first = null, second = null;
        Sta.Run(() => first = UiPalette.Current);
        Sta.Run(() => second = UiPalette.Current);
        Assert.Same(first, second);
        Assert.Equal(32, first!.MenuRowHeight);
        Assert.Equal(MenuCheck.Bar, first.MenuCheck);
        Assert.True(first.HubRound);
        Assert.Equal(WindowCorners.Round, first.Corners);
        Assert.Throws<KeyNotFoundException>(() => first.Colour("Fx.NoSuchToken"));
    }

    private sealed class CountingItem : ToolStripMenuItem
    {
        public int ImageSets;
        public CountingItem(string text) : base(text) { }
        public override System.Drawing.Image? Image { get => base.Image; set { ImageSets++; base.Image = value; } }
    }

    [Fact]
    public void Style_TwiceIsTheSameAsOnce() => Sta.Run(() =>
    {
        int ImageSets(int stylings)
        {
            using var menu = new ContextMenuStrip();
            for (int i = 0; i < stylings; i++) FluentMenu.Style(menu, showIcons: true);
            var item = new CountingItem("A");
            FluentMenu.SetGlyph(item, FluentMenu.Glyphs.Settings);
            menu.Items.Add(item);
            return item.ImageSets;
        }
        int once = ImageSets(1);
        Assert.True(once > 0);
        Assert.Equal(once, ImageSets(2));   // a stacked ItemAdded handler would set the image again
        using var m = new ContextMenuStrip();
        FluentMenu.Style(m, showIcons: true);
        var renderer = m.Renderer;
        FluentMenu.Style(m, showIcons: true);
        Assert.Same(renderer, m.Renderer);
    });

    /// <summary>S1F-m5: only the volume slider's host takes the flyout colour as its back colour; any other control a menu
    /// might host keeps its own.</summary>
    [Fact]
    public void OnlyTheVolumeSlidersHost_TakesTheFlyoutBackColour() => Sta.Run(() =>
    {
        using var menu = new ContextMenuStrip();
        FluentMenu.Style(menu, showIcons: false);
        using var panel = new Panel { BackColor = DrawingColor.Red };
        using var slider = new TrackBar { BackColor = DrawingColor.Red };
        menu.Items.Add(new ToolStripControlHost(panel));
        menu.Items.Add(new ToolStripControlHost(slider));
        Assert.Equal(DrawingColor.Red, panel.BackColor);
        Assert.Equal(FluentPalette.Drawing("Fx.Flyout"), slider.BackColor);
    });

    /// <summary>S1F-m5: a menu whose thread has ended is left alone by a change of look (its owner is the Thread itself, not
    /// a ManagedThreadId, which the runtime may hand to a later thread). A thread id cannot be forced to repeat, so this
    /// holds the outcome, not the recycling.</summary>
    [Fact]
    public void Restyle_LeavesAMenuWhoseThreadHasEnded_Alone()
    {
        ContextMenuStrip? menu = null;
        Sta.Run(() =>
        {
            menu = new ContextMenuStrip();
            FluentMenu.Style(menu, showIcons: false);
        });
        var windows11 = UiPalette.Current;
        Sta.Run(() =>
        {
            try
            {
                UiPalette.Use(Around(32, MenuCheck.Bar, "Consolas"));
                FluentMenu.Restyle();
                Assert.Equal("Segoe UI", menu!.Font.Name);
            }
            finally { UiPalette.Use(windows11); }
        });
    }
}
