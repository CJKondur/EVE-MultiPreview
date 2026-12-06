using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P99 (plan S5): a screen reader can go from heading to heading. In every look the page's title is the one
/// first-level heading and each section the page shows is a second-level heading, once; nothing else is a heading (the
/// gallery's miniatures, Carbon's decorative "// " and the label of Terminal's pages box are not).</summary>
public class HeadingsTests : IDisposable
{
    private readonly TestSettings _t = new();
    private readonly TempDir _eve = new();
    public void Dispose() { _t.Dispose(); _eve.Dispose(); }

    public static IEnumerable<object[]> LooksAndPages =>
        from s in UiStyles.All from p in new[] { "alerts.sounds", "app.look" } select new object[] { s.Id, p };

    /// <summary>Every peer under <paramref name="peer"/>, as a screen reader walks the tree. WPF caches a peer's children and
    /// refreshes the list only for a window a UIA client wrapped; a test window nobody wrapped can keep a list made while
    /// the page was half built (S5 final review I-1: the last section went missing whenever a UIA client listened during
    /// the whole suite), so each list is read afresh.</summary>
    private static IEnumerable<AutomationPeer> Walk(AutomationPeer peer)
    {
        yield return peer;
        peer.ResetChildrenCache();
        foreach (var child in peer.GetChildren() ?? new List<AutomationPeer>())
            foreach (var p in Walk(child)) yield return p;
    }

    [Theory]
    [MemberData(nameof(LooksAndPages))]
    public void ThePageTitle_IsTheOneFirstLevelHeading_AndEachShownSection_ASecond(string id, string page) => Sta.Run(() =>
    {
        ShellHarness.ShowEverything(_t.Service.Settings, _eve.Path, _t.Service.ConfigDirectory);
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), style: UiStyles.Find(id));
        h.Open(page, pumpMs: 300);
        ShellHarness.WaitForEveryMiniature(h.Root);
        var english = ShellHarness.English();
        var peers = Walk(UIElementAutomationPeer.CreatePeerForElement(h.Shell)!).ToList();
        // A peer a reader is not given (neither a control nor a content element, as DecorativeText's) is no heading either:
        // Carbon's "// " carries Fx.SectionTitle's Level2 and only DecorativeText's peer drops it (Task 5 review F1).
        var hidden = peers.Where(p => p is UIElementAutomationPeer { Owner.IsVisible: true } && !p.IsControlElement() && !p.IsContentElement()
                                      && p.GetHeadingLevel() != AutomationHeadingLevel.None)
            .Select(p => p.GetName()).ToList();
        Assert.True(hidden.Count == 0, $"{id}, {page}: headings a reader is not given [{string.Join(" | ", hidden)}]");
        var headings = peers
            .Where(p => p.IsControlElement() || p.IsContentElement())
            .Select(p => (Level: p.GetHeadingLevel(), Name: p.GetName()))
            .Where(x => x.Level != AutomationHeadingLevel.None).ToList();
        var first = headings.Where(x => x.Level == AutomationHeadingLevel.Level1).Select(x => x.Name).ToList();
        Assert.True(first.Count == 1 && string.Equals(first[0], english["L.S.Page." + page], StringComparison.OrdinalIgnoreCase),
            $"{id}, {page}: first-level headings [{string.Join(" | ", first)}]");
        var sections = h.Shell.Vm.Current!.Sections.Where(s => s.IsVisible).ToList();
        var shown = sections.Select(s => english[s.TitleKey]).ToList();
        // By count, not membership (Task 5 review F3): each shown section is one second-level heading, and nothing more.
        var extra = headings.Where(x => x.Level == AutomationHeadingLevel.Level2).Select(x => x.Name).ToList();
        var missing = new List<string>();
        foreach (var title in shown)
        {
            int at = extra.FindIndex(n => string.Equals(n, title, StringComparison.OrdinalIgnoreCase));
            if (at < 0) missing.Add(title);
            else extra.RemoveAt(at);
        }
        Assert.True(missing.Count == 0 && extra.Count == 0,
            $"{id}, {page}: sections that are no heading [{string.Join(" | ", missing)}]; headings that are no section [{string.Join(" | ", extra)}]");
        Assert.DoesNotContain(headings, x => x.Level > AutomationHeadingLevel.Level2);

        // Without the peer tree's caches (I-1): each shown section's title is drawn once, outside the miniatures, and its
        // own peer is a second-level heading. If the walk above misses a title this finds, the peer tree is wrong.
        foreach (var s in sections)
        {
            var titles = SurfaceHarness.Descendants(h.Root).OfType<System.Windows.Controls.TextBlock>()
                .Where(t => Loc.GetKey(t) == s.TitleKey && t.IsVisible && !InAMiniature(t)).ToList();
            Assert.True(titles.Count == 1, $"{id}, {page}: {titles.Count} shown titles of {s.TitleKey}");
            Assert.Equal(AutomationHeadingLevel.Level2, UIElementAutomationPeer.CreatePeerForElement(titles[0])!.GetHeadingLevel());
        }
    });

    private static bool InAMiniature(DependencyObject node)
    {
        for (var n = node; n != null; n = System.Windows.Media.VisualTreeHelper.GetParent(n))
            if (n is PreviewHost) return true;
        return false;
    }
}
