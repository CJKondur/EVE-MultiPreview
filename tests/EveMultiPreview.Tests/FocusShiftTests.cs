using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using EveMultiPreview.SettingsUi;
using Point = System.Windows.Point;
using W = System.Windows.Controls;

namespace EveMultiPreview.Tests;

/// <summary>Plan S5 (S4's LEFT list): a text box's text does not move when it takes the keyboard's focus, in any look (a
/// thicker focus edge gives its room back from the padding).</summary>
public class FocusShiftTests : IDisposable
{
    private readonly TestSettings _t = new();
    private readonly TempDir _eve = new();
    public void Dispose() { _t.Dispose(); _eve.Dispose(); }

    public static IEnumerable<object[]> Looks => UiStyles.All.Select(s => new object[] { s.Id });

    /// <summary>Looks whose text box is not this plan's to change, with the reason. Empty unless Step 4 measured one.</summary>
    public static readonly Dictionary<string, string> Gaps = new(StringComparer.Ordinal)
    {
    };

    [Theory]
    [MemberData(nameof(Looks))]
    public void AFocusedTextBox_KeepsItsTextWhereItWas(string id) => Sta.Run(() =>
    {
        ShellHarness.ShowEverything(_t.Service.Settings, _eve.Path, _t.Service.ConfigDirectory);
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), style: UiStyles.Find(id));
        h.Open("alerts.sounds", pumpMs: 300);
        var boxes = SurfaceHarness.Descendants(h.Root).OfType<W.TextBox>().Where(b => b.IsVisible && b.IsEnabled && b.Focusable).ToList();
        Assert.NotEmpty(boxes);
        // The shell's search box, where the page shows it: Blueprint grows it outward while focused (Task 9 review: it must be
        // among the boxes measured, not skipped).
        var search = SurfaceHarness.Descendants(h.Root).OfType<SearchBox>().Where(b => b.IsVisible)
            .Select(b => (W.TextBox)b.FindName("Box")).FirstOrDefault();
        var moved = new List<string>();
        var unmeasured = new List<string>();
        var measured = new HashSet<W.TextBox>();
        foreach (var box in boxes)
        {
            string name = Loc.GetNameKey(box) ?? box.Name;
            if (box.Template?.FindName("PART_ContentHost", box) is not FrameworkElement host) { unmeasured.Add(name); continue; }
            box.BringIntoView();
            h.Root.UpdateLayout();
            var rest = host.TranslatePoint(new Point(0, 0), h.Root);
            var size = box.DesiredSize;   // what the box asks of its row: its neighbours move if it changes
            Keyboard.Focus(box);
            if (!box.IsKeyboardFocused) continue;
            measured.Add(box);
            h.Root.UpdateLayout();
            var withFocus = host.TranslatePoint(new Point(0, 0), h.Root);
            var focusedSize = box.DesiredSize;
            Keyboard.ClearFocus();
            h.Root.UpdateLayout();
            if ((rest - withFocus).Length > 0.01) moved.Add($"{name}: {rest} -> {withFocus}");
            if (Math.Abs(size.Width - focusedSize.Width) > 0.01 || Math.Abs(size.Height - focusedSize.Height) > 0.01)
                moved.Add($"{name}: asks {size} at rest, {focusedSize} focused (its neighbours move)");
        }
        Assert.True(measured.Count > 0, "no box took the keyboard's focus in the off-screen window (a locked session?): nothing was checked");
        Assert.True(unmeasured.Count == 0, $"{id}: boxes without a PART_ContentHost, not measured: {string.Join(" | ", unmeasured)}");
        if (id == UiStyles.Blueprint.Id) Assert.NotNull(search);   // the look whose search box has a focus fix of its own
        if (search != null) Assert.True(measured.Contains(search), $"{id}: the search box was not measured");
        if (Gaps.ContainsKey(id)) return;
        Assert.True(moved.Count == 0, $"{id}: a focused box moves its text: {string.Join(" | ", moved)}");
    });

    /// <summary>Blueprint grows its focused search box 1 px outward: the results under it keep their edge and width (Task 9
    /// review: they were 2 px wider and 1 px further left while the box held the keyboard).</summary>
    [Fact]
    public void Blueprint_TheSearchResults_DoNotMoveWithTheFocusedBox() => Sta.Run(() =>
    {
        ShellHarness.ShowEverything(_t.Service.Settings, _eve.Path, _t.Service.ConfigDirectory);
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), style: UiStyles.Blueprint);
        h.Open("alerts.sounds", pumpMs: 300);
        var search = SurfaceHarness.Descendants(h.Root).OfType<SearchBox>().Single(b => b.IsVisible);
        var box = (W.TextBox)search.FindName("Box");
        var popup = (System.Windows.Controls.Primitives.Popup)search.FindName("ResultsPopup");
        var under = (FrameworkElement)popup.PlacementTarget;
        (Point, double) Where() => (under.TranslatePoint(new Point(0, under.ActualHeight), h.Root), popup.Width);
        var rest = Where();
        Keyboard.Focus(box);
        Assert.True(box.IsKeyboardFocused, "the search box took no keyboard focus (a locked session?): nothing was checked");
        h.Root.UpdateLayout();
        Assert.NotEqual(0, box.Margin.Left);   // Blueprint's focused box did grow outward: the case this test is about
        var focused = Where();
        Keyboard.ClearFocus();
        Assert.Equal(rest, focused);
    });
}
