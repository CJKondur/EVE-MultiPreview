using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using EveMultiPreview.SettingsUi;
using Control = System.Windows.Controls.Control;
using ListViewItem = System.Windows.Controls.ListViewItem;
using RadioButton = System.Windows.Controls.RadioButton;
using TextBox = System.Windows.Controls.TextBox;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #51 (Plan 31): the Tab key through every page of the settings window. Real keyboard navigation
/// (<c>MoveFocus(Next)</c> on the element that has the keyboard), not a read of the tree: each page's controls are
/// visited in reading order (the order they are laid out in, a column after a column where a page has columns), none is
/// skipped, and Tab leaves the page for the rest of the window and comes round again (no trap). A session that gives an
/// off-screen window no keyboard focus skips these tests with the reason ([KeyboardFact]).</summary>
public class SettingsTabOrderTests : IDisposable
{
    private readonly TestSettings _t = new();
    private readonly TempDir _eve = new();
    public void Dispose() { _t.Dispose(); _eve.Dispose(); }

    [KeyboardFact]
    public void EveryPage_TabVisitsItsControlsInReadingOrder_AndComesBackRound() => Sta.Run(() =>
    {
        ShellHarness.ShowEverything(_t.Service.Settings, _eve.Path, _t.Service.ConfigDirectory);
        using var h = new ShellHarness(_t.Service, ShellHarness.English());
        var problems = new List<string>();
        int visited = 0;
        foreach (var id in SettingsRegistry.Pages.Select(p => p.Id).Append(CharacterPage.IdFor("Logi")))
        {
            h.Open(id);
            var walk = TabWalk.Run(h.Shell);
            visited += walk.Visited;
            problems.AddRange(walk.Problems.Select(p => id + ": " + p));
        }
        Assert.True(visited >= 300, $"only {visited} tab stops were walked");
        Assert.True(problems.Count == 0, string.Join(" | ", problems));
    });

    /// <summary>Clients › Groups, with three groups: Tab goes from a group's name to its own Delete, and on into the same card
    /// (its colour, its keys), never from the name to the next group's name. The name and Delete carry a TabIndex so the name
    /// reads first even though Delete is laid out first; a TabIndex orders the whole Tab group it is in, so without a group
    /// of their own all the names come first, then all the Deletes, then the rest (found by review, 6c17849). The generic walk
    /// cannot see it: the names and the controls they jump over share no column.</summary>
    [KeyboardFact]
    public void TheGroupsPage_EachNameIsFollowedByItsOwnDelete_ThenByItsOwnCard() => Sta.Run(() =>
    {
        var s = _t.Service.Settings;
        foreach (var n in new[] { "Fixture Group A", "Fixture Group B", "Fixture Group C" })
            s.ThumbnailGroups.Add(new EveMultiPreview.Models.ThumbnailGroup { Name = n, Color = "#00CC00", Members = { "Fixture Alpha" } });
        using var h = new ShellHarness(_t.Service, ShellHarness.English());
        h.Open("clients.groups");
        var names = SurfaceHarness.Descendants(h.Shell.SectionList).OfType<TextBox>().Where(t => t.Text.StartsWith("Fixture Group", StringComparison.Ordinal)).ToList();
        Assert.Equal(3, names.Count);

        // Tab from the first name through the page, with the keyboard's own navigation.
        names[0].Focus();
        Assert.Same(names[0], Keyboard.FocusedElement);
        var order = new List<object> { names[0] };
        for (int step = 0; step < 100; step++)
        {
            ((UIElement)Keyboard.FocusedElement).MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            if (Keyboard.FocusedElement is not { } next || order.Contains(next)) break;
            order.Add(next);
        }

        static bool Inside(object e, DependencyObject card)
        {
            for (var n = e as DependencyObject; n != null; n = VisualTreeHelper.GetParent(n)) if (n == card) return true;
            return false;
        }
        // A group's card: the widest ancestor of its name that holds no other group's name.
        DependencyObject CardOf(TextBox name)
        {
            DependencyObject card = name;
            for (var n = VisualTreeHelper.GetParent(name); n != null; n = VisualTreeHelper.GetParent(n))
            {
                if (names.Count(other => Inside(other, n)) > 1) break;
                card = n;
            }
            return card;
        }
        foreach (var name in names)
        {
            int at = order.IndexOf(name);
            Assert.True(at >= 0 && at + 2 < order.Count, "Tab never reaches " + name.Text + " and a control after it");
            var delete = ((DockPanel)name.Parent).Children.OfType<System.Windows.Controls.Button>().Single();
            var card = CardOf(name);
            Assert.True(order[at + 1] == delete, $"After '{name.Text}' Tab goes to {Describe(order[at + 1])}, not to its own Delete");
            Assert.True(Inside(order[at + 2], card) && order[at + 2] is not TextBox, $"After Delete of '{name.Text}' Tab goes to {Describe(order[at + 2])}, outside its card");
        }
    });

    private static string Describe(object e) => e is TextBox t ? "the name box '" + t.Text + "'" : e.GetType().Name;

    /// <summary>The walk can fail. On the real window: a container that keeps Tab inside it (a trap) is reported. On a small
    /// window of its own: so are controls that Tab visits upwards, and one that Tab never reaches. Without this, a walk that
    /// finds nothing could just be a walk that finds nothing.</summary>
    [KeyboardFact]
    public void TheWalk_ReportsATrap_AJump_AndAControlNoTabReaches() => Sta.Run(() =>
    {
        ShellHarness.ShowEverything(_t.Service.Settings, _eve.Path, _t.Service.ConfigDirectory);
        using (var h = new ShellHarness(_t.Service, ShellHarness.English()))
        {
            h.Open("tools.stats");
            Assert.Empty(TabWalk.Run(h.Shell).Problems);
            KeyboardNavigation.SetTabNavigation(h.Shell.SectionList, KeyboardNavigationMode.Cycle);   // the page's sections keep Tab in themselves
            Assert.Contains(TabWalk.Run(h.Shell).Problems, p => p.Contains("loops", StringComparison.Ordinal));
            h.Shell.SectionList.ClearValue(KeyboardNavigation.TabNavigationProperty);
            Assert.Empty(TabWalk.Run(h.Shell).Problems);
        }

        // Three buttons in a column, and one outside the page, in a window off the screen.
        var column = new StackPanel();
        var (one, two, three) = (new System.Windows.Controls.Button { Content = "One" }, new System.Windows.Controls.Button { Content = "Two" }, new System.Windows.Controls.Button { Content = "Three" });
        column.Children.Add(one);
        column.Children.Add(two);
        column.Children.Add(three);
        var scroller = new ScrollViewer { Content = column };
        var after = new System.Windows.Controls.Button { Content = "After" };
        var root = new DockPanel();
        DockPanel.SetDock(after, Dock.Bottom);
        root.Children.Add(after);
        root.Children.Add(scroller);
        var window = new Window
        {
            Content = root, Width = 300, Height = 300, Left = -10000, Top = -10000,
            WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false,
        };
        try
        {
            window.Show();
            window.UpdateLayout();
            Assert.Empty(TabWalk.Run(scroller, column, window).Problems);   // as laid out, they read one, two, three

            KeyboardNavigation.SetTabIndex(two, 3);                          // one, three, two: Tab goes up from three to two
            Assert.Contains(TabWalk.Run(scroller, column, window).Problems, p => p.Contains("jumps back", StringComparison.Ordinal));
            KeyboardNavigation.SetTabIndex(two, 2);
            KeyboardNavigation.SetTabIndex(one, 1);
            KeyboardNavigation.SetTabIndex(three, 3);
            Assert.Empty(TabWalk.Run(scroller, column, window).Problems);   // in order again

            KeyboardNavigation.SetTabNavigation(column, KeyboardNavigationMode.Once);   // Tab lands on one control and passes the rest
            Assert.Contains(TabWalk.Run(scroller, column, window).Problems, p => p.Contains("never reaches", StringComparison.Ordinal));
        }
        finally { window.Close(); }
    });

    /// <summary>The geometry rule on its own: a step along a row to the left, or up a column, is a jump; a step to another
    /// column (a page with columns reads one after the other) or down is not.</summary>
    [Theory]
    [InlineData(10, 100, 100, 20, 200, 100, 100, 20, false)]   // right along the row
    [InlineData(200, 100, 100, 20, 10, 100, 100, 20, true)]    // left along the row
    [InlineData(10, 100, 100, 20, 10, 130, 100, 20, false)]    // down the column
    [InlineData(10, 130, 100, 20, 10, 100, 100, 20, true)]     // up the column
    [InlineData(10, 400, 100, 20, 300, 100, 100, 20, false)]   // up, into the next column
    [InlineData(124, 741, 60, 22, 157, 736, 60, 22, false)]    // same row, a few pixels higher
    public void AStepBackwards_IsAJump(double ax, double ay, double aw, double ah, double bx, double by, double bw, double bh, bool jump) =>
        Assert.Equal(jump, TabWalk.IsBackwards(new Rect(ax, ay, aw, ah), new Rect(bx, by, bw, bh)));
}

/// <summary>Tab through the page that is open in a settings window, with the keyboard's own navigation.</summary>
public static class TabWalk
{
    public sealed record Result(int Visited, IReadOnlyList<string> Problems);

    /// <summary>The page's controls that can have the keyboard, in the order they are laid out in the tree.</summary>
    public static IReadOnlyList<Control> Stops(ScrollViewer page) =>
        Tree(page).OfType<Control>().Where(c => c.IsTabStop && c.Focusable && c.IsVisible && c.IsEnabled).ToList();

    /// <summary>A control a Tab does not visit by design: a row of a list (the arrow keys move between the rows), a radio
    /// button (Tab lands on the chosen one of its group), a look gallery (one tab stop for all its cards), a look
    /// card's miniature (a picture), a part of another control's template.</summary>
    private static bool NoTabStop(Control c) =>
        c is ListBoxItem or ListViewItem or RadioButton || c.TemplatedParent is Control || Under<PreviewHost>(c) || Under<LookGallery>(c);

    public static Result Run(SettingsShell shell) => Run(shell.PageScroller, shell.SectionList, shell);

    /// <param name="page">The scroll viewer that holds the page.</param>
    /// <param name="content">What is laid out in it: positions are compared in its space, whatever the scroll.</param>
    /// <param name="window">The window the page is in, for the way round it.</param>
    public static Result Run(ScrollViewer page, Visual content, Window window)
    {
        var problems = new List<string>();
        var stops = Stops(page);
        var first = stops.FirstOrDefault(c => !NoTabStop(c));
        if (first == null) return new Result(0, problems);

        first.Focus();
        if (Keyboard.FocusedElement != first) return new Result(0, new[] { "the keyboard could not be put on " + Name(first) });

        var visited = new List<FrameworkElement>();
        var seen = new HashSet<FrameworkElement>();
        FrameworkElement at = first;
        bool left = false;
        for (int step = 0; step <= stops.Count + 2; step++)
        {
            visited.Add(at);
            seen.Add(at);
            at.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            if (Keyboard.FocusedElement is not FrameworkElement next || !IsUnder(next, page)) { left = true; break; }
            if (seen.Contains(next))
            {
                problems.Add($"Tab loops inside the page: back to {Name(next)} after {visited.Count} stops");
                break;
            }
            at = next;
        }
        if (!left && problems.Count == 0) problems.Add($"Tab does not leave the page after {visited.Count} stops");

        // Order: no step back along a row or up a column on the page. A step to another column is how a page with
        // columns reads, and the order the controls are declared in does not matter, only where they end up.
        for (int i = 1; i < visited.Count; i++)
        {
            if (!TryBounds(visited[i - 1], content, out var a) || !TryBounds(visited[i], content, out var b)) continue;
            if (IsBackwards(a, b)) problems.Add($"Tab jumps back from {Name(visited[i - 1])} to {Name(visited[i])}");
        }

        // Every control a person can Tab to is reached.
        foreach (var s in stops.Where(s => !NoTabStop(s) && !seen.Contains(s)))
            problems.Add("Tab never reaches " + Name(s));

        // No trap: from the page on, the rest of the window is walked, and the first control comes round again.
        if (left)
        {
            int all = Tree(window).OfType<Control>().Count(c => c.IsTabStop && c.Focusable && c.IsVisible && c.IsEnabled);
            bool back = false;
            for (int step = 0; step <= all + 2 && !back; step++)
            {
                ((UIElement)Keyboard.FocusedElement).MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
                back = Keyboard.FocusedElement == first;
            }
            if (!back) problems.Add("Tab does not come back round to the page: it is held in the rest of the window");
        }
        return new Result(visited.Count, problems);
    }

    /// <summary>A step from <paramref name="a"/> to <paramref name="b"/> that goes back along a row (b wholly to the left of a, on
    /// a's row) or up a column (b wholly above a, in a's column). A step to a column further right or down is how a page
    /// reads; a few pixels of difference between two controls of a row (their heights) is not a step.</summary>
    public static bool IsBackwards(Rect a, Rect b)
    {
        double sharedHeight = Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top);
        if (sharedHeight > 0.5 * Math.Min(a.Height, b.Height) && b.Right <= a.Left + 1) return true;
        double sharedWidth = Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left);
        return sharedWidth > 0.5 * Math.Min(a.Width, b.Width) && b.Bottom <= a.Top + 1;
    }

    private static bool TryBounds(FrameworkElement e, Visual ancestor, out Rect bounds)
    {
        try
        {
            bounds = e.TransformToAncestor(ancestor).TransformBounds(new Rect(e.RenderSize));
            return true;
        }
        catch (InvalidOperationException)   // not under the section list: no place to compare
        {
            bounds = default;
            return false;
        }
    }

    private static string Name(FrameworkElement e)
    {
        var name = System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(e)?.GetName();
        return e.GetType().Name + (string.IsNullOrWhiteSpace(name) ? "" : " '" + name + "'");
    }

    private static bool Under<T>(DependencyObject e) where T : DependencyObject
    {
        for (var n = e; n != null; n = VisualTreeHelper.GetParent(n)) if (n is T) return true;
        return false;
    }

    private static bool IsUnder(DependencyObject e, DependencyObject ancestor)
    {
        for (var n = e; n != null; n = n is Visual ? VisualTreeHelper.GetParent(n) : LogicalTreeHelper.GetParent(n)) if (n == ancestor) return true;
        return false;
    }

    private static IEnumerable<DependencyObject> Tree(DependencyObject node)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            yield return child;
            foreach (var d in Tree(child)) yield return d;
        }
    }
}
