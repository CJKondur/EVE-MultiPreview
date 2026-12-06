using System.Linq;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;
using EveMultiPreview.SettingsUi;
using Color = System.Windows.Media.Color;
using W = System.Windows.Controls;

namespace EveMultiPreview.Tests;

/// <summary>UI styles spec §9.2 and §16, "scoped previews": in a window of either look, each card's miniature draws its
/// own look's colours and resolves its own look's controls; and it is inert.</summary>
public class LookPreviewTests
{
    private static Window Shown(LookGallery gallery)
    {
        var window = TestStyles.Window(UiStyles.Current);
        window.SizeToContent = SizeToContent.WidthAndHeight;
        window.Content = gallery;
        window.Show();
        gallery.UpdateLayout();
        ShellHarness.Pump(400);
        for (int i = 0; i < 40 && !UiStyles.All.All(gallery.IsBuilt); i++) ShellHarness.Pump(100);   // one card per idle moment
        gallery.UpdateLayout();
        return window;
    }

    private static FrameworkElement Miniature(W.RadioButton card) =>
        SurfaceHarness.Descendants(card).OfType<PreviewHost>().Single().Child is W.Viewbox box ? (FrameworkElement)box.Child : throw new Xunit.Sdk.XunitException("no miniature");

    public static IEnumerable<object[]> WindowLooks => UiStyles.All.Select(s => new object[] { s.Id });

    [Theory]
    [MemberData(nameof(WindowLooks))]
    public void EachMiniature_ShowsItsOwnLook_InAWindowOfEitherLook(string windowLook) => Sta.Run(() =>
    {
        var around = UiStyles.Find(windowLook);
        using var look = around == UiStyles.Current ? null : TestStyles.Use(around);
        var gallery = new LookGallery(() => windowLook, _ => { });
        var window = Shown(gallery);
        try
        {
            var root = (FrameworkElement)window.Content;
            foreach (var card in gallery.Cards)
            {
                var style = (UiStyle)card.Tag;
                var miniature = Miniature(card);
                var page = SurfaceHarness.Descendants(miniature).OfType<W.StackPanel>().First();
                Assert.Equal((Color)style.Dictionary["Fx.Bg"], ((SolidColorBrush)page.Background).Color);
                var slider = SurfaceHarness.Descendants(miniature).OfType<W.Slider>().Single();
                var expected = style.UsesFluent ? style.Controls![typeof(W.Slider)]
                    : style.Dictionary.Contains(typeof(W.Slider)) ? style.Dictionary[typeof(W.Slider)] : UiStyles.Kit[typeof(W.Slider)];
                Assert.Same(expected, slider.FindResource(typeof(W.Slider)));
                foreach (var key in new[] { "Fx.Nav.Page", "Fx.SectionTitle", "Fx.Card.Toggle", "Fx.Card.Slider" })
                    Assert.Same(style.Dictionary.Contains(key) ? style.Dictionary[key] : UiStyles.Base[key], miniature.FindResource(key));
                var text = SurfaceHarness.Descendants(miniature).OfType<W.TextBlock>().First(t => t.IsVisible && Loc.GetKey(t) == "L.S.Sec.alerts.sounds.main");
                Assert.Equal((Color)style.Dictionary["Fx.SectionText"], ((SolidColorBrush)text.Foreground).Color);
                Assert.Equal(style.Dictionary["Fx.Size.Section"], text.FontSize);
            }
        }
        finally { window.Close(); }
    });

    /// <summary>Spec §9.2: the miniature takes no mouse and no keyboard, and a screen reader does not see into it; the
    /// card around it is the control.</summary>
    [Fact]
    public void AMiniature_IsInert() => Sta.Run(() =>
    {
        var gallery = new LookGallery(() => null, _ => { });
        var window = Shown(gallery);
        try
        {
            foreach (var card in gallery.Cards)
            {
                var host = SurfaceHarness.Descendants(card).OfType<PreviewHost>().Single();
                Assert.False(host.IsHitTestVisible);
                Assert.Equal(KeyboardNavigationMode.None, KeyboardNavigation.GetTabNavigation(host));
                var peer = UIElementAutomationPeer.CreatePeerForElement(card)!;
                var seen = new List<AutomationPeer>();
                void Walk(AutomationPeer p) { p.ResetChildrenCache(); foreach (var c in p.GetChildren() ?? new List<AutomationPeer>()) { seen.Add(c); Walk(c); } }
                Walk(peer);
                Assert.DoesNotContain(seen, p => p.GetAutomationControlType() is AutomationControlType.Slider or AutomationControlType.CheckBox
                                                 or AutomationControlType.ComboBox or AutomationControlType.Edit or AutomationControlType.Button);
            }
        }
        finally { window.Close(); }
    });

    /// <summary>Spec §5.3: a look without Fluent, scoped in a Windows 11 window, hides Fluent's styles of the types the kit
    /// has none of (a TextBlock, a Label, a Window): Fluent does not reach in.</summary>
    [Fact]
    public void AScopedLookWithoutFluent_KeepsFluentOut() => Sta.Run(() =>
    {
        var window = TestStyles.Window(UiStyles.Windows11);
        var inside = new W.TextBlock();
        var scope = new W.Border { Child = inside };
        UiStyles.Scope(scope, UiStyles.Classic);
        window.Content = scope;
        window.Show();
        try
        {
            // The window's own Fluent (not UiStyles.Windows11.Controls: the window holds another instance of it, so a
            // comparison with that one passes whether or not Fluent reaches in; measured with the Blank styles taken out).
            Assert.NotNull(window.Resources[typeof(W.TextBlock)]);
            Assert.NotSame(window.Resources[typeof(W.TextBlock)], inside.FindResource(typeof(W.TextBlock)));
            Assert.NotSame(window.Resources[typeof(W.CheckBox)], inside.FindResource(typeof(W.CheckBox)));
            Assert.Same(UiStyles.Kit[typeof(W.CheckBox)], inside.FindResource(typeof(W.CheckBox)));
            Assert.Equal((Color)UiStyles.Classic.Dictionary["Fx.Text"], ((SolidColorBrush)inside.Foreground).Color);
        }
        finally { window.Close(); }
    });
}
