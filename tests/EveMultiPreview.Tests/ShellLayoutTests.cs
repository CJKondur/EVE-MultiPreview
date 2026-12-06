using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>Owner requests, 2026-10-09: the scroll bar sits beside the cards, not over their right edge, and the
/// settings don't run into the bottom edge of the window.</summary>
public class ShellLayoutTests
{
    private static ScrollViewer Scroll(ShellHarness h) => h.Shell.PageScroller;
    private static ItemsControl Sections(ShellHarness h) => h.Shell.SectionList;

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var deeper in Descendants<T>(child)) yield return deeper;
        }
    }

    private static Rect In(FrameworkElement element, FrameworkElement root) =>
        element.TransformToAncestor(root).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));

    [Fact]
    public void TheScrollBar_SitsBesideTheCards_NotOverThem() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        using var h = new ShellHarness(t.Service, ShellHarness.English());
        h.Open(AlertsPages.EventsId);
        h.Root.UpdateLayout();
        var scroll = Scroll(h);
        Assert.True(scroll.ExtentHeight > scroll.ViewportHeight, "the page should be long enough to show the scroll bar");
        var bar = (System.Windows.Controls.Primitives.ScrollBar)scroll.Template.FindName("PART_VerticalScrollBar", scroll);   // its own bar, not a list's inside a card
        Assert.True(bar.IsVisible, "the scroll bar should be showing");

        var cards = In(Sections(h), h.Root);
        Assert.True(In(bar, h.Root).Left >= cards.Right, $"the scroll bar (left {In(bar, h.Root).Left}) overlaps the cards (right {cards.Right})");

        // The cards still end where the page header ends (the "?" button), so the column reads as one block.
        var help = Descendants<ToggleButton>(h.Root).Single(b => Equals(b.Content, "?"));
        Assert.Equal(In(help, h.Root).Right, cards.Right, 1);
    });

    /// <summary>Classic's scroll bar takes its own column (WPF's own, 17 px): the cards end where it begins, with no
    /// margin under it and none past it.</summary>
    [Fact]
    public void InClassic_TheScrollBar_TakesItsColumnBesideTheCards() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        using var h = new ShellHarness(t.Service, ShellHarness.English(), style: EveMultiPreview.SettingsUi.UiStyles.Classic);
        h.Open(AlertsPages.EventsId);
        h.Root.UpdateLayout();
        var scroll = Scroll(h);
        var bar = (System.Windows.Controls.Primitives.ScrollBar)scroll.Template.FindName("PART_VerticalScrollBar", scroll);
        Assert.True(bar.IsVisible, "the scroll bar should be showing");
        var cards = In(Sections(h), h.Root);
        Assert.True(In(bar, h.Root).Left >= cards.Right - 0.5, $"the scroll bar (left {In(bar, h.Root).Left}) overlaps the cards (right {cards.Right})");
        Assert.Equal(In(scroll, h.Root).Right, In(bar, h.Root).Right, 1);
    });

    [Fact]
    public void TheSettings_StopShortOfTheWindowsBottomEdge() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        using var h = new ShellHarness(t.Service, ShellHarness.English());
        h.Open(AlertsPages.EventsId);
        h.Root.UpdateLayout();
        var scroll = Scroll(h);

        // A strip of window below the scrolling area, like the one above the page title.
        Assert.True(h.Root.ActualHeight - In(scroll, h.Root).Bottom >= 12, "the scrolling area should stop short of the window's bottom edge");

        // And room after the last card when scrolled to the end.
        Assert.True(scroll.ExtentHeight - Sections(h).ActualHeight >= 24, "the last card should have space below it");
    });
}
