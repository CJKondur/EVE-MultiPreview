using System.Windows.Controls;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>A page always opens at its top (owner, 2026-10-09): leaving a page scrolled down doesn't carry that
/// scroll to the next page, however the next page is opened. Staying on a page keeps its place.</summary>
public class PageScrollTests
{
    private static ScrollViewer Scroll(ShellHarness h) => h.Shell.PageScroller;

    private static void ScrollToBottom(ShellHarness h)
    {
        Scroll(h).ScrollToEnd();
        h.Root.UpdateLayout();
        Assert.True(Scroll(h).VerticalOffset > 0, "the page should be long enough to scroll");
    }

    /// <summary>The next page must be long enough to have kept the old offset, or a passing test proves nothing.</summary>
    private static void AssertAtTop(ShellHarness h, double oldOffset)
    {
        var scroll = Scroll(h);
        Assert.True(scroll.ExtentHeight - scroll.ViewportHeight >= oldOffset, "the next page should be long enough to keep the old place");
        Assert.Equal(0, scroll.VerticalOffset);
    }

    [Fact]
    public void ASidebarPage_OpensAtItsTop() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        using var h = new ShellHarness(t.Service, ShellHarness.English());
        h.Open(AlertsPages.EventsId);
        Scroll(h).ScrollToVerticalOffset(400);
        h.Root.UpdateLayout();
        Assert.Equal(400, Scroll(h).VerticalOffset);
        h.Shell.Vm.Navigate(ClientsPages.HotkeysId);   // what a sidebar page button does
        h.Root.UpdateLayout();
        AssertAtTop(h, 400);
    });

    [Fact]
    public void HomeAndTheModeSwitch_OpenAtTheTop() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        using var h = new ShellHarness(t.Service, ShellHarness.English());
        h.Open(ClientsPages.HotkeysId);
        Scroll(h).ScrollToVerticalOffset(300);
        h.Root.UpdateLayout();
        h.Shell.Vm.HomeCommand.Execute(null);
        h.Root.UpdateLayout();
        AssertAtTop(h, 300);

        h.Open(ClientsPages.HotkeysId);
        Scroll(h).ScrollToVerticalOffset(300);
        h.Root.UpdateLayout();
        h.Shell.Vm.IsSimple = true;                    // the Simple/Advanced switch goes to Home
        h.Root.UpdateLayout();
        AssertAtTop(h, 300);
    });

    [Fact]
    public void StayingOnAPage_KeepsItsPlace() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        using var h = new ShellHarness(t.Service, ShellHarness.English());
        h.Open(ClientsPages.HotkeysId);
        ScrollToBottom(h);
        var offset = Scroll(h).VerticalOffset;
        h.Shell.Reload();                              // a profile switch re-reads the page it's on
        h.Root.UpdateLayout();
        Assert.Equal(offset, Scroll(h).VerticalOffset);
    });
}
