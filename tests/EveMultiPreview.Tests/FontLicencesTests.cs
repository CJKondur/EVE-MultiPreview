using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using EveMultiPreview.SettingsUi;
using W = System.Windows.Controls;

namespace EveMultiPreview.Tests;

/// <summary>UI styles spec §11.1 (plan S3, Task 11): App settings › About › Fonts lists the eleven typefaces the looks
/// carry, each with its copyright and its licence's text; the help page and the README name them.</summary>
public class FontLicencesTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();

    [Fact]
    public void About_ListsEachTypeface_WithItsCopyright_AndShowsItsLicence() => Sta.Run(() =>
    {
        using var h = new ShellHarness(_t.Service, ShellHarness.English());
        h.Open("app.about");
        var editor = SurfaceHarness.Descendants(h.Shell.SectionList).OfType<FontLicencesEditor>().Single();
        var texts = SurfaceHarness.Descendants(editor).OfType<W.TextBlock>().Where(t => t.IsVisible).Select(t => t.Text).ToList();
        Assert.All(BundledFonts.All, f => Assert.Contains(f.Name, texts));
        Assert.All(BundledFonts.All, f => Assert.Contains(f.Copyright, texts));
        var boxes = SurfaceHarness.Descendants(editor).OfType<W.TextBox>().ToList();
        Assert.Equal(11, boxes.Count);
        Assert.All(boxes, b => Assert.False(b.IsVisible));
        var show = SurfaceHarness.Descendants(editor).OfType<W.Button>().First();
        show.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        h.Root.UpdateLayout();
        Assert.True(boxes[0].IsVisible);
        Assert.Contains("SIL OPEN FONT LICENSE Version 1.1", boxes[0].Text);
        Assert.True(boxes[0].IsReadOnly);
        Assert.Equal(BundledFonts.All[0].Name, AutomationProperties.GetName(boxes[0]));
        show.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        h.Root.UpdateLayout();
        Assert.False(boxes[0].IsVisible);
    });

    /// <summary>S3F-m14: a screen reader hears whose licence each button shows ("Barlow: Show the licence", eleven names,
    /// not one name eleven times), and whether it is open (expand and collapse), as the words on the button change.</summary>
    [Fact]
    public void EachButton_SaysWhoseLicence_AndWhetherItIsOpen() => Sta.Run(() =>
    {
        using var h = new ShellHarness(_t.Service, ShellHarness.English());
        h.Open("app.about");
        var editor = SurfaceHarness.Descendants(h.Shell.SectionList).OfType<FontLicencesEditor>().Single();
        var buttons = SurfaceHarness.Descendants(editor).OfType<FontLicencesEditor.DisclosureButton>().ToList();
        Assert.Equal(11, buttons.Count);
        var names = buttons.Select(AutomationProperties.GetName).ToList();
        Assert.Equal(11, names.Distinct().Count());
        Assert.All(BundledFonts.All.Zip(names), p => Assert.StartsWith(p.First.Name + ": ", p.Second));
        var peer = System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(buttons[0])!;
        var expand = (System.Windows.Automation.Provider.IExpandCollapseProvider)peer.GetPattern(System.Windows.Automation.Peers.PatternInterface.ExpandCollapse);
        Assert.Equal(ExpandCollapseState.Collapsed, expand.ExpandCollapseState);
        string closed = names[0];
        expand.Expand();
        ShellHarness.Pump(100);
        Assert.Equal(ExpandCollapseState.Expanded, expand.ExpandCollapseState);
        Assert.NotEqual(closed, AutomationProperties.GetName(buttons[0]));          // "Hide", in the words shown
        Assert.StartsWith(BundledFonts.All[0].Name + ": ", AutomationProperties.GetName(buttons[0]));
        expand.Collapse();
        ShellHarness.Pump(100);
        Assert.Equal(ExpandCollapseState.Collapsed, expand.ExpandCollapseState);
        Assert.Equal(closed, AutomationProperties.GetName(buttons[0]));
    });

    /// <summary>The help names the page's new topic; the README names the eleven families and their licence.</summary>
    [Fact]
    public void TheHelpAndTheReadme_NameTheTypefaces()
    {
        Assert.Contains(AppPages.Help, t => t.PageId == "app.about" && t.SettingIds.Contains(FontLicencesEditor.ItemId));
        var readme = File.ReadAllText(RepoPaths.File("README.md"));
        Assert.All(BundledFonts.All, f => Assert.Contains(f.Name, readme));
        Assert.Contains("SIL Open Font License 1.1", readme);
    }
}
