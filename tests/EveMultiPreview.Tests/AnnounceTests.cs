using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>Plan 8, fix round A: the one way to tell a screen reader that a live region changed. Setting
/// AutomationProperties.LiveSetting alone announces nothing: the element's automation peer has to raise
/// LiveRegionChanged. The event itself can't be seen from inside the process, so what is checked here is what can be:
/// the peer is there afterwards, nothing throws for an element that is on no screen or in no window, and the call is
/// the one WPF asks for.
///
/// A2-9: a UI Automation client may well be listening to the test process (on some PCs one starts when a test opens
/// a real drop-down), and WPF then makes the peers of every window on screen by itself. "No peer yet" is therefore
/// only ever asked here of an element that stands in no window: no client can reach one, so that holds on every PC.</summary>
public class AnnounceTests
{
    [Fact]
    public void Changed_MakesThePeerItRaisesTheEventOn_AndThrowsNothingOffScreen() => Sta.Run(() =>
    {
        var text = new TextBlock { Text = "Saved." };
        AutomationProperties.SetLiveSetting(text, AutomationLiveSetting.Polite);
        Assert.Null(UIElementAutomationPeer.FromElement(text));              // in no window: nobody but this test can have asked for it

        Announce.Changed(text);                                              // in no window at all

        var peer = UIElementAutomationPeer.FromElement(text);
        Assert.NotNull(peer);
        Assert.Equal(AutomationLiveSetting.Polite, peer!.GetLiveSetting());
        Announce.Changed(text);                                              // again: the same peer, no second one
        Assert.Same(peer, UIElementAutomationPeer.FromElement(text));

        var window = new Window
        {
            Left = -10000, Top = -10000, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false,
            Width = 200, Height = 100, Content = text,
        };
        try
        {
            window.Show();                                                   // off-screen, never activated
            Announce.Changed(text);
            text.Visibility = Visibility.Collapsed;
            Announce.Changed(text);                                          // a collapsed element: still nothing thrown
        }
        finally { window.Close(); }
        Announce.Changed(text);                                              // and after its window closed
    });

    [Fact]
    public void Changed_DoesNothingForAnElementThatHasNoPeer_OrNoElement() => Sta.Run(() =>
    {
        var bare = new Border();                                             // WPF makes no automation peer for a plain border
        Assert.Null(UIElementAutomationPeer.CreatePeerForElement(bare));
        Announce.Changed(bare);                                              // nothing to raise, nothing thrown
        Assert.Null(UIElementAutomationPeer.FromElement(bare));
        Announce.Changed(null);
    });

    /// <summary>The event is LiveRegionChanged, raised on the element's own peer: the one a screen reader acts on.</summary>
    [Fact]
    public void Changed_RaisesLiveRegionChanged_OnTheElementsOwnPeer()
    {
        var code = File.ReadAllText(RepoPaths.File("Views", "Announce.cs"));
        Assert.Contains("UIElementAutomationPeer.FromElement(element) ?? UIElementAutomationPeer.CreatePeerForElement(element)", code);
        Assert.Contains("RaiseAutomationEvent(AutomationEvents.LiveRegionChanged)", code);
    }
}
