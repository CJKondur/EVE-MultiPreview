using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using EveMultiPreview.Models;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;
using Color = System.Windows.Media.Color;
using TextBox = System.Windows.Controls.TextBox;
using ToggleButton = System.Windows.Controls.Primitives.ToggleButton;
using WinForms = System.Windows.Forms;

namespace EveMultiPreview.Tests;

/// <summary>Spec §2, criteria 2 and 5, and §16: one click changes the whole app at once, without closing anything; a
/// page switched live is pixel-identical to the same page opened in that look; Windows 11 is today's look.</summary>
public class StyleSwitchTests : IDisposable
{
    private readonly TestSettings _t = new();
    private readonly TempDir _eve = new();
    public void Dispose() { _t.Dispose(); _eve.Dispose(); }

    /// <summary>A look without Fluent: its windows take the kit in slot 0 (empty in S1) and no keyed buttons.</summary>
    private static readonly UiStyle KitLook = ProbeStyle.Like("t17-kit", usesFluent: false, _ => { });

    /// <summary>Classic, whose every named colour differs from Windows 11's (asserted; the test-only look whose 47 colours
    /// all differed is gone, plan S5): a switch to it shows each of them change.</summary>
    private static UiStyle Classic(params string[] colours)
    {
        foreach (var k in colours) Assert.NotEqual(UiStyles.Windows11.Dictionary[k], UiStyles.Classic.Dictionary[k]);
        return UiStyles.Classic;
    }

    private static Window OffScreen() => new()
    {
        Left = -10000, Top = -10000, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false,
    };

    private static bool IsFluent(ResourceDictionary d) => d.Source?.OriginalString == UiStyles.FluentSource;

    /// <summary>Review Focus 2, for a switch that changes slot 0 (Windows 11's Fluent for Classic's kit) and back: what was
    /// typed in a box and not committed, the keyboard's place and the page's scroll survive, and the box is the same box.</summary>
    [Fact]
    public void ASwitchToClassicAndBack_KeepsTypedText_Focus_AndScroll() => KeepsTypedText_Focus_AndScroll(UiStyles.Classic);

    /// <summary>The same for a switch that keeps slot 0 (Fluent to Fluent, Task 1 review: lost with the test-only look): a
    /// look with Fluent and Windows 11's rows, so the offset is kept as well.</summary>
    [Fact]
    public void ASwitchBetweenFluentLooks_KeepsTypedText_Focus_AndScroll() => KeepsTypedText_Focus_AndScroll(FluentOther);

    /// <summary>A look with Fluent, Windows 11's but for its page colour.</summary>
    private static readonly UiStyle FluentOther = ProbeStyle.Like("s5-fluent", usesFluent: true, d => d["Fx.Bg"] = Color.FromRgb(0x10, 0x20, 0x30));

    private void KeepsTypedText_Focus_AndScroll(UiStyle other) => Sta.Run(() =>
    {
        ShellHarness.ShowEverything(_t.Service.Settings, _eve.Path, _t.Service.ConfigDirectory);
        using var h = new ShellHarness(_t.Service, ShellHarness.English());
        h.Open("alerts.events");
        var box = SurfaceHarness.Descendants(h.Shell.SectionList).OfType<TextBox>().First(b => b.IsVisible);
        box.Text = "17";   // typed: a box commits on Enter or when it loses the focus
        FocusManager.SetFocusedElement(h.Shell, box);
        h.Shell.PageScroller.ScrollToVerticalOffset(200);
        h.Root.UpdateLayout();
        var offset = h.Shell.PageScroller.VerticalOffset;
        Assert.Equal(200, offset);
        try
        {
            foreach (var look in new[] { other, UiStyles.Windows11 })
            {
                UiStyles.Set(look);
                h.Root.UpdateLayout();
                Assert.Same(look, UiStyles.Current);
                Assert.Same(box, SurfaceHarness.Descendants(h.Shell.SectionList).OfType<TextBox>().First(b => b.IsVisible));
                Assert.Equal("17", box.Text);
                Assert.Same(box, FocusManager.GetFocusedElement(h.Shell));
                // Classic's rows are not Windows 11's heights: the place kept is the setting at the top, not the offset
                // (ASwitchOfLook_KeepsTheSettingThatWasAtTheTop_AtTheTop); back in Windows 11 it is the same offset, and
                // a look with Windows 11's rows keeps it too.
                if (look == UiStyles.Windows11 || look.UsesFluent) Assert.Equal(offset, h.Shell.PageScroller.VerticalOffset);
            }
        }
        finally { UiStyles.Set(UiStyles.Windows11); }
    });

    /// <summary>Review Focus 1 with the keyboard really in the box (Task 7 review, Important 2): text typed and not committed
    /// survives Windows 11 → Classic → Windows 11 in the same box, the setting still holds its old value (the box commits
    /// when it loses the keyboard, so a switch that took the keyboard away would have stored it), and the keyboard is
    /// back in the box.</summary>
    [KeyboardFact]
    public void ASwitchToClassicAndBack_KeepsTheKeyboardInTheBox_AndCommitsNothing() => Sta.Run(() =>
    {
        ShellHarness.ShowEverything(_t.Service.Settings, _eve.Path, _t.Service.ConfigDirectory);
        using var h = new ShellHarness(_t.Service, ShellHarness.English());
        h.Open("alerts.events");
        var box = SurfaceHarness.Descendants(h.Shell.SectionList).OfType<TextBox>()
            .First(b => b.IsVisible && b.DataContext is SettingVM { Kind: SettingKind.Number or SettingKind.Text });
        var setting = (SettingVM)box.DataContext;
        var before = setting.D.Get(_t.Service.Settings);
        var typed = setting.Kind == SettingKind.Number
            ? (Convert.ToDouble(before, System.Globalization.CultureInfo.InvariantCulture) == setting.Min ? setting.Max : setting.Min).ToString(System.Globalization.CultureInfo.InvariantCulture)
            : "s2fe typed";
        box.Focus();
        Assert.True(box.IsKeyboardFocused, "This test needs keyboard focus in its own off-screen window, and this session gave it none.");
        box.Text = typed;   // typed: the box commits on Enter or when it loses the keyboard
        Assert.NotEqual(typed, setting.Text);
        try
        {
            foreach (var look in new[] { UiStyles.Classic, UiStyles.Windows11 })
            {
                UiStyles.Set(look);
                h.Root.UpdateLayout();
                ShellHarness.Pump(50);   // what WPF does with the keyboard after a tree change runs later, on the dispatcher
                var now = SurfaceHarness.Descendants(h.Shell.SectionList).OfType<TextBox>().First(b => b.IsVisible && b.DataContext == setting);
                Assert.Equal(before, setting.D.Get(_t.Service.Settings));   // not committed
                Assert.Equal(typed, now.Text);
                Assert.True(now.IsKeyboardFocused, $"the keyboard is not back in the box after the switch to {look.Id}");
                Assert.Same(now, Keyboard.FocusedElement);
            }
        }
        finally { UiStyles.Set(UiStyles.Windows11); }
    });

    /// <summary>The top of the page's viewport to the top of <paramref name="card"/>.</summary>
    private static double TopInView(ShellHarness h, FrameworkElement card)
    {
        var viewport = SurfaceHarness.Descendants(h.Shell.PageScroller).OfType<ScrollContentPresenter>().First(p => p.TemplatedParent == h.Shell.PageScroller);
        return card.TransformToAncestor(viewport).Transform(new System.Windows.Point()).Y;
    }

    private static FrameworkElement CardOf(ShellHarness h, ItemVM item)
    {
        var section = h.Shell.Vm.Current!.Sections.First(s => s.Items.Contains(item));
        return (FrameworkElement)section.Cards.ItemContainerGenerator.ContainerFromItem(item);
    }

    /// <summary>Spec §9.2, "stays where it was scrolled", is the content and not a number (Task 7 review, Important 1):
    /// Classic's rows are not the height of Windows 11's cards, so a long page scrolled to a setting halfway down shows
    /// that setting at the top after Windows 11 → Classic → Windows 11.</summary>
    [Fact]
    public void ASwitchOfLook_KeepsTheSettingThatWasAtTheTop_AtTheTop() => Sta.Run(() =>
    {
        ShellHarness.ShowEverything(_t.Service.Settings, _eve.Path, _t.Service.ConfigDirectory);
        using var h = new ShellHarness(_t.Service, ShellHarness.English());
        h.Open("alerts.events");
        var scroller = h.Shell.PageScroller;
        var below = h.Shell.Vm.Current!.Items
            .Select(i => (Item: i, Card: CardOf(h, i)))
            .Where(c => c.Card is { IsVisible: true, ActualHeight: > 0 } && TopInView(h, c.Card) > scroller.ViewportHeight && TopInView(h, c.Card) < scroller.ScrollableHeight)
            .ToList();
        Assert.NotEmpty(below);
        var target = below[below.Count / 2].Item;
        scroller.ScrollToVerticalOffset(TopInView(h, CardOf(h, target)));
        h.Root.UpdateLayout();
        Assert.InRange(TopInView(h, CardOf(h, target)), -1, 1);
        try
        {
            foreach (var look in new[] { UiStyles.Classic, UiStyles.Windows11 })
            {
                UiStyles.Set(look);
                h.Root.UpdateLayout();
                var top = TopInView(h, CardOf(h, target));
                Assert.True(Math.Abs(top) <= 1, $"after the switch to {look.Id} the setting that was at the top is {top:F0} px from it");
            }
        }
        finally { UiStyles.Set(UiStyles.Windows11); }
    });

    /// <summary>A card the new look draws anew (Classic's switch) loses its old control; the keyboard's place goes to the
    /// new control of the same setting, not to the dead one (Task 7 review, Minor 4).</summary>
    [Fact]
    public void ASwitchThatRedrawsTheFocusedCard_FocusesTheSameSettingsNewControl() => Sta.Run(() =>
    {
        ShellHarness.ShowEverything(_t.Service.Settings, _eve.Path, _t.Service.ConfigDirectory);
        using var h = new ShellHarness(_t.Service, ShellHarness.English());
        h.Open("alerts.events");
        var toggle = SurfaceHarness.Descendants(h.Shell.SectionList).OfType<ToggleButton>()
            .First(t => t.IsVisible && t.DataContext is SettingVM { Kind: SettingKind.Toggle });
        var setting = toggle.DataContext;
        FocusManager.SetFocusedElement(h.Shell, toggle);
        try
        {
            UiStyles.Set(UiStyles.Classic);
            h.Root.UpdateLayout();
            var focused = FocusManager.GetFocusedElement(h.Shell) as FrameworkElement;
            Assert.NotNull(focused);
            Assert.NotSame(toggle, focused);   // Classic draws the switch anew
            Assert.Same(setting, focused!.DataContext);
            Assert.Same(h.Shell, Window.GetWindow(focused));
        }
        finally { UiStyles.Set(UiStyles.Windows11); }
    });

    /// <summary>The section list is the app's own (an ItemsPresenter), whatever slot 0 brings, and a section's cards are
    /// one list for the section's life: a change of look that draws the sections anew (Classic's group boxes) never makes
    /// the cards of a page again.</summary>
    [Fact]
    public void TheSectionList_KeepsItsTemplate_AndItsCards_ThroughASwitchOfSlotZero() => Sta.Run(() =>
    {
        using var h = new ShellHarness(_t.Service, ShellHarness.English());
        h.Open("alerts.events");
        var template = h.Shell.SectionList.Template;
        var section = h.Shell.Vm.Current!.Sections[0];
        var editor = section.Cards.ItemContainerGenerator.ContainerFromIndex(0);
        Assert.Contains(section.Cards, SurfaceHarness.Descendants(h.Shell.SectionList).OfType<CardList>());
        using (TestStyles.Use(UiStyles.Classic))
        {
            h.Root.UpdateLayout();
            Assert.Same(template, h.Shell.SectionList.Template);
            Assert.Contains(section.Cards, SurfaceHarness.Descendants(h.Shell.SectionList).OfType<CardList>());
            Assert.Same(editor, section.Cards.ItemContainerGenerator.ContainerFromIndex(0));
        }
        h.Root.UpdateLayout();
        Assert.Contains(section.Cards, SurfaceHarness.Descendants(h.Shell.SectionList).OfType<CardList>());
        Assert.Same(editor, section.Cards.ItemContainerGenerator.ContainerFromIndex(0));
    });

    /// <summary>Spec §16, "every surface follows": after one Set the attached windows, the hub, a new toast, the wheel and
    /// the menus show the other look's colours.</summary>
    [Fact]
    public void EverySurface_Follows() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(ShellHarness.English());
        var dialog = h.Show(new ChoiceDialog("T", "B", "Yes thing", "No thing"));
        var wheel = h.Show(new QuickSwitchWheel());
        wheel.Populate(new List<string> { "Fixture Alpha" }, _ => "Jita");
        var hub = new AlertHub(new AppSettings());
        try
        {
            var other = Classic("Fx.Bg", "Fx.Flyout", "Fx.CardColor");
            using (TestStyles.Use(other))
            {
                var look = other.Dictionary;
                Color Of(string key) => (Color)look[key];
                Assert.Equal(Of("Fx.Bg"), ((SolidColorBrush)dialog.Background).Color);
                Assert.Equal(Of("Fx.Flyout"), ((SolidColorBrush)hub.Parts.Bell.Background).Color);
                var card = SurfaceHarness.Descendants(wheel).OfType<Border>().First(b => b.Width == QuickSwitchLayout.CardWidth);
                Assert.Equal(Of("Fx.CardColor"), ((SolidColorBrush)card.Background).Color);
                var toast = h.Lay(AlertHubVisuals.BuildToast("Fixture Alpha", "attack", Color.FromRgb(0xFF, 0x99, 0xA4), "Jita"));
                Assert.Equal(Of("Fx.Flyout"), ((SolidColorBrush)toast.Background).Color);
                Assert.Equal(Of("Fx.Flyout"), FluentPalette.Color("Fx.Flyout"));   // what the menus paint with
            }
            Assert.Equal(UiStyles.Windows11.Dictionary["Fx.Bg"], ((SolidColorBrush)dialog.Background).Color);
        }
        finally { hub.Dispose(); }
    });

    /// <summary>Review Focus 3: a closed window is forgotten, and a window of another thread is never touched.</summary>
    [Fact]
    public void Set_ForgetsClosedWindows_AndOnlyTouchesThisThreadsWindows()
    {
        int other = 0;
        Sta.Run(() =>
        {
            var w = OffScreen();
            UiStyles.Attach(w);
            other = UiStyles.AttachedHere;
        });
        Sta.Run(() =>
        {
            Assert.Equal(1, other);
            Assert.Equal(0, UiStyles.AttachedHere);   // the other thread's window is not this thread's
            var window = OffScreen();
            UiStyles.Attach(window);
            window.Show();
            Assert.Equal(1, UiStyles.AttachedHere);
            window.Close();
            Assert.Equal(0, UiStyles.AttachedHere);
            using (TestStyles.Use(UiStyles.Classic)) { }   // no window left to restyle, and nothing throws
        });
    }

    /// <summary>Spec §2, criterion 5, sampled: Windows 11 draws today's colours where today's look has them (the parity
    /// pass of every task holds the rest, pixel for pixel).</summary>
    [Fact]
    public void Windows11_DrawsTodaysColours() => Sta.Run(() =>
    {
        using var h = new ShellHarness(_t.Service, ShellHarness.English());
        h.Open("alerts.sounds");
        var card = SurfaceHarness.Descendants(h.Shell.SectionList).OfType<Border>().First(b => b.Style == h.Shell.FindResource("Fx.Card") && b.ActualHeight > 40);
        Assert.Equal(Color.FromRgb(0x2B, 0x2B, 0x2B), Snapshot.PixelAt(h.Root, card, offsetX: 8));
        Assert.Equal(Color.FromRgb(0x20, 0x20, 0x20), Snapshot.PixelAt(h.Root, h.Shell.Frame, offsetX: 4));
        Assert.True(Snapshot.Luminance(Snapshot.PixelAt(h.Root, SurfaceHarness.Descendants(h.Root).OfType<ToggleButton>().First(b => Equals(b.Content, "?")), offsetX: 4)) < 0.35);
    });

    /// <summary>Task 17 carries 1 and 2: a switch that changes slot 0 (Fluent, then a look without it, then Fluent again)
    /// on a shown window finds Fluent by its Source (WPF puts its own copy in a shown window), leaves exactly one Fluent
    /// dictionary on a Fluent look and none on the other, keeps the keyed buttons only with Fluent, and back on Windows 11
    /// the window is dark with its backdrop again.</summary>
    [Fact]
    public void ASwitchThatChangesSlotZero_SwapsFluent_ForTheKit_AndBack() => Sta.Run(() =>
    {
        var window = OffScreen();
        var own = new ResourceDictionary();
        window.Resources.MergedDictionaries.Add(own);   // the window's own catalog stays last, untouched
        UiStyles.Attach(window);
        window.Show();
        try
        {
            var merged = window.Resources.MergedDictionaries;
            Assert.Equal(1, merged.Count(IsFluent));
            UiStyles.Set(KitLook);
            try
            {
                ShellHarness.Pump(50);
                Assert.Equal(4, merged.Count);
                Assert.Same(UiStyles.Kit, merged[0]);
                Assert.Same(UiStyles.Base, merged[1]);
                Assert.Same(KitLook.Dictionary, merged[2]);
                Assert.Same(own, merged[3]);
                Assert.Equal(0, merged.Count(IsFluent));
                Assert.DoesNotContain(merged, d => ReferenceEquals(d, UiStyles.Windows11.Keyed));
                Assert.Equal(3, UiStyles.SlotsOf(window).Count);
#pragma warning disable WPF0001
                Assert.NotEqual("Dark", window.ThemeMode.Value);   // no Fluent: no Fluent theme mode
#pragma warning restore WPF0001
                // Measured in S1 (final fix): DWM 38 (the backdrop) stays 2, Mica, after Fluent leaves a shown window: WPF sets it with
                // the theme mode and does not clear it. A look without Fluent that wants no Mica (S2's Classic) clears it itself.
            }
            finally { UiStyles.Set(UiStyles.Windows11); }
            ShellHarness.Pump(50);
            Assert.Equal(5, merged.Count);
            Assert.True(IsFluent(merged[0]));
            Assert.Equal(1, merged.Count(IsFluent));
            Assert.Same(UiStyles.Base, merged[1]);
            Assert.Same(UiStyles.Windows11.Dictionary, merged[2]);
            Assert.Same(UiStyles.Windows11.Keyed, merged[3]);
            Assert.Same(own, merged[4]);
#pragma warning disable WPF0001
            Assert.Equal("Dark", window.ThemeMode.Value);
#pragma warning restore WPF0001
            var hwnd = new System.Windows.Interop.WindowInteropHelper(window).Handle;
            Assert.Equal(0, DwmGetWindowAttribute(hwnd, 20, out int dark, 4));
            Assert.Equal(1, dark);
            if (Environment.OSVersion.Version.Build >= 22621)   // the system backdrop (attribute 38): Windows 11 22H2 on (S3F-I4)
            {
                Assert.Equal(0, DwmGetWindowAttribute(hwnd, 38, out int backdrop, 4));
                Assert.Equal(2, backdrop);
            }
        }
        finally { window.Close(); }
    });

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int val, int size);

    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;

    /// <summary>Task 17 carry 4: a window that is gone (collected) is pruned from the applier's list when the next window
    /// is attached, not only on Set: one entry is added per toast.</summary>
    [Fact]
    public void Attach_PrunesWindowsThatAreGone() => Sta.Run(() =>
    {
        var first = OffScreen();
        UiStyles.Attach(first);
        var list = (List<WeakReference<Window>>)typeof(UiStyles).GetField("_attached", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        for (int i = 0; i < 5; i++) list.Add(new WeakReference<Window>(null!));   // five windows the collector took
        var second = OffScreen();
        UiStyles.Attach(second);
        Assert.Equal(2, list.Count);
        GC.KeepAlive(first);
        GC.KeepAlive(second);
    });

    /// <summary>A look that redefines Fx.PageTitle itself (the contract lets a style do that).</summary>
    private static readonly UiStyle TitleLook = ProbeStyle.Like("t17-title", usesFluent: true, d =>
        d["Fx.PageTitle"] = new Style(typeof(TextBlock)) { Setters = { new Setter(TextBlock.FontSizeProperty, 40.0) } });

    /// <summary>Every Fx style a XAML file of the app derives from with a static BasedOn: WPF reads it once, where the
    /// file is read (the base's, in the base).</summary>
    private static IReadOnlyList<string> DerivedFrom() =>
        Directory.EnumerateFiles(RepoPaths.Root, "*.xaml", SearchOption.AllDirectories)
            .Select(f => (File: f, Relative: Path.DirectorySeparatorChar + Path.GetRelativePath(RepoPaths.Root, f)))   // a checkout under a dot folder must not hide everything
            .Where(f => !f.Relative.Contains(Path.DirectorySeparatorChar + "tests" + Path.DirectorySeparatorChar) && !f.Relative.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                        && !f.Relative.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar) && !f.Relative.Contains(Path.DirectorySeparatorChar + "docs" + Path.DirectorySeparatorChar)
                        && !f.Relative.Contains(Path.DirectorySeparatorChar + "."))
            .Select(f => f.File)
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), "BasedOn=\"\\{StaticResource (Fx\\.[A-Za-z.]+)\\}\"").Select(m => m.Groups[1].Value))
            .Distinct().ToList();

    private static List<string> Redefined(IEnumerable<UiStyle> looks) =>
        looks.SelectMany(s => DerivedFrom().Where(n => s.Dictionary.Contains(n)).Select(n => $"{s.Id} defines {n}")).ToList();

    /// <summary>Task 17 carry 5, a limit for S2, measured: Fx.Breadcrumb and the page header's title derive from the base's
    /// Fx.PageTitle by a static BasedOn, so a look that redefines Fx.PageTitle never reaches them, neither switched live
    /// nor opened fresh. So no look of the app may redefine a style the app's XAML derives from (S2: change the tokens it
    /// reads instead, or make the derived styles stand alone).</summary>
    [Fact]
    public void ALooksOwnPageTitle_NeverReachesTheStylesBasedOnIt_SoNoLookRedefinesOne() => Sta.Run(() =>
    {
        using (var h = new ShellHarness(_t.Service, ShellHarness.English(), style: TitleLook))
        {
            h.Open("alerts.sounds");
            var basePageTitle = UiStyles.Base["Fx.PageTitle"];
            var breadcrumb = (Style)UiStyles.Base["Fx.Breadcrumb"];
            Assert.Same(basePageTitle, breadcrumb.BasedOn);
            Assert.NotSame(h.Shell.FindResource("Fx.PageTitle"), breadcrumb.BasedOn);
            var title = SurfaceHarness.Descendants(h.Root).OfType<TextBlock>().First(t => t.Style is { } s && s != breadcrumb && s.BasedOn == basePageTitle);
            Assert.NotEqual(40.0, title.FontSize);
        }
        Assert.Contains("Fx.PageTitle", DerivedFrom());
        Assert.Contains("t17-title defines Fx.PageTitle", Redefined(new[] { TitleLook }));   // the guard can fail
        var problems = Redefined(UiStyles.All);
        Assert.True(problems.Count == 0, string.Join(", ", problems));
    });

    private static readonly UiStyle BarInAColumn = ProbeStyle.Like("t17-bar", usesFluent: true, d => d["Fx.Scroll.Overlay"] = false);

    /// <summary>Task 17 carry 6: the page's margins follow a switch of Fx.Scroll.Overlay (read once by PlaceThePage).</summary>
    [Fact]
    public void ASwitch_PlacesThePage_BesideItsScrollBar() => Sta.Run(() =>
    {
        using var h = new ShellHarness(_t.Service, ShellHarness.English());
        Assert.Equal(new Thickness(0, 8, -20, 0), h.Shell.PageScroller.Margin);
        using (TestStyles.Use(BarInAColumn))
        {
            Assert.Equal(new Thickness(0, 8, 0, 0), h.Shell.PageScroller.Margin);
            Assert.Equal(new Thickness(0, 0, 0, 24), h.Shell.SectionList.Margin);
        }
        Assert.Equal(new Thickness(0, 8, -20, 0), h.Shell.PageScroller.Margin);
        Assert.Equal(new Thickness(0, 0, 20, 24), h.Shell.SectionList.Margin);
    });

    /// <summary>A look with a layout template of its own (a second copy of the base's Fx.Shell).</summary>
    private static readonly UiStyle ShellLook = ProbeStyle.Like("t17-shell", usesFluent: true, d => d["Fx.Shell"] = new BaseTheme()["Fx.Shell"]);

    private static bool IsUnder(DependencyObject e, DependencyObject ancestor)
    {
        for (var n = e; n != null; n = VisualTreeHelper.GetParent(n)) if (n == ancestor) return true;
        return false;
    }

    /// <summary>Task 17 carry 7: a switch that re-templates the window's frame hands the live parts (the search box, the
    /// page) to the new template without "already the logical child of another element", and back.</summary>
    [Fact]
    public void ASwitchOfTheLayoutTemplate_HandsOverTheSearchBox_AndThePage() => Sta.Run(() =>
    {
        using var h = new ShellHarness(_t.Service, ShellHarness.English());
        h.Open("alerts.sounds");
        var search = (UIElement)h.Shell.Frame.Search!;
        var first = h.Shell.Frame.Template;
        using (TestStyles.Use(ShellLook))
        {
            h.Root.UpdateLayout();
            Assert.NotSame(first, h.Shell.Frame.Template);
            Assert.True(IsUnder(search, h.Shell.Frame) && search.IsVisible);
            Assert.True(IsUnder(h.Shell.PageScroller, h.Shell.Frame) && h.Shell.PageScroller.IsVisible);
        }
        h.Root.UpdateLayout();
        Assert.Same(first, h.Shell.Frame.Template);
        Assert.True(IsUnder(search, h.Shell.Frame) && search.IsVisible);
        Assert.True(IsUnder(h.Shell.PageScroller, h.Shell.Frame) && h.Shell.PageScroller.IsVisible);
    });

    /// <summary>Task 17 carry 8: after an unread alert (the badge pulses on a brush of its own) the badge still follows a
    /// switch.</summary>
    [Fact]
    public void TheBadge_FollowsASwitch_AfterAnAlert() => Sta.Run(() =>
    {
        var hub = new AlertHub(new AppSettings());
        try
        {
            typeof(AlertHub).GetField("_unreadCount", Private)!.SetValue(hub, 1);
            typeof(AlertHub).GetMethod("UpdateBadge", Private)!.Invoke(hub, null);
            var other = Classic("Fx.AlertBadge");
            using (TestStyles.Use(other))
                Assert.Equal((Color)other.Dictionary["Fx.AlertBadge"], ((SolidColorBrush)hub.Parts.Badge.Background).Color);
            Assert.Equal((Color)UiStyles.Windows11.Dictionary["Fx.AlertBadge"], ((SolidColorBrush)hub.Parts.Badge.Background).Color);
        }
        finally { hub.Dispose(); }
    });

    /// <summary>Task 17 carry 9: a thumbnail's menu is built once per thumbnail, not per open: its volume slider follows a
    /// switch.</summary>
    [Fact]
    public void TheThumbnailMenusSlider_FollowsASwitch() => Sta.Run(() =>
    {
        using var menu = new ThumbnailMenu(() => { }, _ => { }, _ => { }, () => { }, () => { });
        var slider = ((WinForms.ToolStripControlHost)menu.Find(ThumbnailCommands.AudioSlider)).Control;
        var windows11 = FluentPalette.Drawing("Fx.Flyout");
        using (TestStyles.Use(Classic("Fx.Flyout")))
        {
            Assert.NotEqual(windows11, slider.BackColor);
            Assert.Equal(FluentPalette.Drawing("Fx.Flyout"), slider.BackColor);
        }
        Assert.Equal(FluentPalette.Drawing("Fx.Flyout"), slider.BackColor);
    });

    /// <summary>A look with other menu rows, font and icon colour.</summary>
    private static readonly UiStyle MenuLook = ProbeStyle.Like("t17-menu", usesFluent: true, d =>
    {
        d["Fx.Menu.RowHeight"] = 40.0;
        d["Fx.Menu.Font"] = "Arial";
        d["Fx.Icon"] = Color.FromRgb(0x12, 0x34, 0x56);
    });

    /// <summary>Task 17 carry 10: a switch gives a styled menu its rows (padding), icons, font and corners again and
    /// repaints it.</summary>
    [Fact]
    public void ASwitch_RepadsRepaintsAndRefontsAMenu() => Sta.Run(() =>
    {
        using var menu = new WinForms.ContextMenuStrip();
        FluentMenu.Style(menu, showIcons: true);
        var item = new WinForms.ToolStripMenuItem("Fixture item");
        FluentMenu.SetGlyph(item, FluentMenu.Glyphs.Settings);
        menu.Items.Add(item);
        _ = menu.Handle;   // a handle: nothing is shown
        int invalidated = 0;
        menu.Invalidated += (_, _) => invalidated++;
        var (image, pad, font) = (item.Image, item.Padding.Top, menu.Font);
        using (TestStyles.Use(MenuLook))
        {
            Assert.Equal("Arial", menu.Font.Name);
            Assert.Equal(menu.LogicalToDeviceUnits(10), item.Padding.Top);   // (40 - 20) / 2
            Assert.NotSame(image, item.Image);
            Assert.True(invalidated > 0);
        }
        Assert.Same(font, menu.Font);
        Assert.Equal(pad, item.Padding.Top);
        Assert.Same(image, item.Image);
    });

    /// <summary>Task 17 carry 10: a menu of another thread is never touched by a switch, even before it has a handle (when
    /// WinForms' InvokeRequired cannot tell).</summary>
    [Fact]
    public void ASwitch_LeavesAMenuOfAnotherThreadAlone()
    {
        WinForms.ContextMenuStrip? menu = null;
        WinForms.ToolStripMenuItem? item = null;
        System.Drawing.Font? font = null;
        int pad = 0;
        Sta.Run(() =>
        {
            menu = new WinForms.ContextMenuStrip();
            FluentMenu.Style(menu, showIcons: false);
            item = new WinForms.ToolStripMenuItem("Fixture item");
            menu.Items.Add(item);
            (font, pad) = (menu.Font, item.Padding.Top);
        });
        Sta.Run(() =>
        {
            using (TestStyles.Use(MenuLook))
            {
                Assert.False(menu!.IsHandleCreated);
                Assert.Same(font, menu.Font);
                Assert.Equal(pad, item!.Padding.Top);
            }
        });
    }

    /// <summary>S1F-m5: one window that fails to take the new look does not stop the others, nor the surfaces that follow
    /// Changed; the failure still reaches the caller, after the switch is whole.</summary>
    [Fact]
    public void ASwitch_SurvivesAFailingWindow() => Sta.Run(() =>
    {
        var failing = OffScreen();
        var fine = OffScreen();
        UiStyles.Attach(failing);
        UiStyles.Attach(fine);
        failing.Show();
        fine.Show();
        int changed = 0;
        void Count() => changed++;
        void Fail(Window w) { if (w == failing) throw new InvalidOperationException("one window fails"); }
        UiStyles.Changed += Count;
        TitleBar.Applied += Fail;
        try
        {
            var error = Assert.Throws<InvalidOperationException>(() => UiStyles.Set(KitLook));
            Assert.Equal("one window fails", error.Message);
            Assert.Same(KitLook, UiStyles.Current);
            Assert.Equal(1, changed);
            Assert.Same(UiStyles.Kit, fine.Resources.MergedDictionaries[0]);
        }
        finally
        {
            TitleBar.Applied -= Fail;
            UiStyles.Changed -= Count;
            UiStyles.Set(UiStyles.Windows11);
            failing.Close();
            fine.Close();
        }
    });
}
