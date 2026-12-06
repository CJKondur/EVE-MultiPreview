using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using EveMultiPreview.Interop;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;
using Xunit.Abstractions;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using Size = System.Windows.Size;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #38 (Plan 37, Task 14): the name bar drawn off-screen with 3, 12 and 30 names in Classic, Windows 11, Daylight
/// and Neon: no text is cut off, the rows wrap inside 90 % of the work area's width, every button is reached by Tab, the window
/// has the styles that keep it off the game's focus, a name reads on its button at 4.5 to 1, and the three alert severities have
/// three different borders. Snapshots land in the test bin's snapshots folder as namebar-*.png. Render class: it needs a real
/// screen (skipped over RDP).</summary>
public class ShellRenderNameBarTests
{
    private readonly ITestOutputHelper _out;

    public ShellRenderNameBarTests(ITestOutputHelper output) => _out = output;

    private static readonly string[] Looks = { "classic", "windows11", "daylight", "neon" };
    public static readonly int[] Counts = { 3, 12, 30 };
    private static readonly Rect Work = new(0, 0, 1400, 900);

    public static IEnumerable<object[]> Cases() => Looks.SelectMany(look => Counts.Select(count => new object[] { look, count }));

    /// <summary>Names of different lengths (the game's longest is 37 characters), the first three carrying the three severities,
    /// the fourth the client in front, every other one a group colour.</summary>
    private static List<NameBarEntry> Entries(int count)
    {
        var names = new[] { "Fixture Alpha", "Fixture Bravo Two", "Fixture Charlie Three Is Long", "Fixture Delta Jones", "Fixture E", "Fixture Echo Foxtrot Golf Hotel" };
        var list = new List<NameBarEntry>();
        for (int i = 0; i < count; i++)
        {
            var name = $"{names[i % names.Length]} {i + 1}";
            string? severity = i switch { 0 => "critical", 1 => "warning", 2 => "info", _ => null };
            list.Add(new NameBarEntry(name, i % 2 == 0 ? "#4fc3f7" : null, severity, i == 3));
        }
        return list;
    }

    private static Color Of(Brush? brush) => brush switch
    {
        SolidColorBrush solid => solid.Color,
        GradientBrush gradient when gradient.GradientStops.Count > 0 => gradient.GradientStops[0].Color,
        _ => Colors.Transparent,
    };

    private static double Luminance(Color c)
    {
        static double Lin(byte v) { double x = v / 255.0; return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
        return 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);
    }

    private static double Ratio(Color a, Color b)
    {
        double hi = Math.Max(Luminance(a), Luminance(b)), lo = Math.Min(Luminance(a), Luminance(b));
        return (hi + 0.05) / (lo + 0.05);
    }

    /// <summary>The least distance (RGB, 0 to 441) between the front client's border and an alert's for the eye to tell them apart.</summary>
    private const double MinBorderDistance = 60;

    /// <summary>The least distance between the front client's fill and a quiet button's.</summary>
    private const double MinFillDistance = 12;

    private static double Distance(Color a, Color b) =>
        Math.Sqrt(Math.Pow(a.R - b.R, 2) + Math.Pow(a.G - b.G, 2) + Math.Pow(a.B - b.B, 2));

    [Theory]
    [MemberData(nameof(Cases))]
    public void TheBar_ReadsWell_WrapsInsideNinetyPercent_AndIsReachedByTab(string look, int count) => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"), null, UiStyles.Find(look));
        var entries = Entries(count);
        var bar = h.Show(new NameBarWindow(() => entries, _ => { }, _ => IntPtr.Zero, new FakePreview(), Work));
        var root = (FrameworkElement)bar.Content;
        root.UpdateLayout();
        var problems = new List<string>();

        // Nothing is cut off, and every name is on a button.
        problems.AddRange(SurfaceHarness.CutOff(bar).Select(t => $"'{t}' is cut off"));
        Assert.Equal(count, bar.Buttons.Count);
        foreach (var entry in entries)
            Assert.Contains(SurfaceHarness.Texts(bar), t => t.Text == entry.Name);

        // The rows wrap inside 90 % of the work area's width, and a short list stays one row.
        double limit = Work.Width * NameBarWindow.WidthShare;
        Assert.True(bar.ActualWidth <= limit + 0.5, $"{look}/{count}: the bar is {bar.ActualWidth} wide, the limit {limit}");
        var tops = new SortedSet<int>();
        foreach (var button in bar.Buttons)
        {
            var box = button.TransformToAncestor(root).TransformBounds(new Rect(button.RenderSize));
            tops.Add((int)Math.Round(box.Top));
            if (box.Right > limit + 0.5) problems.Add($"{System.Windows.Automation.AutomationProperties.GetName(button)}: right edge {box.Right} is past {limit}");
            if (box.Left < -0.5 || box.Bottom > root.ActualHeight + 0.5) problems.Add("a button lies outside the bar");
        }
        if (count == 3) Assert.Single(tops);
        else Assert.True(tops.Count >= 2, $"{look}/{count}: {count} names did not wrap (rows: {tops.Count})");
        if (count == 30) Assert.True(tops.Count >= 3, $"{look}/30: rows {tops.Count}");

        // Tab reaches every button, in the order they are drawn.
        Assert.All(bar.Buttons, b => Assert.True(b.Focusable && b.IsTabStop && b.IsEnabled && b.IsVisible));
        Assert.Equal(Enumerable.Range(0, count), bar.Buttons.Select(b => b.TabIndex));
        Assert.Equal(count, bar.Buttons.Select(b => System.Windows.Automation.AutomationProperties.GetName(b)).Distinct().Count());

        // A name reads on its button.
        foreach (var button in bar.Buttons)
        {
            var label = SurfaceHarness.Texts(button).FirstOrDefault();
            if (label == null) { problems.Add("a button without a label"); continue; }
            double ratio = Ratio(Of(label.Foreground), Of(button.Background));
            if (ratio < 4.5) problems.Add($"{label.Text}: {ratio:F2} to 1 on its button");
        }

        // The window keeps the game's focus where it is.
        Assert.False(bar.Topmost);
        int ex = User32.GetWindowLong(new WindowInteropHelper(bar).Handle, User32.GWL_EXSTYLE);
        Assert.Equal(User32.WS_EX_NOACTIVATE | User32.WS_EX_TOOLWINDOW | User32.WS_EX_TOPMOST,   // the topmost bit is SetWindowPos's (Loaded raised the bar)
            ex & (User32.WS_EX_NOACTIVATE | User32.WS_EX_TOOLWINDOW | User32.WS_EX_TOPMOST));

        // Three severities, three borders, and none is the border of a button without an alert.
        var borders = Enumerable.Range(0, 3).Select(i => Of(bar.Buttons[i].BorderBrush)).ToList();
        if (borders.Distinct().Count() != 3) problems.Add($"{look}: the critical, warning and info borders are not three colours: {string.Join(", ", borders)}");
        if (count > 4)                                                                           // a quiet button to compare with
        {
            var plain = Of(bar.Buttons[4].BorderBrush);
            if (borders.Contains(plain)) problems.Add($"{look}: an alert's border is the colour of a quiet button's ({plain})");
            Assert.True(bar.Buttons[0].BorderThickness.Left > bar.Buttons[4].BorderThickness.Left, "an alert's border is thicker");
        }
        if (count > 3)                                                                           // the client in front is not an alert: its border is none of the three
        {
            var active = Of(bar.Buttons[3].BorderBrush);
            for (int i = 0; i < 3; i++)
            {
                double apart = Distance(active, borders[i]);
                _out.WriteLine($"{look}: the front client's border {active} is {apart:F0} from severity {i}'s {borders[i]}");
                if (apart < MinBorderDistance) problems.Add($"{look}: the front client's border ({active}) is hard to tell from severity {i}'s ({borders[i]}), {apart:F0} apart");
            }
            // It is told by its fill: that differs from a quiet button's (and its name is bold).
            if (count > 4)
            {
                double fill = Distance(Of(bar.Buttons[3].Background), Of(bar.Buttons[4].Background));
                _out.WriteLine($"{look}: the front client's fill is {fill:F0} from a quiet button's");
                if (fill < MinFillDistance) problems.Add($"{look}: the front client's fill is hard to tell from a quiet button's, {fill:F0} apart");
            }
        }

        // Something was drawn (the RDP black-frame guard) and a snapshot is kept for the eye.
        var frame = Snapshot.Render(root);
        var pixels = new byte[frame.PixelWidth * frame.PixelHeight * 4];
        frame.CopyPixels(pixels, frame.PixelWidth * 4, 0);
        var seen = new HashSet<int>();
        for (int i = 0; i < pixels.Length && seen.Count < 3; i += 4) seen.Add(BitConverter.ToInt32(pixels, i));
        if (seen.Count < 3) problems.Add($"{look}/{count}: the frame is uniform (a black frame?)");
        _out.WriteLine($"{look}/{count}: {Snapshot.Save(root, $"namebar-{look}-{count}")} ({tops.Count} rows, {bar.ActualWidth:F0} x {bar.ActualHeight:F0})");

        Assert.True(problems.Count == 0, string.Join(" | ", problems));
    });

    [Fact]
    public void TheGroupStripe_IsThePlayersOwnColour_AndTheClientInFrontIsFilled() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"), null, UiStyles.Find("daylight"));
        var entries = new List<NameBarEntry>
        {
            new("Fixture Alpha", "#ff0000", null, false), new("Fixture Bravo", null, null, true), new("Fixture Charlie", null, null, false),
        };
        var bar = h.Show(new NameBarWindow(() => entries, _ => { }, _ => IntPtr.Zero, new FakePreview(), Work));
        ((FrameworkElement)bar.Content).UpdateLayout();
        var stripe = SurfaceHarness.Descendants(bar.ButtonOf("Fixture Alpha")!).OfType<Border>().First(b => b.Width == 4);
        Assert.Equal(Color.FromRgb(0xff, 0, 0), Of(stripe.Background));
        Assert.DoesNotContain(SurfaceHarness.Descendants(bar.ButtonOf("Fixture Bravo")!).OfType<Border>(), b => b.Width == 4);   // no group, no stripe
        Assert.NotEqual(Of(bar.ButtonOf("Fixture Bravo")!.Background), Of(bar.ButtonOf("Fixture Charlie")!.Background));          // the one in front is filled
    });
}
