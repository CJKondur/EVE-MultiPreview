using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;
using Rectangle = System.Drawing.Rectangle;

namespace EveMultiPreview.Tests;

/// <summary>Plan S5, from S4's re-review: the WinForms menus (tray, thumbnail) take their look's font when they open, and
/// the four looks that invert a pointed row keep a checked row's tick off its icon.</summary>
public class MenuTickAndFontTests
{
    /// <summary>IDEAS P103: a menu styled while Windows refused the look's carried family (once, at start-up) took Segoe UI;
    /// the next time it opens it takes the family, which BundledFonts loads on that later call.</summary>
    [Fact]
    public void AMenuStyledWhileItsFamilyWasRefused_TakesItWhenItNextOpens() => Sta.Run(() =>
    {
        const string family = "Saira Condensed";   // no look's menu font: no other test's menu holds it
        var before = UiPalette.Current;
        int loads = 0;
        BundledFonts.Forget(family);
        FluentMenu.ForgetMenuFont(family);
        BundledFonts.Loading = name =>
        {
            if (name == family && loads++ == 0) throw new System.Runtime.InteropServices.ExternalException("Fixture: a transient GDI+ failure");
        };
        try
        {
            var style = new Windows11Style();
            style["Fx.Menu.Font"] = family;
            UiPalette.Use(UiPalette.From(style));
            using var menu = new ContextMenuStrip();
            FluentMenu.Style(menu, showIcons: false);
            Assert.Equal("Segoe UI", menu.Font.Name);   // styled while Windows refused the family
            typeof(ToolStripDropDown).GetMethod("OnOpening", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(menu, new object[] { new CancelEventArgs() });
            Assert.True(menu.Font.Name == family, $"the menu opened in {menu.Font.Name}; Windows' last refusal: {BundledFonts.LastRefusal}");
        }
        finally
        {
            BundledFonts.Loading = null;
            UiPalette.Use(before);
            FluentMenu.ForgetMenuFont(family);   // the shared cache as this test found it (Task 2 review)
            BundledFonts.Forget(family);
        }
    });

    /// <summary>Final review M-4: while Windows keeps refusing the look's carried family, each open of a menu asks for it
    /// again, and BundledFonts' bound holds: many opens load the family's files at most Tries times, not once an open
    /// (every right-click while the owner plays).</summary>
    [Fact]
    public void AFamilyAlwaysRefused_IsLoadedABoundedNumberOfTimes_HoweverOftenTheMenuOpens() => Sta.Run(() =>
    {
        const string family = "Saira Condensed";
        var before = UiPalette.Current;
        int loads = 0;
        BundledFonts.Forget(family);
        FluentMenu.ForgetMenuFont(family);
        BundledFonts.Loading = name =>
        {
            if (name != family) return;
            loads++;
            throw new System.Runtime.InteropServices.ExternalException("Fixture: GDI+ refuses");
        };
        try
        {
            var style = new Windows11Style();
            style["Fx.Menu.Font"] = family;
            UiPalette.Use(UiPalette.From(style));
            using var menu = new ContextMenuStrip();
            FluentMenu.Style(menu, showIcons: false);
            var opening = typeof(ToolStripDropDown).GetMethod("OnOpening", BindingFlags.Instance | BindingFlags.NonPublic)!;
            for (int i = 0; i < 20; i++) opening.Invoke(menu, new object[] { new CancelEventArgs() });
            Assert.Equal("Segoe UI", menu.Font.Name);
            Assert.True(loads >= 1 && loads <= BundledFonts.Tries, $"{loads} loads of the family's files for 21 asks");
        }
        finally
        {
            BundledFonts.Loading = null;
            UiPalette.Use(before);
            FluentMenu.ForgetMenuFont(family);
            BundledFonts.Forget(family);
        }
    });

    /// <summary>S4 re-review: in a menu with icons, the tick of a pointed checked row (High contrast, Blueprint, Ink,
    /// Terminal) stays left of the icon: the row with the tick and the same row without it differ nowhere inside the
    /// icon's 16 px, and somewhere left of it. The box and the bound are this PC's pixels (the menu's own LogicalToDeviceUnits):
    /// WinForms scales by the system DPI in a process that is not per-monitor aware, as the test host, and a control's DPI
    /// cannot be faked there; 125 and 150 % are on the owner's checklist.</summary>
    [Theory]
    [InlineData("contrast")]
    [InlineData("blueprint")]
    [InlineData("ink")]
    [InlineData("terminal")]
    public void APointedCheckedRowsTick_StaysOutOfItsIcon(string id) => Sta.Run(() =>
    {
        int dpi = 96;
        Func<int, int> Px = logical => logical;
        var before = UiPalette.Current;
        try
        {
            UiPalette.Use(UiPalette.From(UiStyles.Find(id).Dictionary));
            System.Drawing.Bitmap Row(bool isChecked, out Rectangle bounds)
            {
                using var menu = new ContextMenuStrip();
                FluentMenu.Style(menu, showIcons: true);
                var item = new ToolStripMenuItem("Lock positions") { Checked = isChecked };
                FluentMenu.SetGlyph(item, FluentMenu.Glyphs.Lock);
                menu.Items.Add(item);
                menu.PerformLayout();
                item.Select();
                var bitmap = MenuSnapshot.Render(menu);
                dpi = menu.DeviceDpi;
                Px = menu.LogicalToDeviceUnits;
                bounds = item.Bounds;
                return bitmap;
            }
            using var plain = Row(false, out var r);
            using var ticked = Row(true, out _);
            int mid = r.Top + r.Height / 2;
            var fill = plain.GetPixel(r.Left + 6, mid);   // the inverted row's fill, left of everything on it
            int iconLeft = Enumerable.Range(r.Left + 6, r.Width - 6)
                .First(x => Enumerable.Range(r.Top + 2, r.Height - 4).Any(y => plain.GetPixel(x, y).ToArgb() != fill.ToArgb()));
            var inIcon = (from y in Enumerable.Range(r.Top, r.Height)
                          from x in Enumerable.Range(iconLeft, Px(16))
                          where plain.GetPixel(x, y).ToArgb() != ticked.GetPixel(x, y).ToArgb()
                          select $"{x - r.Left},{y - r.Top}").ToList();
            Assert.True(inIcon.Count == 0, $"{id}: the tick covers the icon at {string.Join(" ", inIcon.Take(8))}");
            var tickColumns = (from y in Enumerable.Range(r.Top, r.Height) from x in Enumerable.Range(r.Left, iconLeft - r.Left)
                               where plain.GetPixel(x, y).ToArgb() != ticked.GetPixel(x, y).ToArgb() select x - r.Left).ToList();
            Assert.True(tickColumns.Any(), $"{id}: no tick left of the icon");
            // The tick is small: it stays inside the 8 px box at the row's left (4 px inset), not the 16 px box of a row with no icon.
            Assert.True(tickColumns.Max() <= Px(12) + 1, $"{id} at {dpi} dpi: the tick reaches column {tickColumns.Max()}, past the 8 px box (4..12, {Px(12)} here)");
        }
        finally { UiPalette.Use(before); }
    });
}
