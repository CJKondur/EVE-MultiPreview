using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using EveMultiPreview.SettingsUi;
using Control = System.Windows.Controls.Control;

namespace EveMultiPreview.Tests;

/// <summary>Spec §8.1: the settings window is parts placed by a layout template of the look. Windows 11's template is
/// today's layout: the parity pass holds its pixels, these its keyboard path and its scale.</summary>
public class ShellPartsTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();

    private static IEnumerable<DependencyObject> Tree(DependencyObject node)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            yield return child;
            foreach (var d in Tree(child)) yield return d;
        }
    }

    /// <summary>The window's tab stops outside the page and the help pane, in the order the keyboard reaches them: the
    /// type and the key of the text that names each.</summary>
    private static List<string> TabStops(ShellHarness h)
    {
        var page = h.Shell.PageScroller;
        var inPage = new HashSet<DependencyObject>(Tree(page)) { page };
        var help = (DependencyObject)h.Shell.Frame.Help!;
        var inHelp = new HashSet<DependencyObject>(Tree(help)) { help };
        return Tree(h.Root).OfType<UIElement>()
            .Where(c => c.IsVisible && c.Focusable && KeyboardNavigation.GetIsTabStop(c) && !inPage.Contains(c) && !inHelp.Contains(c))
            .Select(c => c.GetType().Name + ":" + (Loc.GetKey(c) ?? Tree(c).OfType<TextBlock>().Select(t => Loc.GetKey(t)).FirstOrDefault(k => k != null)
                                                   ?? (c as ContentControl)?.Content as string ?? ""))
            .ToList();
    }

    /// <summary>Review Focus 1: the shell's keyboard path is today's. Measured at 6a9182f while writing plan S1.</summary>
    [Theory]
    [InlineData("home", "Button:L.S.Shell.Profile|TextBox:|CheckBox:L.S.On|Button:L.S.Nav.App|Button:L.S.Nav.Home|Button:L.S.Nav.Clients|Button:L.S.Nav.Thumbnails|Button:L.S.Nav.Alerts|Button:L.S.Nav.Performance|Button:L.S.Nav.Tools|ToggleButton:?")]
    [InlineData("alerts.sounds", "Button:L.S.Shell.Profile|TextBox:|CheckBox:L.S.On|Button:L.S.Nav.App|Button:L.S.Nav.Home|Button:L.S.Nav.Clients|Button:L.S.Nav.Thumbnails|Button:L.S.Nav.Alerts|Button:L.S.Page.alerts.events|Button:L.S.Page.alerts.look|Button:L.S.Page.alerts.sounds|Button:L.S.Page.alerts.hub|Button:L.S.Page.alerts.custom|Button:L.S.Nav.Performance|Button:L.S.Nav.Tools|Button:L.S.Nav.Alerts|ToggleButton:?")]
    [InlineData("app.general", "Button:L.S.Shell.Profile|TextBox:|CheckBox:L.S.On|Button:L.S.Nav.App|Button:L.S.Page.app.general|Button:L.S.Page.app.look|Button:L.S.Page.app.profiles|Button:L.S.Page.app.about|Button:L.S.Page.app.diagnostics|Button:L.S.Nav.Home|Button:L.S.Nav.Clients|Button:L.S.Nav.Thumbnails|Button:L.S.Nav.Alerts|Button:L.S.Nav.Performance|Button:L.S.Nav.Tools|Button:L.S.Nav.App|ToggleButton:?")]
    public void TheTabOrder_IsTodays(string pageId, string expected) => Sta.Run(() =>
    {
        using var h = new ShellHarness(_t.Service, ShellHarness.English());
        h.Open(pageId);
        Assert.Equal(expected.Split('|'), TabStops(h));
    });

    /// <summary>Review Focus 5: the UI size (75 % to 167 %) scales the frame, and the minimum width with it.</summary>
    [Fact]
    public void TheUiSize_ScalesTheFrame_AndTheMinimumWidth() => Sta.Run(() =>
    {
        _t.Service.Settings.SettingsUiFontSize = 15;   // 15 / 12 = 1.25
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), width: 1300);
        Assert.Same(h.Shell.Frame, h.Root);
        var scale = Assert.IsType<ScaleTransform>(h.Shell.Frame.LayoutTransform);
        Assert.Equal((1.25, 1.25), (scale.ScaleX, scale.ScaleY));
        Assert.Equal(Math.Min(SettingsShell.ClosedMinWidth * 1.25, SystemParameters.WorkArea.Width), h.Shell.MinWidth);
    });

    /// <summary>Spec §8.1: the window's XAML names nothing and holds no layout; the frame's template is the look's.</summary>
    [Fact]
    public void TheWindow_IsAFrame_PlacedByTheLooksTemplate() => Sta.Run(() =>
    {
        var xaml = File.ReadAllText(RepoPaths.File("SettingsUi", "SettingsShell.xaml"));
        Assert.DoesNotContain("x:Name", xaml);
        Assert.DoesNotContain("<Grid", xaml);
        Assert.DoesNotContain("FindName(", File.ReadAllText(RepoPaths.File("SettingsUi", "SettingsShell.xaml.cs")));
        using var h = new ShellHarness(_t.Service, ShellHarness.English());
        Assert.Same(h.Shell.FindResource("Fx.Shell"), h.Shell.Frame.Template);
        Assert.Same(h.Shell.PageScroller, h.Shell.Frame.Page);
        Assert.Same(h.Shell.SectionList, h.Shell.PageScroller.Content);
    });
}
