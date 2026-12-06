using System.Linq;
using System.Windows.Interop;
using EveMultiPreview.Interop;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #16: every hotkey of the current profile, by the name its card has, on a window over the thumbnails
/// that never takes the focus from the game.</summary>
public class HotkeySheetTests
{
    [Fact]
    public void TheRows_AreTheBoundKeys_ByTheirCardsNames()
    {
        var s = new AppSettings();
        var before = HotkeySheet.Rows(s, SettingsRegistry.Settings);
        Assert.All(before, r => Assert.False(string.IsNullOrWhiteSpace(r.Keys)));   // an unbound card is not a row
        s.DoNotDisturbHotkey = "^F11";
        var after = HotkeySheet.Rows(s, SettingsRegistry.Settings);
        Assert.Equal(before.Count + 1, after.Count);
        Assert.Contains(new HotkeySheetRow("L.S.alerts.sounds.dndHotkey", HotkeyText.ToDisplay("^F11")), after);   // outside a window a name is its key
    }

    [Fact]
    public void AGroupsKeys_AreOnTheSheet()
    {
        var s = new AppSettings();
        int before = HotkeySheet.Rows(s, SettingsRegistry.Settings).Count;
        s.HotkeyGroups["Miners"] = new HotkeyGroup { ForwardsHotkey = "F5" };
        var rows = HotkeySheet.Rows(s, SettingsRegistry.Settings);
        Assert.Equal(before + 1, rows.Count);
        Assert.Contains(rows, r => r.Keys == HotkeyText.ToDisplay("F5"));
    }

    [Fact]
    public void TheSheet_ShowsEveryRow_WithoutTakingTheFocus() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var window = new HotkeySheetWindow(new[] { new HotkeySheetRow("Pause hotkeys", "Ctrl + Pause"), new HotkeySheetRow("Lock positions", "Ctrl + L") });
        // The window's own settings, before the harness (which sets both itself) shows it.
        Assert.False(window.ShowActivated);
        Assert.False(window.ShowInTaskbar);
        var sheet = h.Show(window);
        try
        {
            Assert.False(sheet.IsActive);
            Assert.False(sheet.Topmost);   // never both WPF Topmost and SetWindowPos: it is born topmost by the style
            int ex = User32.GetWindowLong(new WindowInteropHelper(sheet).Handle, User32.GWL_EXSTYLE);
            Assert.NotEqual(0, ex & User32.WS_EX_NOACTIVATE);
            Assert.NotEqual(0, ex & User32.WS_EX_TOOLWINDOW);
            Assert.NotEqual(0, ex & User32.WS_EX_TOPMOST);
            foreach (var text in new[] { "Pause hotkeys", "Ctrl + Pause", "Lock positions", "Ctrl + L", TestStrings.English()["L.Sheet.Title"] })
                Assert.Contains(text, sheet.Texts);
        }
        finally { sheet.Close(); }
    });

    [Fact]
    public void ManyRows_AreCut_WithACountOfTheRest() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var rows = Enumerable.Range(0, HotkeySheet.MaxRows + 10).Select(i => new HotkeySheetRow("Action " + i, "F" + i)).ToList();
        var sheet = h.Show(new HotkeySheetWindow(rows));
        try
        {
            Assert.Contains("Action " + (HotkeySheet.MaxRows - 1), sheet.Texts);
            Assert.DoesNotContain("Action " + HotkeySheet.MaxRows, sheet.Texts);
            Assert.Contains(string.Format(TestStrings.English()["L.Sheet.More"], 10), sheet.Texts);
        }
        finally { sheet.Close(); }
    });

    [Fact]
    public void SixtyRows_StayInTheWorkArea_WithTheTitleAndTheFootInside() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var rows = Enumerable.Range(0, HotkeySheet.MaxRows).Select(i => new HotkeySheetRow("Action " + i, "F" + i)).ToList();
        var area = new System.Windows.Rect(0, 0, 1100, 700);   // handed in: the monitor it opens on, not the primary one
        var sheet = h.Show(new HotkeySheetWindow(rows, area));
        try
        {
            Assert.True(sheet.MaxHeight <= area.Height * 0.9 + 0.5, $"max height {sheet.MaxHeight} is not bound by the work area {area.Height}");   // a tall screen fits 60 rows unbound
            Assert.True(sheet.ActualHeight <= area.Height, $"window {sheet.ActualHeight} > work area {area.Height}");
            var content = (System.Windows.FrameworkElement)sheet.Content;
            foreach (var key in new[] { "L.Sheet.Title", "L.Sheet.Close" })
            {
                var text = SurfaceHarness.Texts(sheet).First(t => t.Text == TestStrings.English()[key]);
                var box = text.TransformToAncestor(content).TransformBounds(new System.Windows.Rect(text.RenderSize));
                Assert.True(box.Top >= -0.5 && box.Bottom <= content.ActualHeight + 0.5, key + " is outside the window");
            }
        }
        finally { sheet.Close(); }
    });

    [Fact]
    public void TheReRaise_RunsOnlyWhileShown_AndNeverActivates() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var calls = new System.Collections.Generic.List<(IntPtr After, uint Flags)>();
        var window = new HotkeySheetWindow(new[] { new HotkeySheetRow("Pause hotkeys", "Ctrl + Pause") }, null,
            (hwnd, after, flags) => { calls.Add((after, flags)); return true; });
        Assert.False(window.RaiseTimer.IsEnabled);                      // not before it shows
        Assert.Equal(TimeSpan.FromMilliseconds(250), window.RaiseTimer.Interval);
        var sheet = h.Show(window);
        try
        {
            Assert.True(sheet.RaiseTimer.IsEnabled);
            calls.Clear();
            sheet.ReRaise();                                            // what a tick does, without waiting for it
            var call = Assert.Single(calls);
            Assert.Equal(User32.HWND_TOPMOST, call.After);
            Assert.Equal(User32.SWP_NOACTIVATE, call.Flags & User32.SWP_NOACTIVATE);
            Assert.Equal(User32.SWP_NOMOVE | User32.SWP_NOSIZE | User32.SWP_NOACTIVATE, call.Flags);
        }
        finally { sheet.Close(); }
        Assert.False(sheet.RaiseTimer.IsEnabled);                       // stops when it closes
    });

    [Fact]
    public void ADismiss_StopsTheReRaise() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var sheet = new HotkeySheetWindow(Array.Empty<HotkeySheetRow>(), new System.Windows.Rect(0, 0, 800, 600))
        {
            WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -10000, Top = -10000,
        };
        sheet.Show();
        Assert.True(sheet.RaiseTimer.IsEnabled);
        sheet.Dismiss();
        Assert.False(sheet.RaiseTimer.IsEnabled);
    });

    [Fact]
    public void TheSheet_IsSizedFromTheWorkAreaItIsGiven_NotThePrimaryOne() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var small = new System.Windows.Rect(2000, 100, 640, 400);       // a second, small monitor
        var window = new HotkeySheetWindow(new[] { new HotkeySheetRow("Pause hotkeys", "Ctrl + Pause") }, small);
        Assert.Equal(400 * 0.9, window.MaxHeight, 3);
        Assert.Equal(640 * 0.9, window.MaxWidth, 3);
        Assert.InRange(window.Left, small.Left, small.Right);           // placed inside it before the harness moves it
        Assert.InRange(window.Top, small.Top, small.Bottom);
    });

    [Fact]
    public void NoRows_SaysWhereToSetThem_AndADismissClosesIt() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        // Shown by the test itself, off-screen, so the harness never closes a window Dismiss closed already.
        var sheet = new HotkeySheetWindow(Array.Empty<HotkeySheetRow>())
        {
            WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -10000, Top = -10000,
        };
        sheet.Show();
        Assert.Contains(TestStrings.English()["L.Sheet.None"], sheet.Texts);
        sheet.Dismiss();
        Assert.False(sheet.IsVisible);
        Assert.Equal(TimeSpan.FromSeconds(30), HotkeySheetWindow.Lasts);
    });

    [Fact]
    public void TheLookReachesIt()
    {
        Assert.Contains("HotkeySheetWindow.cs", LookScanTests.StyledViewFiles);
        Assert.Contains("UiStyles.Attach(this, StyledAs.Surface);", SourceText.Code("Views", "HotkeySheetWindow.cs"));
    }

    [Fact]
    public void TheWords_AreInNineLanguages() => NewKeys.InNineLanguages("L.Sheet.Title", "L.Sheet.None", "L.Sheet.More", "L.Sheet.Close");
}
