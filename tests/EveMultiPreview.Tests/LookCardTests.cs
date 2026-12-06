using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;
using Xunit.Abstractions;
using Color = System.Windows.Media.Color;
using W = System.Windows.Controls;

namespace EveMultiPreview.Tests;

/// <summary>Fix round D of plan S4 (the owner, 2026-10-17). "In the Look section can we have the theme cards all the same
/// just to make it look more uniform": every gallery card, on App settings › Look and in the wizard, is the same size, and
/// so is every card's preview box, whatever look the window is in. "On the Classic default theme the App settings moves up
/// below All settings while all the other themes it stays in the bottom left corner": App settings stays docked at the
/// bottom of the navigation pane in every look, at every window height. And two of Ink's findings (Task 10's review): its
/// dropdown's list has an edge all round, and a focused control at a row's right end shows its whole focus ring.</summary>
public class LookCardTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly TestSettings _t = new();
    public LookCardTests(ITestOutputHelper output) => _out = output;
    public void Dispose() => _t.Dispose();

    /// <summary>Window looks that lay a card out differently: Classic and Windows 11 (the parity pair), a flat look with a
    /// smaller type (Compact), the rounded one, the drawn one and Ink; with the page's card width and the wizard's.</summary>
    public static IEnumerable<object[]> WindowLooksAndWidths =>
        from look in new[] { "classic", "windows11", "compact", "capsule", "blueprint", "ink" }
        from width in new[] { 268.0, 152.0 }
        select new object[] { look, width };

    public static IEnumerable<object[]> Looks => UiStyles.All.Select(s => new object[] { s.Id });

    private static FrameworkElement PreviewBox(W.RadioButton card) => (FrameworkElement)((W.StackPanel)card.Content).Children[0];

    private static Rect In(FrameworkElement element, Visual root) =>
        element.TransformToAncestor(root).TransformBounds(new Rect(element.RenderSize));

    /// <summary>The cards and their preview boxes, measured: one width and one height each (half a pixel of rounding).</summary>
    private void AllTheSame(LookGallery gallery, string where)
    {
        foreach (var card in gallery.Cards)
        {
            var miniature = SurfaceHarness.Descendants(card).OfType<W.Viewbox>().FirstOrDefault()?.Child as FrameworkElement;
            _out.WriteLine($"{where} {((UiStyle)card.Tag).Id}: card {card.ActualWidth:F1} x {card.ActualHeight:F1}, preview "
                           + $"{PreviewBox(card).ActualWidth:F1} x {PreviewBox(card).ActualHeight:F1}, miniature "
                           + (miniature == null ? "-" : $"{miniature.DesiredSize.Width:F0} x {miniature.DesiredSize.Height:F0}"));
        }
        static string Spread(IEnumerable<double> values) => $"{values.Min():F1} to {values.Max():F1}";
        static bool One(IEnumerable<double> values) => values.Max() - values.Min() <= 0.5;
        var cards = gallery.Cards;
        Assert.True(One(cards.Select(c => c.ActualWidth)), $"{where}: the cards are {Spread(cards.Select(c => c.ActualWidth))} px wide");
        Assert.True(One(cards.Select(c => c.ActualHeight)), $"{where}: the cards are {Spread(cards.Select(c => c.ActualHeight))} px high");
        var boxes = cards.Select(PreviewBox).ToList();
        Assert.True(One(boxes.Select(b => b.ActualWidth)), $"{where}: the preview boxes are {Spread(boxes.Select(b => b.ActualWidth))} px wide");
        Assert.True(One(boxes.Select(b => b.ActualHeight)), $"{where}: the preview boxes are {Spread(boxes.Select(b => b.ActualHeight))} px high");
        Assert.True(boxes[0].ActualHeight > 40, $"{where}: a preview box of {boxes[0].ActualHeight:F0} px shows nothing");
    }

    /// <summary>The owner's first request: in a window of each of these looks, with the page's cards and the wizard's,
    /// every card and every preview box has one size. The current card (Ink's here, not the first) is not taller.</summary>
    [Theory]
    [MemberData(nameof(WindowLooksAndWidths))]
    public void EveryCard_IsTheSameSize_WithTheSamePreviewBox(string windowLook, double cardWidth) => Sta.Run(() =>
    {
        var style = UiStyles.Find(windowLook);
        using var look = style == UiStyles.Current ? null : TestStyles.Use(style);
        var gallery = new LookGallery(() => UiStyles.Ink.Id, _ => { }, cardWidth);
        var window = TestStyles.Window(style);
        window.Width = 1200;
        window.SizeToContent = SizeToContent.Height;
        window.Content = gallery;
        window.Show();
        try
        {
            for (int i = 0; i < 50 && !UiStyles.All.All(gallery.IsBuilt); i++) ShellHarness.Pump(100);
            Assert.All(UiStyles.All, s => Assert.True(gallery.IsBuilt(s), s.Id + " is still a placeholder"));
            gallery.UpdateLayout();
            AllTheSame(gallery, $"{windowLook} at {cardWidth}");
            // A uniform grid: the cards of a row share their top, and a row below starts where the row above ends.
            var tops = gallery.Cards.Select(c => Math.Round(In(c, gallery).Top, 1)).Distinct().OrderBy(t => t).ToList();
            Assert.True(tops.Count >= 2, $"{windowLook} at {cardWidth}: the cards did not wrap into rows in 1200 px");
            var pitch = tops.Zip(tops.Skip(1), (a, b) => b - a).ToList();
            Assert.True(pitch.Max() - pitch.Min() <= 0.5, $"{windowLook} at {cardWidth}: rows {string.Join(", ", pitch.Select(p => p.ToString("F1")))} px apart");
        }
        finally { window.Close(); }
    });

    /// <summary>The same in the wizard's step 2, in two looks.</summary>
    [Theory]
    [InlineData("classic")]
    [InlineData("ink")]
    public void TheWizardsCards_AreTheSameSize(string id) => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"), style: UiStyles.Find(id));
        var wizard = h.Show(new SetupWizard(_t.Service));
        var gallery = (LookGallery)((W.ContentControl)wizard.FindName("LookHost")).Content;
        wizard.ShowStep(2);
        wizard.UpdateLayout();
        ShellHarness.WaitForEveryMiniature(wizard);
        wizard.UpdateLayout();
        AllTheSame(gallery, $"wizard in {id}");
    });

    /// <summary>The owner's second request: in every look, App settings stays docked at the bottom of the navigation pane,
    /// whatever the window's height. Its distance from the window's bottom edge is the same in a short window and in a
    /// tall one, and it is near that edge (only the Simple / All settings switch, and in Blueprint the profile, are under
    /// it). Classic had it at the end of the scrolled list, under the last group.</summary>
    [Theory]
    [MemberData(nameof(Looks))]
    public void AppSettings_StaysDockedAtTheBottom_AtEveryHeight(string id) => Sta.Run(() =>
    {
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), style: UiStyles.Find(id));
        h.Open("app.general");
        var app = SurfaceHarness.Descendants(h.Root).OfType<W.ContentControl>()
            .Single(c => c.IsVisible && ReferenceEquals(c.Content, h.Shell.Vm.AppGroup));
        double Below(double height)
        {
            h.Shell.Height = height;
            h.Root.UpdateLayout();
            return h.Root.ActualHeight - In(app, h.Root).Bottom;
        }
        double shortWindow = Below(700), tallWindow = Below(1000);
        _out.WriteLine($"{id}: App settings ends {shortWindow:F0} px above the bottom at 700, {tallWindow:F0} px at 1000");
        Assert.True(Math.Abs(tallWindow - shortWindow) <= 2,
            $"{id}: App settings ends {shortWindow:F0} px above the window's bottom at 700 px high and {tallWindow:F0} px at 1000: not docked");
        Assert.InRange(tallWindow, 0, 160);
    });

    /// <summary>Ink (Task 10's review, Important 1): the dropdown's list has an edge on all four sides. Its looks' control
    /// line is an underline and its card line is 0, so the list was a white box on the white page with no edge.</summary>
    [Fact]
    public void Ink_TheDropdownsList_HasAnEdgeAllRound() => Sta.Run(() =>
    {
        using var look = TestStyles.Use(UiStyles.Ink);
        var combo = new W.ComboBox { ItemsSource = new[] { "One", "Two" } };
        var window = TestStyles.Window(UiStyles.Ink);
        window.Content = combo;
        window.Show();
        try
        {
            combo.ApplyTemplate();
            window.UpdateLayout();
            var popup = (System.Windows.Controls.Primitives.Popup)combo.Template.FindName("PART_Popup", combo);
            var frame = ((W.Panel)popup.Child).Children.OfType<W.Border>().First();
            var edge = frame.BorderThickness;
            Assert.True(edge.Left >= 1 && edge.Top >= 1 && edge.Right >= 1 && edge.Bottom >= 1, $"the list's edge is {edge}");
            Assert.Equal((Color)UiStyles.Ink.Dictionary["Fx.FlyoutBorder"], ((SolidColorBrush)frame.BorderBrush).Color);
        }
        finally { window.Close(); }
    });

    /// <summary>Ink (Task 10's review, Important 2): a section's rows are clipped (the last row's hairline), and a control
    /// at a row's right end draws its keyboard focus ring 3 px outside itself: with the keyboard on it, everything it draws
    /// is inside the clip.</summary>
    [Theory]
    [InlineData("alerts.sounds")]
    [InlineData("app.general")]
    public void Ink_AFocusedControlAtARowsEnd_ShowsItsWholeRing(string page) => Sta.Run(() =>
    {
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), style: UiStyles.Ink);
        h.Open(page);
        var clips = SurfaceHarness.Descendants(h.Shell.SectionList).OfType<W.Border>().Where(b => b.ClipToBounds && b.IsVisible).ToList();
        Assert.NotEmpty(clips);
        int reached = 0;
        var cut = new List<string>();
        foreach (var clip in clips)
            foreach (var control in SurfaceHarness.Descendants(clip).OfType<W.Control>()
                         .Where(c => c.IsVisible && c.Focusable && c.ActualWidth > 0 && c is W.CheckBox or W.Button or W.ComboBox or W.TextBox or W.Slider)
                         .ToList())
            {
                if (clip.ActualWidth - In(control, clip).Right > 6) continue;   // not at the row's right end
                Assert.True(control.Focus(), $"{control.GetType().Name} took no keyboard focus");
                h.Root.UpdateLayout();
                var drawn = SurfaceHarness.Descendants(control).OfType<FrameworkElement>().Where(e => e.IsVisible && e.ActualWidth > 0)
                    .Select(e => In(e, clip)).Aggregate(In(control, clip), Rect.Union);
                reached++;
                if (drawn.Right > clip.ActualWidth + 0.5 || drawn.Left < -0.5)
                    cut.Add($"{control.GetType().Name} draws to {drawn.Right:F1} of {clip.ActualWidth:F1} px");
            }
        Assert.True(reached > 0, "no control at a row's right end on " + page);
        Assert.True(cut.Count == 0, $"{cut.Count} of {reached} focus rings are cut: " + string.Join("; ", cut.Distinct()));
    });
}
