using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using EveMultiPreview.SettingsUi;
using Color = System.Windows.Media.Color;
using W = System.Windows.Controls;

namespace EveMultiPreview.Tests;

/// <summary>Spec §2, criterion 1, and §7.1: the new window's pages in Classic: one group box per section, the label in
/// its column with the control after it, a check box before its label, light-grey buttons, the navy pane.</summary>
public class ClassicPageTests : IDisposable
{
    private readonly TestSettings _t = new();
    private readonly TempDir _eve = new();
    public void Dispose() { _t.Dispose(); _eve.Dispose(); }

    /// <summary>The real settings window in Classic, off-screen, every card shown, on a page.</summary>
    public ShellHarness Open(string pageId)
    {
        ShellHarness.ShowEverything(_t.Service.Settings, _eve.Path, _t.Service.ConfigDirectory);
        var h = new ShellHarness(_t.Service, ShellHarness.English(), style: UiStyles.Classic);
        h.Open(pageId, pumpMs: 400);
        return h;
    }

    private static double Left(FrameworkElement e, Visual root) => e.TransformToAncestor(root).Transform(new System.Windows.Point(0, 0)).X;

    [Fact]
    public void ASection_IsAGroupBox_WithItsTitleInTheLine() => Sta.Run(() =>
    {
        using var h = Open(AlertsPages.SoundsId);
        var sections = h.Shell.Vm.Current!.Sections.Count(s => s.IsVisible);
        var boxes = SurfaceHarness.Descendants(h.Shell.SectionList).OfType<W.GroupBox>().Where(b => b.IsVisible).ToList();
        Assert.Equal(sections, boxes.Count);
        Assert.All(boxes, b => Assert.Same(b.FindResource("Kit.GroupBox.Line"), ((Style)b.FindResource(typeof(W.GroupBox))).BasedOn));
        Assert.Equal("L.S.Sec.alerts.sounds.main", Loc.GetKey((W.TextBlock)boxes[0].Header));
    });

    [Fact]
    public void ACheckBox_ComesBeforeItsLabel_AndItsNoteSitsUnderTheLabel() => Sta.Run(() =>
    {
        using var h = Open(AlertsPages.SoundsId);
        var root = h.Root;
        var box = SurfaceHarness.Descendants(h.Shell.SectionList).OfType<W.CheckBox>()
            .First(c => c.IsVisible && c.DataContext is SettingVM { Id: "alerts.sounds.enabled" });
        var label = SurfaceHarness.Descendants(box).OfType<W.TextBlock>().First(t => Loc.GetKey(t) == "L.S.alerts.sounds.enabled");
        Assert.True(Left(label, root) > Left(box, root) + 13, "the label after the box");
        var note = SurfaceHarness.Descendants((DependencyObject)VisualTreeHelper.GetParent(box)).OfType<W.TextBlock>()
            .First(t => Loc.GetKey(t) == "L.S.alerts.sounds.enabled.Desc");
        Assert.Equal(Left(box, root) + 19, Left(note, root), 0);
        // No error line shows on a page without errors (a template's converter that is not found shows them all).
        Assert.DoesNotContain(SurfaceHarness.Descendants(h.Shell.SectionList).OfType<W.TextBlock>(),
            t => t.IsVisible && t.Style == h.Shell.FindResource("Fx.Error"));
    });

    [Fact]
    public void ARow_IsItsLabelInAColumn_ThenTheControl() => Sta.Run(() =>
    {
        using var h = Open(AlertsPages.SoundsId);
        var root = h.Root;
        var slider = SurfaceHarness.Descendants(h.Shell.SectionList).OfType<W.Slider>().First(s => s.IsVisible && s.DataContext is SettingVM { Id: "alerts.sounds.volume" });
        var label = SurfaceHarness.Descendants((DependencyObject)h.Shell.SectionList).OfType<W.TextBlock>()
            .First(t => t.IsVisible && Loc.GetKey(t) == "L.S.alerts.sounds.volume");
        Assert.True(Left(slider, root) - Left(label, root) >= (double)UiStyles.Classic.Dictionary["Fx.Label.Width"], "the control after the label's column");
        var value = SurfaceHarness.Descendants((DependencyObject)VisualTreeHelper.GetParent(slider)).OfType<W.TextBlock>().First(t => t.IsVisible && t.Text.Length > 0);
        Assert.True(Left(value, root) > Left(slider, root) + slider.ActualWidth - 1, "the value after the slider");
        var button = SurfaceHarness.Descendants(h.Shell.SectionList).OfType<W.Button>().First(b => b.IsVisible && b.ActualWidth > 20);
        Assert.Equal(Color.FromRgb(0xE0, 0xE0, 0xE0), Snapshot.PixelAt(root, button, offsetX: 4));
    });

    private static IEnumerable<DependencyObject> Tree(DependencyObject node)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            yield return child;
            foreach (var d in Tree(child)) yield return d;
        }
    }

    /// <summary>The window's tab stops outside the page and the help pane, in the order the keyboard reaches them, as
    /// ShellPartsTests reads Windows 11's: the type and the key of the text that names each.</summary>
    public static List<string> TabStops(ShellHarness h)
    {
        var inPage = new HashSet<DependencyObject>(Tree(h.Shell.PageScroller)) { h.Shell.PageScroller };
        var help = (DependencyObject)h.Shell.Frame.Help!;
        var inHelp = new HashSet<DependencyObject>(Tree(help)) { help };
        return Tree(h.Root).OfType<UIElement>()
            .Where(c => c.IsVisible && c.Focusable && System.Windows.Input.KeyboardNavigation.GetIsTabStop(c) && !inPage.Contains(c) && !inHelp.Contains(c))
            .Select(c => c.GetType().Name + ":" + (Loc.GetKey(c) ?? Loc.GetNameKey(c) ?? Tree(c).OfType<W.TextBlock>().Select(t => Loc.GetKey(t)).FirstOrDefault(k => k != null)
                                                   ?? (c as W.ContentControl)?.Content as string ?? ""))
            .ToList();
    }

    /// <summary>Spec §7.1: the navy pane, 190 wide, a 4 px strip, then the page; the open page's line is lighter.</summary>
    [Fact]
    public void ThePane_IsTheOldNavy_AndTheOpenPageIsLit() => Sta.Run(() =>
    {
        using var h = Open(AlertsPages.SoundsId);
        var d = UiStyles.Classic.Dictionary;
        var root = h.Root;
        var bitmap = Snapshot.Render(root);
        Color At(double x, double y)
        {
            var px = new byte[4];
            bitmap.CopyPixels(new Int32Rect((int)x, (int)y, 1, 1), px, 4, 0);
            return Color.FromRgb(px[2], px[1], px[0]);
        }
        Assert.Equal((Color)d["Fx.Nav"], At(3, root.ActualHeight - 120));
        Assert.Equal((Color)d["Fx.Nav"], At(189, root.ActualHeight - 120));
        Assert.Equal(Color.FromRgb(0x1A, 0x1A, 0x3E), At(191, root.ActualHeight - 120));   // the old window's splitter
        Assert.Equal((Color)d["Fx.Bg"], At(196, root.ActualHeight - 120));
        var open = SurfaceHarness.Descendants(root).OfType<W.Button>().First(b => b.DataContext is NavPageVM { IsSelected: true });
        Assert.Equal((Color)d["Fx.NavSelected"], Snapshot.PixelAt(root, open, offsetX: open.ActualWidth - 4));
        Assert.Equal((double)d["Fx.Nav.SubItemHeight"], open.ActualHeight, 0);
        Assert.DoesNotContain(SurfaceHarness.Descendants(root).OfType<W.TextBlock>(), t => t.IsVisible && t.FontFamily.Source.Contains("Fluent Icons"));
    });

    [Fact]
    public void TheProfile_IsADropdownThatOpensTheProfileMenu() => Sta.Run(() =>
    {
        using var h = Open(AlertsPages.SoundsId);
        var label = SurfaceHarness.Descendants(h.Root).OfType<W.TextBlock>().First(t => t.IsVisible && Loc.GetKey(t) == "L.Eve.ProfileLabel");
        var box = SurfaceHarness.Descendants(h.Root).OfType<W.Button>().First(b => b.IsVisible && ReferenceEquals(b.Command, h.Shell.Frame.ProfileMenuCommand));
        Assert.True(Left(box, h.Root) > Left(label, h.Root));
        Assert.Same(h.Shell.Frame.ProfileMenuCommand, box.Command);
        Assert.Contains(SurfaceHarness.Descendants(box).OfType<W.TextBlock>(), t => t.Text == h.Shell.Vm.ProfileName);
        Assert.Equal((Color)UiStyles.Classic.Dictionary["Fx.Control"], Snapshot.PixelAt(h.Root, box, offsetX: 3));
    });

    [Fact]
    public void TheMode_IsTwoRadioButtons() => Sta.Run(() =>
    {
        using var h = Open(AlertsPages.SoundsId);
        var radios = SurfaceHarness.Descendants(h.Root).OfType<W.RadioButton>().Where(r => r.IsVisible).ToList();
        Assert.Equal(2, radios.Count);
        var simple = radios.Single(r => SurfaceHarness.Descendants(r).OfType<W.TextBlock>().Any(t => Loc.GetKey(t) == "L.S.Shell.Simple"));
        var all = radios.Single(r => r != simple);
        Assert.True(all.IsChecked);
        simple.IsChecked = true;
        Assert.True(h.Shell.Vm.IsSimple);
        Assert.False(all.IsChecked);
        all.IsChecked = true;
        Assert.False(h.Shell.Vm.IsSimple);
    });

    [Fact]
    public void TheHeader_IsTheTitleAlone_InTheAccent_WithASmallHelpButton() => Sta.Run(() =>
    {
        using var h = Open(AlertsPages.SoundsId);
        // The page's name is in the pane too (its entry): the header's is the large one.
        var title = SurfaceHarness.Descendants(h.Root).OfType<W.TextBlock>().Where(t => t.IsVisible && Loc.GetKey(t) == "L.S.Page.alerts.sounds")
            .OrderByDescending(t => t.FontSize).First();
        Assert.Equal((Color)UiStyles.Classic.Dictionary["Fx.Title"], ((SolidColorBrush)title.Foreground).Color);
        Assert.Equal(18.0, title.FontSize);
        Assert.DoesNotContain(SurfaceHarness.Descendants(h.Root).OfType<W.TextBlock>(), t => t.IsVisible && Loc.GetKey(t) == "L.S.Nav.Alerts" && t.Style == h.Shell.FindResource("Fx.Breadcrumb"));
        var help = SurfaceHarness.Descendants(h.Root).OfType<W.Primitives.ToggleButton>().Single(b => b.IsVisible && Equals(b.Content, "?"));
        Assert.Equal((28.0, 24.0), (help.ActualWidth, help.ActualHeight));
        help.IsChecked = true;
        Assert.True(h.Shell.Vm.HelpOpen);
    });

    /// <summary>Review Focus 4: the keyboard reaches the parts in their reading order.</summary>
    [Fact]
    public void TheTabOrder_IsTheReadingOrder() => Sta.Run(() =>
    {
        using var h = Open(AlertsPages.SoundsId);
        Assert.Equal(("Button:|TextBox:|Button:L.S.Nav.Home|Button:L.S.Nav.Clients|Button:L.S.Nav.Thumbnails|Button:L.S.Nav.Alerts"
                      + "|Button:L.S.Page.alerts.events|Button:L.S.Page.alerts.look|Button:L.S.Page.alerts.sounds|Button:L.S.Page.alerts.hub|Button:L.S.Page.alerts.custom"
                      + "|Button:L.S.Nav.Performance|Button:L.S.Nav.Tools|Button:L.S.Nav.App|RadioButton:L.S.Shell.Simple|RadioButton:L.S.Nav.AllSettings|ToggleButton:L.S.Shell.Help").Split('|'),
            TabStops(h));
    });

    private static string Spoken(DependencyObject e) => System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement((UIElement)e)!.GetName();

    /// <summary>The profile button tells a screen reader which profile is active, and the new one after a switch (as
    /// Windows 11's button, named from its content); "Profile:" labels it.</summary>
    [Fact]
    public void TheProfileButton_SpeaksTheCurrentProfile_AndTheNewOneAfterASwitch() => Sta.Run(() =>
    {
        _t.Service.Settings.Profiles["Fixture Mining"] = new EveMultiPreview.Models.Profile();
        using var h = Open(AlertsPages.SoundsId);
        var box = SurfaceHarness.Descendants(h.Root).OfType<W.Button>().First(b => b.IsVisible && ReferenceEquals(b.Command, h.Shell.Frame.ProfileMenuCommand));
        Assert.Contains(h.Shell.Vm.ProfileName, Spoken(box));
        Assert.NotNull(System.Windows.Automation.AutomationProperties.GetLabeledBy(box));
        _t.Service.SwitchProfile("Fixture Mining");
        ShellHarness.Pump(100);
        Assert.Equal("Fixture Mining", h.Shell.Vm.ProfileName);
        Assert.Contains("Fixture Mining", Spoken(box));
    });

    [Fact]
    public void TheModeRadios_AreInAGroupThatSaysWhatTheChoiceIs() => Sta.Run(() =>
    {
        using var h = Open(AlertsPages.SoundsId);
        var group = SurfaceHarness.Descendants(h.Root).OfType<W.GroupBox>().Single(g => g.IsVisible && Loc.GetNameKey(g) == "L.S.Shell.Advanced");
        Assert.Equal(ShellHarness.English()["L.S.Shell.Advanced"], Spoken(group));
        Assert.Equal(System.Windows.Automation.Peers.AutomationControlType.Group,
            System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(group)!.GetAutomationControlType());
        Assert.Equal(2, SurfaceHarness.Descendants(group).OfType<W.RadioButton>().Count(r => r.IsVisible));
        Assert.False(group.Focusable);
    });

    [Fact]
    public void TheHelpButton_IsNamedHelp_NotQuestionMark() => Sta.Run(() =>
    {
        using var h = Open(AlertsPages.SoundsId);
        var help = SurfaceHarness.Descendants(h.Root).OfType<W.Primitives.ToggleButton>().Single(b => b.IsVisible && Equals(b.Content, "?"));
        Assert.Equal(ShellHarness.English()["L.S.Shell.Help"], Spoken(help));
    });

    /// <summary>Hover and keyboard focus never replace the open page's shade; focus adds an edge in the focus colour.
    /// The edge is also read from the template, for a session that gives the off-screen window no keyboard focus.</summary>
    [Fact]
    public void ANavEntry_KeepsItsSelectedShade_WhenFocused_AndShowsAFocusEdge() => Sta.Run(() =>
    {
        using var h = Open(AlertsPages.SoundsId);
        var d = UiStyles.Classic.Dictionary;
        var template = (W.ControlTemplate)((Style)d["Fx.Nav.Entry"]).Setters.OfType<Setter>().Single(x => x.Property == W.Control.TemplateProperty).Value;
        foreach (var trigger in template.Triggers.OfType<Trigger>())
            Assert.DoesNotContain(trigger.Setters.OfType<Setter>(), x => x.TargetName == "Bd" && x.Property == W.Border.BackgroundProperty);
        var focusTrigger = template.Triggers.OfType<Trigger>().Single(t => t.Property == UIElement.IsKeyboardFocusedProperty);
        Assert.Contains(focusTrigger.Setters.OfType<Setter>(), x => x.TargetName == "Edge" && Equals(x.Value, Visibility.Visible));

        var open = SurfaceHarness.Descendants(h.Root).OfType<W.Button>().First(b => b.DataContext is NavPageVM { IsSelected: true });
        System.Windows.Input.Keyboard.Focus(open);
        h.Root.UpdateLayout();
        if (!open.IsKeyboardFocused) return;   // the session gave the off-screen window no keyboard focus: the template check above stands
        Assert.Equal((Color)d["Fx.NavSelected"], Snapshot.PixelAt(h.Root, open, offsetX: open.ActualWidth - 4));
        Assert.Equal((Color)d["Fx.Focus"], Snapshot.PixelAt(h.Root, open, offsetX: 0));
    });

    /// <summary>A row of Classic draws nothing of its own: the group box's inside is the page.</summary>
    [Fact]
    public void ARow_HasNoCard() => Sta.Run(() =>
    {
        using var h = Open(AlertsPages.SoundsId);
        var card = SurfaceHarness.Descendants(h.Shell.SectionList).OfType<W.Border>()
            .First(b => b.IsVisible && b.Style == h.Shell.FindResource("Fx.Card") && b.ActualWidth > 100);
        Assert.Null(card.Background);
        Assert.Equal((Color)UiStyles.Classic.Dictionary["Fx.Bg"], Snapshot.PixelAt(h.Root, card, offsetX: card.ActualWidth - 2));
    });
}
