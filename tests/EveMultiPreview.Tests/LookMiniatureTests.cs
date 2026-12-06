using System.Linq;
using System.Windows;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;
using W = System.Windows.Controls;

namespace EveMultiPreview.Tests;

/// <summary>The S2 carry (UI styles plan S3, Task 1): a look's miniature is made and measured off the window, inside a
/// try. Every look's miniature is made in a window of every look and in the wizard without an error; a miniature WPF
/// cannot make is the look's placeholder and one line of the error log (in a temp folder here). A template that breaks
/// the rule "a trigger true when its template is made sets no DynamicResource" can make WPF throw in a later layout pass
/// (measured while writing plan S3), which kills the test run: that is this class's other purpose.</summary>
public class LookMiniatureTests : IDisposable
{
    private readonly TestSettings _t = new();
    private readonly TempDir _config = new();
    private readonly string _configBefore = AppPaths.ConfigDir;

    public LookMiniatureTests() => AppPaths.Use(_config.Path);

    public void Dispose()
    {
        AppPaths.Use(_configBefore);
        _t.Dispose();
        _config.Dispose();
    }

    public static IEnumerable<object[]> WindowLooks => UiStyles.All.Select(s => new object[] { s.Id });

    /// <summary>Each look's miniature, in a window of each look: made, shown and laid out, nothing logged.</summary>
    [Theory]
    [MemberData(nameof(WindowLooks))]
    public void EveryMiniature_IsMade_InAWindowOfEachLook(string windowLook) => Sta.Run(() =>
    {
        var around = UiStyles.Find(windowLook);
        using var look = around == UiStyles.Current ? null : TestStyles.Use(around);
        int logged = ErrorLog.Shared.Count;
        var sample = new LookSample();
        var panel = new W.StackPanel();
        foreach (var style in UiStyles.All) panel.Children.Add(new W.Border { Width = 268, Child = LookGallery.Miniature(style, sample) });
        var window = TestStyles.Window(UiStyles.Current);
        window.SizeToContent = SizeToContent.WidthAndHeight;
        window.Content = panel;
        window.Show();
        try
        {
            panel.UpdateLayout();
            ShellHarness.Pump(300);
            panel.UpdateLayout();
            Assert.Equal(logged, ErrorLog.Shared.Count);
            foreach (W.Border card in panel.Children)
            {
                Assert.IsType<PreviewHost>(card.Child);
                var toggle = SurfaceHarness.Descendants(card).OfType<W.CheckBox>().First();
                Assert.True(toggle.ActualWidth > 0, "the setting's on/off control was laid out");
            }
        }
        finally { window.Close(); }
    });

    /// <summary>The wizard's step 2, where the miniatures threw: every look's card is built, nothing logged.</summary>
    [Fact]
    public void TheWizard_ShowsEveryLooksMiniature_WithoutAnError() => Sta.Run(() =>
    {
        int logged = ErrorLog.Shared.Count;
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var wizard = h.Show(new SetupWizard(_t.Service));
        var gallery = (LookGallery)((W.ContentControl)wizard.FindName("LookHost")).Content;
        wizard.ShowStep(2);
        for (int i = 0; i < 40 && !UiStyles.All.All(gallery.IsBuilt); i++) ShellHarness.Pump(100);
        wizard.UpdateLayout();
        Assert.Equal(logged, ErrorLog.Shared.Count);
        Assert.All(UiStyles.All, s => Assert.True(gallery.IsBuilt(s), $"`{s.Id}` still shows its placeholder"));
    });

    /// <summary>A template WPF cannot make: the miniature is the look's placeholder and one line of the error log.</summary>
    [Fact]
    public void AMiniatureThatCannotBeMade_IsThePlaceholder_AndALineOfTheErrorLog() => Sta.Run(() =>
    {
        var broken = ProbeStyle.Like("t-broken-preview", usesFluent: false,
            d => d["Fx.Preview"] = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(Unmeasurable)) });
        int logged = ErrorLog.Shared.Count;
        var made = LookGallery.Miniature(broken, new LookSample());
        Assert.IsNotType<PreviewHost>(made);
        Assert.Equal(logged + 1, ErrorLog.Shared.Count);
    });

    /// <summary>An element whose measure always fails, as a template WPF cannot make does.</summary>
    public sealed class Unmeasurable : FrameworkElement
    {
        protected override System.Windows.Size MeasureOverride(System.Windows.Size availableSize) =>
            throw new InvalidOperationException("a template WPF cannot make");
    }
}
