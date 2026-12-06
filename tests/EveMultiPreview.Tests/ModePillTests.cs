using System.Linq;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Media;
using EveMultiPreview.SettingsUi;
using Xunit.Abstractions;
using W = System.Windows.Controls;

namespace EveMultiPreview.Tests;

/// <summary>UI styles plan S3, fix round B: the Simple / All settings pill (a pair of radio buttons whose picked one is
/// checked when its template is made) in the real settings window, and Carbon's two fixes beside it (the "// " a screen
/// reader must not read, a pill that wraps in a long language).</summary>
public class ModePillTests : IDisposable
{
    private readonly TestSettings _t = new();
    private readonly ITestOutputHelper _out;
    public ModePillTests(ITestOutputHelper output) => _out = output;
    public void Dispose() => _t.Dispose();

    private static List<W.RadioButton> Pill(FrameworkElement root) =>
        LookUsabilityTests.ModePill(root);

    private static byte[] Pixels(FrameworkElement e)
    {
        var bitmap = Snapshot.Render(e);
        var bytes = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
        bitmap.CopyPixels(bytes, bitmap.PixelWidth * 4, 0);
        return bytes;
    }

    private static void Settle(FrameworkElement root)
    {
        root.UpdateLayout();
        ShellHarness.Pump(80);
        root.UpdateLayout();
    }

    /// <summary>LookTriggerRuleTests lists Kit.Segment, Kit.Segment.Slant and Neon.Segment (a state trigger on IsChecked that
    /// sets a live resource) and says: checked at creation in the real window only. This is the proof for that window: in each
    /// look, the window is made with its pill checked, then switched live through every look and back. A layout pass that
    /// throws would show here (a NullReferenceException of a layout pass cannot be caught: it kills the test host, so a pass
    /// means none happened).</summary>
    [Fact]
    public void ThePill_IsCheckedAtCreation_AndSurvivesALiveSwitchThroughEveryLook() => Sta.Run(() =>
    {
        var problems = new List<string>();
        foreach (var start in UiStyles.All)
        {
            try
            {
                using var h = new ShellHarness(_t.Service, ShellHarness.English(), style: start);
                h.Open("home", pumpMs: 100);
                Check(h, start.Id, "opened", problems);
                foreach (var next in UiStyles.All.Where(s => s != start).Append(start))
                {
                    UiStyles.Set(next);
                    Settle(h.Root);
                    Check(h, start.Id, "switched to " + next.Id, problems);
                }
            }
            finally { UiStyles.Set(UiStyles.Windows11); }
        }
        Assert.True(problems.Count == 0, string.Join(" | ", problems));

        static void Check(ShellHarness h, string from, string when, List<string> problems)
        {
            var pill = Pill(h.Root);
            var at = $"opened in {from}, {when}";
            if (UiStyles.Current == UiStyles.Windows11) { if (pill.Count != 0) problems.Add($"{at}: Windows 11 has a switch, not segments"); return; }
            if (UiStyles.Current == UiStyles.Terminal) { if (pill.Count != 0) problems.Add($"{at}: Terminal has a menu, not segments"); return; }
            if (pill.Count != 2) { problems.Add($"{at}: {pill.Count} segments"); return; }
            if (pill.Count(r => r.IsChecked == true) != 1) problems.Add($"{at}: {pill.Count(r => r.IsChecked == true)} segments checked");
            foreach (var r in pill)
                if (!r.IsVisible || r.ActualWidth < 4 || r.ActualHeight < 4) problems.Add($"{at}: a segment is not drawn ({r.ActualWidth:F0} x {r.ActualHeight:F0})");
            // Drawn: the picked segment looks different from the other one.
            var picked = pill.First(r => r.IsChecked == true);
            var other = pill.First(r => r.IsChecked != true);
            if (picked.ActualWidth > 0 && picked.ActualWidth == other.ActualWidth && picked.ActualHeight == other.ActualHeight
                && Pixels(picked).SequenceEqual(Pixels(other))) problems.Add($"{at}: the picked segment is drawn like the other");
        }
    });

    /// <summary>Carbon's section title is "// " in red and then the title; the "// " is its own TextBlock, so a screen reader
    /// must not see it (DecorativeText), and the title still must be seen.</summary>
    [Fact]
    public void Carbon_TheSlashesBeforeATitle_AreNotReadByAScreenReader() => Sta.Run(() =>
    {
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), style: UiStyles.Carbon);
        try
        {
            h.Open("alerts.sounds", pumpMs: 100);
            var all = SurfaceHarness.Descendants(h.Root).OfType<W.TextBlock>().ToList();
            var slashes = all.Where(t => t.Text == "// ").ToList();
            Assert.NotEmpty(slashes);
            foreach (var slash in slashes)
            {
                Assert.False(UIElementAutomationPeer.CreatePeerForElement(slash)!.IsControlElement());
            }
            var title = all.First(t => t.IsVisible && t.Text == ShellHarness.English()["L.S.Sec.alerts.sounds.main"].ToUpperInvariant());
            Assert.True(UIElementAutomationPeer.CreatePeerForElement(title)!.IsControlElement());
        }
        finally { UiStyles.Set(UiStyles.Windows11); }
    });

    /// <summary>Carbon's pill in a language whose words are long (German "ALLE EINSTELLUNGEN", Russian "ВСЕ НАСТРОЙКИ"): both
    /// tabs stay whole inside the pane's 216 px, each text inside its own tab, none cut off or past the pane.</summary>
    [Theory]
    [InlineData("en")]
    [InlineData("de")]
    [InlineData("ru")]
    [InlineData("ja")]
    public void Carbon_ThePill_KeepsBothTabsWhole(string language) => Sta.Run(() =>
    {
        var strings = language == "en" ? ShellHarness.English() : ShellHarness.Language(language);
        using var h = new ShellHarness(_t.Service, strings, style: UiStyles.Carbon);
        try
        {
            h.Open("home", pumpMs: 100);
            var pill = Pill(h.Root);
            Assert.Equal(2, pill.Count);
            var host = (FrameworkElement)VisualTreeHelper.GetParent(pill[0]);
            _out.WriteLine($"{language}: host {host.ActualWidth:F0} px; tabs " + string.Join(", ", pill.Select(r =>
                $"{r.ActualWidth:F0} x {r.ActualHeight:F0} text {((W.TextBlock)r.Content).ActualWidth:F0} x {((W.TextBlock)r.Content).ActualHeight:F0} '{((W.TextBlock)r.Content).Text}'")));
            Assert.True(host.ActualWidth <= 216.5, $"the pill is {host.ActualWidth:F0} px wide");
            var problems = new List<string>();
            foreach (var r in pill)
            {
                var text = (W.TextBlock)r.Content;
                var inside = text.TransformToAncestor(r).TransformBounds(new Rect(0, 0, text.ActualWidth, text.ActualHeight));
                if (inside.Left < -0.5 || inside.Top < -0.5 || inside.Right > r.ActualWidth + 0.5 || inside.Bottom > r.ActualHeight + 0.5)
                    problems.Add($"'{text.Text}' reaches {inside} outside its tab ({r.ActualWidth:F0} x {r.ActualHeight:F0})");
                var clip = System.Windows.Controls.Primitives.LayoutInformation.GetLayoutClip(text);
                if (clip != null && (clip.Bounds.Width + 0.5 < text.ActualWidth || clip.Bounds.Height + 0.5 < text.ActualHeight))
                    problems.Add($"'{text.Text}' is cut off ({clip.Bounds.Width:F0} of {text.ActualWidth:F0} px shown)");
                var right = r.TransformToAncestor(host).TransformBounds(new Rect(0, 0, r.ActualWidth, r.ActualHeight)).Right;
                if (right > host.ActualWidth + 0.5) problems.Add($"'{text.Text}' tab ends {right - host.ActualWidth:F0} px past the pill");
            }
            Assert.True(problems.Count == 0, string.Join(" | ", problems));
        }
        finally { UiStyles.Set(UiStyles.Windows11); }
    });
}
