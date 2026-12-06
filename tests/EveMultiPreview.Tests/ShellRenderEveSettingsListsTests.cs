using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using EveMultiPreview.Models;
using EveMultiPreview.SettingsUi;
using Button = System.Windows.Controls.Button;
using RadioButton = System.Windows.Controls.RadioButton;
using Xunit.Abstractions;

namespace EveMultiPreview.Tests;

/// <summary>Owner request: on Tools › EVE settings the profile, character and account lists take the page's height
/// instead of a 240 px box, and the buttons under them stay in view. Rendered through the real settings window, off-screen,
/// with eleven plain "Fixture" profiles (and eleven characters and accounts in each) in a temp folder.</summary>
public class ShellRenderEveSettingsListsTests
{
    private const int Rows = 11;
    private const double OldCap = 240;      // the box height before this change
    private readonly ITestOutputHelper _out;
    public ShellRenderEveSettingsListsTests(ITestOutputHelper output) => _out = output;

    private static IEnumerable<T> Logical<T>(DependencyObject root) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is T hit) yield return hit;
            foreach (var deeper in Logical<T>(child)) yield return deeper;
        }
    }

    private static Button ButtonFor(DependencyObject root, string key) =>
        Logical<Button>(root).Single(b => ButtonKeys.Of(b) == key);

    private static Rect In(FrameworkElement element, FrameworkElement ancestor) =>
        element.TransformToAncestor(ancestor).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));

    /// <summary>Layout, the fit it triggers, and the layout that fit causes.</summary>
    private static void Settle(ShellHarness h)
    {
        for (int i = 0; i < 4; i++)
        {
            h.Root.UpdateLayout();
            ShellHarness.Pump(30);
        }
        h.Root.UpdateLayout();
    }

    /// <summary>Eleven profiles, each holding eleven characters and eleven accounts, in a temp folder the settings point
    /// at; the EVE page's editor on a model that names them itself and never reads the player's disk.</summary>
    private static IReadOnlyList<PageDef> FixturePages(TestSettings t, TempDir eve, out IDisposable editorOverride)
    {
        var names = new Dictionary<string, string>();
        for (int c = 1; c <= Rows; c++) names[$"9000{c:00}"] = $"Fixture Pilot {c:00}";
        for (int p = 1; p <= Rows; p++)
        {
            var dir = Path.Combine(eve.Path, $"settings_Fixture {p:00}");
            Directory.CreateDirectory(dir);
            for (int c = 1; c <= Rows; c++)
            {
                File.WriteAllText(Path.Combine(dir, $"core_char_9000{c:00}.dat"), "x");
                File.WriteAllText(Path.Combine(dir, $"core_user_8000{c:00}.dat"), "x");
            }
        }
        t.Service.Settings.EveSettingsDir = eve.Path;
        editorOverride = EditorFactories.Override("tools.eve.editor", ctx => new EveSettingsEditor(ctx, new EveSettingsModel(ctx, () => false, _ => names)));
        return new[]
        {
            new PageDef(ToolsPages.EveId, NavGroup.Tools, new[]
            {
                new SectionDef("tools.eve.main", new PageItem[]
                {
                    new EditorItem("tools.eve.editor"),
                }),
            }),
        };
    }

    /// <summary>The window with the EVE settings page, its editor on a model of its own: eleven profiles, each holding
    /// eleven characters and eleven accounts, none of it from the player's disk or chat logs.</summary>
    private static void WithEditor(double width, double height, EveCopyMode mode, Action<ShellHarness, EveSettingsEditor> check) => Sta.Run(() =>
    {
        using var t = new TestSettings();
        using var eve = new TempDir();
        var pages = FixturePages(t, eve, out var editorOverride);
        using var editorScope = editorOverride;
        using var h = new ShellHarness(t.Service, ShellHarness.English(), width: width, pages: pages);
        h.Open(ToolsPages.EveId);
        h.Shell.Height = height;
        var editor = SurfaceHarness.Descendants(h.Root).OfType<EveSettingsEditor>().Single();
        editor.SetMode(mode);
        Settle(h);
        check(h, editor);
    });

    private static double RowHeight(ScrollViewer box)
    {
        var first = (FrameworkElement)((System.Windows.Controls.Panel)box.Content).Children[0];
        var margin = first.Margin;
        return first.ActualHeight + margin.Top + margin.Bottom;
    }

    private static int RowCount(ScrollViewer box) => ((System.Windows.Controls.Panel)box.Content).Children.Count;

    private static void AssertButtonsInView(ShellHarness h, EveSettingsEditor editor, params string[] keys)
    {
        var page = h.Shell.PageScroller;
        foreach (var key in keys)
        {
            var bounds = In(ButtonFor(editor, key), page);
            Assert.True(bounds.Top >= 0 && bounds.Bottom <= page.ViewportHeight + 0.5,
                $"{key} spans {bounds.Top:F0}..{bounds.Bottom:F0} of a {page.ViewportHeight:F0} px viewport");
        }
    }

    private void Picture(ShellHarness h, EveSettingsEditor editor, EveCopyMode mode, string name)
    {
        var page = h.Shell.PageScroller;
        _out.WriteLine("snapshot: " + Snapshot.Save(h.Root, name));
        _out.WriteLine($"page viewport {page.ViewportHeight:F0}, extent {page.ExtentHeight:F0}");
        foreach (var box in editor.ListBoxes(mode))
            _out.WriteLine($"list top {In(box, (FrameworkElement)page.Content).Top:F0}, height {box.ActualHeight:F0}, max {box.MaxHeight:F0}, "
                + $"inner scroll {box.ComputedVerticalScrollBarVisibility}, rows {RowCount(box)} of {RowHeight(box):F0}");
    }

    [Fact]
    public void TheProfileLists_GrowWithATallWindow() => WithEditor(1400, 1200, EveCopyMode.Profile, (h, editor) =>
    {
        Picture(h, editor, EveCopyMode.Profile, "eve-settings-lists-profile-1400x1200");
        var boxes = editor.ListBoxes(EveCopyMode.Profile);
        foreach (var box in boxes)
        {
            Assert.Equal(Rows, RowCount(box));
            Assert.Equal(Visibility.Collapsed, box.ComputedVerticalScrollBarVisibility);
            Assert.True(box.ActualHeight >= Rows * RowHeight(box) - 1, $"{box.ActualHeight} for {Rows} rows of {RowHeight(box)}");
            Assert.True(box.ActualHeight > OldCap, $"{box.ActualHeight} is not taller than the old {OldCap} px box");
        }
        AssertButtonsInView(h, editor, "L.S.Eve.BackUp", "L.S.Eve.CopyProfile");
        Assert.True(h.Shell.PageScroller.ScrollableHeight < 1, "the page scrolls although the lists were fitted to it");
    });

    [Fact]
    public void TheProfileLists_ScrollWhenTheWindowIsShort() => WithEditor(1400, 1000, EveCopyMode.Profile, (h, editor) =>
    {
        Picture(h, editor, EveCopyMode.Profile, "eve-settings-lists-profile-1400x1000");
        foreach (var box in editor.ListBoxes(EveCopyMode.Profile))
        {
            Assert.Equal(Visibility.Visible, box.ComputedVerticalScrollBarVisibility);
            Assert.True(box.ActualHeight >= 160 - 0.5 && box.ActualHeight < Rows * RowHeight(box), $"{box.ActualHeight} px: not between the floor and the full list");
        }
        AssertButtonsInView(h, editor, "L.S.Eve.BackUp", "L.S.Eve.CopyProfile");
        Assert.True(h.Shell.PageScroller.ScrollableHeight < 1, "the page scrolls although the lists were fitted to it");
    });

    [Fact]
    public void TheProfileLists_KeepTheirFloor_InAWindowTooShortForThePage() => WithEditor(1400, 800, EveCopyMode.Profile, (h, editor) =>
    {
        Picture(h, editor, EveCopyMode.Profile, "eve-settings-lists-profile-1400x800");
        foreach (var box in editor.ListBoxes(EveCopyMode.Profile))
        {
            Assert.Equal(Visibility.Visible, box.ComputedVerticalScrollBarVisibility);
            Assert.True(box.ActualHeight >= 160 - 0.5, $"{box.ActualHeight} is under the 160 px floor");
        }
        // The page scrolls, as it did before, and the buttons are there at the end of it.
        var page = h.Shell.PageScroller;
        Assert.True(page.ScrollableHeight > 0, "a window this short scrolls its page");
        page.ScrollToEnd();
        Settle(h);
        AssertButtonsInView(h, editor, "L.S.Eve.BackUp", "L.S.Eve.CopyProfile");
    });

    [Fact]
    public void BothColumns_ShareTheWidth() => WithEditor(1400, 1200, EveCopyMode.Profile, (h, editor) =>
    {
        Picture(h, editor, EveCopyMode.Profile, "eve-settings-lists-profile-width");
        var left = (FrameworkElement)editor.ListBoxes(EveCopyMode.Profile)[0].Parent;
        var right = (FrameworkElement)editor.ListBoxes(EveCopyMode.Profile)[1].Parent;
        Assert.True(Math.Abs(left.ActualWidth - right.ActualWidth) <= 8, $"{left.ActualWidth} and {right.ActualWidth} px");
        var gap = In(right, h.Root).Left - In(left, h.Root).Right;
        Assert.True(gap >= 0 && gap <= 40, $"the columns do not sit side by side ({gap:F0} px between them)");
    });

    [Theory]
    [InlineData(EveCopyMode.Character, "L.S.Eve.CopyCharacter")]
    [InlineData(EveCopyMode.Account, "L.S.Eve.CopyAccount")]
    public void TheEntryLists_GrowWithATallWindow(EveCopyMode mode, string button) => WithEditor(1400, 1450, mode, (h, editor) =>
    {
        Picture(h, editor, mode, "eve-settings-lists-" + mode.ToString().ToLowerInvariant() + "-1400x1450");
        var boxes = editor.ListBoxes(mode);
        foreach (var box in boxes)
        {
            Assert.Equal(Rows, RowCount(box));
            Assert.Equal(Visibility.Collapsed, box.ComputedVerticalScrollBarVisibility);
            Assert.True(box.ActualHeight > OldCap, $"{box.ActualHeight} is not taller than the old {OldCap} px box");
        }
        AssertButtonsInView(h, editor, button);
        var left = (FrameworkElement)boxes[0].Parent;
        var right = (FrameworkElement)boxes[1].Parent;
        Assert.True(Math.Abs(left.ActualWidth - right.ActualWidth) <= 8, $"{left.ActualWidth} and {right.ActualWidth} px");
    });

    [Theory]
    [InlineData(EveCopyMode.Character, "L.S.Eve.CopyCharacter")]
    [InlineData(EveCopyMode.Account, "L.S.Eve.CopyAccount")]
    public void TheEntryLists_ScrollWhenTheWindowIsShort(EveCopyMode mode, string button) => WithEditor(1400, 800, mode, (h, editor) =>
    {
        foreach (var box in editor.ListBoxes(mode))
        {
            Assert.Equal(Visibility.Visible, box.ComputedVerticalScrollBarVisibility);
            Assert.True(box.ActualHeight >= 160 - 0.5, $"{box.ActualHeight} is under the 160 px floor");
        }
        // The page scrolls, as it did before, and the button is there at the end of it.
        var page = h.Shell.PageScroller;
        Assert.True(page.ScrollableHeight > 0, "a window this short scrolls its page");
        page.ScrollToEnd();
        Settle(h);
        AssertButtonsInView(h, editor, button);
    });

    /// <summary>The editor listens to the page's layout while it is shown, and drops the listener when it unloads. Closed
    /// windows must not stay in memory (SettingsWindowMemoryTests's reason). WPF holds a LayoutUpdated handler's target
    /// weakly, so skipping the unload does not leak by itself (measured: the test still passes without it); what this
    /// catches is anything the editor lets a static hold (measured: a static list adding the editor fails it, 3 of 3 alive).</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Shell, WeakReference Editor) OpenAndClose(TestSettings t, IReadOnlyList<PageDef> pages)
    {
        using var h = new ShellHarness(t.Service, ShellHarness.English(), pages: pages);
        h.Open(ToolsPages.EveId, pumpMs: 40);
        var editor = SurfaceHarness.Descendants(h.Root).OfType<EveSettingsEditor>().Single();
        editor.SetMode(EveCopyMode.Character);
        Settle(h);
        return (new WeakReference(h.Shell), new WeakReference(editor));
    }

    [Fact]
    public void AClosedSettingsWindow_DoesNotKeepTheEveEditorAlive() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        using var eve = new TempDir();
        var pages = FixturePages(t, eve, out var editorOverride);
        using var editorScope = editorOverride;
        OpenAndClose(t, pages);   // the first window of a process warms WPF's own statics: not counted
        var closed = Enumerable.Range(0, 3).Select(_ => OpenAndClose(t, pages)).ToList();
        int editors = closed.Count, shells = closed.Count;
        for (int round = 0; round < 25 && (editors > 0 || shells > 1); round++)
        {
            ShellHarness.Pump(300);
            WpfInternals.PurgeViewCache();
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            editors = closed.Count(c => c.Editor.IsAlive);
            shells = closed.Count(c => c.Shell.IsAlive);
        }
        Assert.True(editors == 0, $"{editors} of {closed.Count} closed EVE settings editors are still in memory (something the editor registers is held by a static)");
        Assert.True(shells <= 1, $"{shells} of {closed.Count} closed settings windows are still in memory");
    });
}
