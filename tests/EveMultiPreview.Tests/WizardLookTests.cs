using System.Linq;
using System.Windows;
using System.Windows.Media;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;
using Button = System.Windows.Controls.Button;
using ButtonBase = System.Windows.Controls.Primitives.ButtonBase;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;
using W = System.Windows.Controls;

namespace EveMultiPreview.Tests;

/// <summary>UI styles spec §9.3: the wizard's new step 2, "Pick a look": the gallery of App settings › Look, four cards to
/// a row, the saved look picked (a new install's: Classic, Task 13). A pick restyles the wizard at once; Done saves it;
/// closed without Done, the look it opened with comes back. The wizard has six steps and is 720 wide (O22).</summary>
public class WizardLookTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();

    private static LookGallery Gallery(Window w) => SurfaceHarness.Descendants(w).OfType<LookGallery>().Single();

    private static void Click(Window w, string name) =>
        ((Button)w.FindName(name)).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    [Fact]
    public void StepTwo_IsTheGallery_FourCardsToARow_WithTheSavedLookPicked() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var wizard = h.Show(new SetupWizard(_t.Service));
        Assert.Equal((6, 720.0), (SetupWizard.StepCount, wizard.Width));
        wizard.ShowStep(2);
        wizard.UpdateLayout();
        Assert.Contains(SurfaceHarness.Descendants(wizard).OfType<W.TextBlock>(), t => t.IsVisible && t.Text == "Pick a look");
        var gallery = Gallery(wizard);
        Assert.True(gallery.IsVisible);
        Assert.Equal(UiStyles.All, gallery.Cards.Select(c => c.Tag));
        Assert.True(gallery.CardOf(UiStyles.Find(_t.Service.Settings.UiStyle)).IsChecked);
        var card = gallery.Cards[0];
        var each = card.ActualWidth + card.Margin.Left + card.Margin.Right;
        Assert.True(4 * each <= gallery.ActualWidth + 0.5 && 5 * each > gallery.ActualWidth,
            $"{gallery.ActualWidth:F0} px hold {(int)(gallery.ActualWidth / each)} cards of {each:F0} px in a row, not four");
        wizard.ShowStep(3);
        Assert.True(((W.RadioButton)wizard.FindName("CardDual")).IsVisible);   // the thumbnail size, one step later
    });

    /// <summary>A player's report: with Terminal picked, its large type cut most of the cards' descriptions. Every look,
    /// picked in the open wizard, shows every description whole, and the cards keep one size.</summary>
    [Theory]
    [InlineData("en")]
    [InlineData("de")]
    public void EveryLook_ShowsEveryDescriptionWhole(string lang) => Sta.Run(() =>
    {
        _t.Service.Settings.UiStyle = UiStyles.Current.Id;
        using var h = new SurfaceHarness(SurfaceHarness.Catalog(lang));
        var wizard = h.Show(new SetupWizard(_t.Service));
        wizard.ShowStep(2);
        wizard.UpdateLayout();
        var opened = UiStyles.Current;
        var problems = new System.Collections.Generic.List<string>();
        double classic = 0;
        try
        {
            foreach (var look in UiStyles.All.Append(UiStyles.Classic))   // and back to small type after the large
            {
                Gallery(wizard).CardOf(look).IsChecked = true;
                wizard.UpdateLayout();
                var cards = Gallery(wizard).Cards;
                foreach (var card in cards)
                {
                    var words = h.Strings["L.S.Style." + ((UiStyle)card.Tag).Id + ".Desc"];
                    var text = SurfaceHarness.Descendants(card).OfType<W.TextBlock>().Single(t => t.Text == words);
                    var whole = new W.TextBlock { Text = words, FontFamily = text.FontFamily, FontSize = text.FontSize, FontWeight = text.FontWeight, TextWrapping = TextWrapping.Wrap };
                    whole.Measure(new System.Windows.Size(text.ActualWidth, double.PositiveInfinity));
                    if (text.ActualHeight + 0.5 < whole.DesiredSize.Height) problems.Add($"{look.Id}: {words}");
                }
                problems.AddRange(SurfaceHarness.CutOff(wizard).Select(t => $"{look.Id} cuts: {t}"));
                if (cards.Max(c => c.ActualHeight) - cards.Min(c => c.ActualHeight) > 0.5) problems.Add($"{look.Id}: cards of different heights");
                if (look == UiStyles.Classic && classic == 0) classic = cards[0].ActualHeight;
                else if (look == UiStyles.Classic && Math.Abs(cards[0].ActualHeight - classic) > 0.5) problems.Add("the cards stay high after a look with large type");
                if (lang == "en") Snapshot.Save((FrameworkElement)wizard.Content, "wizard-look-" + look.Id);
            }
        }
        finally { UiStyles.Set(opened); }
        Assert.True(problems.Count == 0, string.Join(" | ", problems));
    });

    [Fact]
    public void APick_RestylesTheWizard_AndDoneSavesIt() => Sta.Run(() =>
    {
        _t.Service.Settings.UiStyle = UiStyles.Current.Id;   // the wizard opens in the saved look, as App makes it
        var before = _t.Service.Settings.UiStyle;
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var wizard = h.Show(new SetupWizard(_t.Service));
        var other = UiStyles.All.First(s => s != UiStyles.Current);
        try
        {
            wizard.ShowStep(2);
            wizard.UpdateLayout();
            Gallery(wizard).CardOf(other).IsChecked = true;
            Assert.Same(other, UiStyles.Current);
            wizard.UpdateLayout();
            Assert.Equal((Color)other.Dictionary["Fx.CardColor"], ((SolidColorBrush)((W.DockPanel)wizard.Content).Background).Color);
            Assert.Equal(before, _t.Service.Settings.UiStyle);   // saved at Done, with the rest
            wizard.ShowStep(SetupWizard.StepCount);
            Click(wizard, "BtnNext");
            Assert.Equal(other.Id, _t.Service.Settings.UiStyle);
            Assert.True(_t.Service.Settings.SetupCompleted);
            Assert.Same(other, UiStyles.Current);                 // Done keeps the look
        }
        finally { UiStyles.Set(UiStyles.Windows11); }
    });

    /// <summary>Spec §9.3: a new install's wizard shows Classic picked, and Done saves it.</summary>
    [Fact]
    public void ANewInstall_SeesClassicPicked() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var wizard = h.Show(new SetupWizard(_t.Service));
        wizard.ShowStep(2);
        wizard.UpdateLayout();
        Assert.True(Gallery(wizard).CardOf(UiStyles.Classic).IsChecked);
        wizard.ShowStep(SetupWizard.StepCount);
        Click(wizard, "BtnNext");
        Assert.Equal("classic", _t.Service.Settings.UiStyle);
    });

    [Fact]
    public void ClosedWithoutDone_TheLookItOpenedWithComesBack_AndNothingIsSaved() => Sta.Run(() =>
    {
        _t.Service.Settings.UiStyle = UiStyles.Current.Id;   // the wizard opens in the saved look, as App makes it
        var before = _t.Service.Settings.UiStyle;
        var opened = UiStyles.Current;
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var wizard = h.Show(new SetupWizard(_t.Service));
        var other = UiStyles.All.First(s => s != opened);
        try
        {
            wizard.ShowStep(2);
            wizard.UpdateLayout();
            Gallery(wizard).CardOf(other).IsChecked = true;
            Assert.Same(other, UiStyles.Current);
            wizard.Close();
            Assert.Same(opened, UiStyles.Current);
            Assert.Equal(before, _t.Service.Settings.UiStyle);
            Assert.False(_t.Service.Settings.SetupCompleted);
        }
        finally { UiStyles.Set(UiStyles.Windows11); }
    });

    /// <summary>A 1366x768 screen at 125 % has a work area about 580 DIP high; the wizard never grows past it, and Back,
    /// Next and Done stay on it, with the gallery scrolling inside. German and Russian have the longest sub-lines: the
    /// gallery is the star row of its step, so it gets what they leave, with no estimate of the chrome (S3F-I3).</summary>
    [Theory]
    [InlineData(580, true, "en")]    // from five looks on the gallery is two rows, and at 580 its second row scrolls
    [InlineData(400, true, "en")]
    [InlineData(580, true, "de")]
    [InlineData(400, true, "de")]
    [InlineData(580, true, "ru")]
    [InlineData(400, true, "ru")]
    public void OnASmallScreen_StepTwoFitsTheWorkArea_AndTheFooterStaysOnIt(double workArea, bool scrolls, string lang) => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog(lang));
        var wizard = h.Show(new SetupWizard(_t.Service, workArea));
        wizard.ShowStep(2);
        ShellHarness.Pump(150);
        wizard.UpdateLayout();
        var next = (Button)wizard.FindName("BtnNext");
        var bottom = next.TranslatePoint(new Point(0, next.ActualHeight), wizard).Y;
        Assert.True(wizard.ActualHeight <= workArea + 0.5, $"the wizard is {wizard.ActualHeight:F0} DIP high on a work area of {workArea}");
        Assert.True(next.IsVisible && bottom <= wizard.ActualHeight, $"Next ends at {bottom:F0} of {wizard.ActualHeight:F0}");
        var scroll = (W.ScrollViewer)wizard.FindName("LookScroll");
        var scrollBottom = scroll.TranslatePoint(new Point(0, scroll.ActualHeight), wizard).Y;
        var footerTop = next.TranslatePoint(new Point(0, 0), wizard).Y;
        Assert.True(scrollBottom <= footerTop, $"the gallery ends at {scrollBottom:F0}, the footer starts at {footerTop:F0}");
        Assert.True((scroll.ScrollableHeight > 0) == scrolls, "the gallery scrolls inside its row");
    });

    [Fact]
    public void OnABigScreen_StepTwoKeepsItsHeight() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var wizard = h.Show(new SetupWizard(_t.Service, 1000));
        wizard.ShowStep(2);
        ShellHarness.Pump(150);
        wizard.UpdateLayout();
        Assert.Equal(460.0, ((W.ScrollViewer)wizard.FindName("LookScroll")).MaxHeight);
    });

    /// <summary>S3F-m15: a look picked in step 2 stays picked when the player goes on and comes back.</summary>
    [Fact]
    public void NextThenBack_KeepsThePick() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var wizard = h.Show(new SetupWizard(_t.Service));
        var other = UiStyles.All.First(s => s != UiStyles.Current && s != UiStyles.Classic);
        try
        {
            wizard.ShowStep(2);
            wizard.UpdateLayout();
            Gallery(wizard).CardOf(other).IsChecked = true;
            Click(wizard, "BtnNext");
            Assert.Equal(3, wizard.CurrentStep);
            Click(wizard, "BtnBack");
            Assert.Equal(2, wizard.CurrentStep);
            wizard.UpdateLayout();
            Assert.True(Gallery(wizard).CardOf(other).IsChecked);
            Assert.Equal(new[] { other }, Gallery(wizard).Cards.Where(c => c.IsChecked == true).Select(c => (UiStyle)c.Tag));
            Assert.Same(other, UiStyles.Current);
        }
        finally { UiStyles.Set(UiStyles.Windows11); }
    });

    [Fact]
    public void ASaveThatThrows_LeavesTheLookUnkept_AndClosingBringsTheOpenedLookBack() => Sta.Run(() =>
    {
        _t.Service.Settings.UiStyle = UiStyles.Current.Id;   // the wizard opens in the saved look, as App makes it
        var opened = UiStyles.Current;
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var wizard = h.Show(new SetupWizard(_t.Service));
        var other = UiStyles.All.First(s => s != opened);
        try
        {
            wizard.ShowStep(2);
            wizard.UpdateLayout();
            Gallery(wizard).CardOf(other).IsChecked = true;
            Assert.Same(other, UiStyles.Current);
            _t.Service.SaveCompleted += _ => throw new InvalidOperationException("the disk said no");
            wizard.ShowStep(SetupWizard.StepCount);
            Assert.Throws<InvalidOperationException>(() => Click(wizard, "BtnNext"));
            wizard.Close();
            Assert.Same(opened, UiStyles.Current);
        }
        finally { UiStyles.Set(UiStyles.Windows11); }
    });
}
