using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using EveMultiPreview.SettingsUi;
using Xunit.Abstractions;
using Color = System.Windows.Media.Color;
using W = System.Windows.Controls;

namespace EveMultiPreview.Tests;

/// <summary>Runs only when EMP_SLOW is 1: a test of minutes or of the process's memory, not of the suite.</summary>
public sealed class SlowFactAttribute : FactAttribute
{
    public SlowFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("EMP_SLOW") != "1") Skip = "set EMP_SLOW=1 to run the slow tests";
    }
}

/// <summary>UI styles spec §16, the rows a look gets (plan S2 Task 13, for Classic and Windows 11; S3 and S4 add theirs):
/// four pages drawn in each look's own colours, a live switch through every look equal to a fresh open, and the memory
/// of 200 switches.</summary>
public class LookRowsTests : IDisposable
{
    private readonly TestSettings _t = new();
    private readonly TempDir _eve = new();
    private readonly ITestOutputHelper _out;
    public LookRowsTests(ITestOutputHelper output) => _out = output;
    public void Dispose() { _t.Dispose(); _eve.Dispose(); }

    private static readonly string[] Pages = { "home", "alerts.sounds", "alerts.events", "clients.characters" };

    /// <summary>What a look draws a card, a button and a box with: the token whose colour covers most of it. Null: Fluent
    /// draws it from its own colours (S1's parity pass pins Windows 11's to today's pixels). A look of S3 or S4 adds its row.</summary>
    private static readonly Dictionary<string, (string Card, string? Button, string? Input)> Parts = new()
    {
        ["classic"] = ("Fx.Bg", "Fx.Button", "Fx.Control"),   // a section is a group box on the page: a card has no colour of its own
        ["windows11"] = ("Fx.CardColor", null, null),
        ["daylight"] = ("Fx.CardColor", "Fx.Button", "Fx.Control"),   // a row stands in its section's white card
        ["dusk"] = ("Fx.CardColor", "Fx.Button", "Fx.Control"),       // and in its rounded card
        ["compact"] = ("Fx.Bg", "Fx.Button", "Fx.Control"),           // rows straight on the page
        ["neon"] = ("Fx.Bg", null, "Fx.Control"),                    // its key caps are the only buttons in view on Home and Sounds
        ["carbon"] = ("Fx.Bg", "Fx.Button", "Fx.Control"),
        ["capsule"] = ("Fx.CardColor", "Fx.Button", "Fx.Control"),   // a row stands in its section's panel
        ["contrast"] = ("Fx.CardColor", "Fx.Button", "Fx.Control"),  // in its section's outlined box; every surface is black
        ["blueprint"] = ("Fx.Bg", "Fx.Button", "Fx.Control"),        // the drawing's blue everywhere: outlines only
        ["ink"] = ("Fx.Bg", "Fx.Button", "Fx.Control"),              // white everywhere: rules and underlines only
        ["terminal"] = ("Fx.Bg", "Fx.Button", null),                 // its boxes are text: a dropdown on the page, a number on the field colour
    };

    public static IEnumerable<object[]> Looks => UiStyles.All.Select(s => new object[] { s.Id });

    private static int Rgb(Color c) => (c.R << 16) | (c.G << 8) | c.B;

    /// <summary>Whether <paramref name="c"/> lies on the line between two of the colours (to within 2 a channel): a blend
    /// the look's own anti-aliasing can draw.</summary>
    private static bool BetweenTwoOf(IReadOnlySet<int> colours, int c)
    {
        static (int R, int G, int B) Of(int v) => ((v >> 16) & 0xFF, (v >> 8) & 0xFF, v & 0xFF);
        var x = Of(c);
        foreach (var a in colours.Select(Of))
            foreach (var b in colours.Select(Of))
            {
                int dr = b.R - a.R, dg = b.G - a.G, db = b.B - a.B;
                int span = Math.Max(Math.Abs(dr), Math.Max(Math.Abs(dg), Math.Abs(db)));
                if (span == 0) continue;
                double t = Math.Abs(dr) == span ? (x.R - a.R) / (double)dr : Math.Abs(dg) == span ? (x.G - a.G) / (double)dg : (x.B - a.B) / (double)db;
                if (t < 0 || t > 1) continue;
                if (Math.Abs(a.R + t * dr - x.R) <= 2 && Math.Abs(a.G + t * dg - x.G) <= 2 && Math.Abs(a.B + t * db - x.B) <= 2) return true;
            }
        return false;
    }

    /// <summary>A picture of the window, and what covers most of a part of it.</summary>
    private sealed class Shot
    {
        private readonly byte[] _px;
        private readonly int _stride;
        public Shot(FrameworkElement root)
        {
            Root = root;
            var bitmap = Snapshot.Render(root);
            (Width, Height, _stride) = (bitmap.PixelWidth, bitmap.PixelHeight, bitmap.PixelWidth * 4);
            _px = new byte[_stride * Height];
            bitmap.CopyPixels(_px, _stride, 0);
        }

        public FrameworkElement Root { get; }
        public int Width { get; }
        public int Height { get; }
        private int At(int x, int y) { int i = y * _stride + 4 * x; return (_px[i + 2] << 16) | (_px[i + 1] << 8) | _px[i]; }

        /// <summary>Wholly in the picture (a part scrolled out of view is no sample).</summary>
        public bool Shows(FrameworkElement e)
        {
            var r = e.TransformToAncestor(Root).TransformBounds(new Rect(e.RenderSize));
            return e.IsVisible && r.Width >= 4 && r.Height >= 4 && r.Left >= 0 && r.Top >= 0 && r.Right <= Width && r.Bottom <= Height;
        }

        public Int32Rect Of(FrameworkElement e)
        {
            var r = e.TransformToAncestor(Root).TransformBounds(new Rect(e.RenderSize));
            return new Int32Rect((int)Math.Ceiling(r.X), (int)Math.Ceiling(r.Y), (int)r.Width - 1, (int)r.Height - 1);
        }

        /// <summary>The colour that covers most of the rectangle.</summary>
        public int Most(Int32Rect r)
        {
            var counts = new Dictionary<int, int>();
            for (int y = r.Y; y < r.Y + r.Height; y++)
                for (int x = r.X; x < r.X + r.Width; x++) counts[At(x, y)] = counts.GetValueOrDefault(At(x, y)) + 1;
            return counts.MaxBy(kv => kv.Value).Key;
        }

        public int Count(IReadOnlySet<int> colours)
        {
            int n = 0;
            for (int y = 0; y < Height; y++) for (int x = 0; x < Width; x++) if (colours.Contains(At(x, y))) n++;
            return n;
        }
    }

    /// <summary>Spec §16, "Snapshots": Sounds, Home, Events and Characters in the look, saved for people to look at
    /// (snapshots/look-&lt;id&gt;-&lt;page&gt;.png); the page, the pane, a card, a button, a box and the open entry are
    /// drawn in the look's own tokens, and fewer than 0.1 % of the pixels are another look's surface colour. No stored
    /// picture is compared.</summary>
    [Theory]
    [MemberData(nameof(Looks))]
    public void FourPages_AreDrawnInTheLooksOwnColours(string id) => Sta.Run(() =>
    {
        var style = UiStyles.Find(id);
        Assert.True(Parts.TryGetValue(id, out var parts), $"`{id}` has no row in Parts: say what its cards, buttons and boxes are drawn with");
        ShellHarness.ShowEverything(_t.Service.Settings, _eve.Path, _t.Service.ConfigDirectory);
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), style: style == UiStyles.Current ? null : style);
        int Token(string name) => Rgb((Color)style.Dictionary[name]);
        var own = StyleContract.Colours.Select(Token).ToHashSet();
        var foreign = UiStyles.All.Where(s => s != style)
            .SelectMany(s => new[] { "Fx.Bg", "Fx.Nav", "Fx.CardColor" }.Select(c => Rgb((Color)s.Dictionary[c])))
            .Where(c => !own.Contains(c) && !BetweenTwoOf(own, c)).ToHashSet();
        var problems = new List<string>();
        foreach (var page in Pages)
        {
            h.Open(page, pumpMs: 300);
            Snapshot.Save(h.Root, $"look-{id}-{page}");
            var shot = new Shot(h.Root);
            void Expect(string part, Int32Rect? where, string? token)
            {
                if (token == null) return;
                if (where is not { } r) { problems.Add($"{page}: no {part} in view"); return; }
                var most = shot.Most(r);
                if (most != Token(token)) problems.Add($"{page}: the {part} is #{most:X6}, not {token} (#{Token(token):X6})");
            }
            var all = SurfaceHarness.Descendants(h.Root).OfType<FrameworkElement>().Where(shot.Shows).ToList();
            var onThePage = SurfaceHarness.Descendants(h.Shell.SectionList).ToHashSet();
            Int32Rect? First(Func<FrameworkElement, bool> which) => all.FirstOrDefault(which) is { } e ? shot.Of(e) : null;
            // The page: the page's header stands on the page's colour in every look. (Most of the whole window is not the
            // page's colour in a light look: Daylight's pane and cards are white.)
            Expect("page", First(e => e is W.ContentControl { ContentTemplate: var t } && t != null && t == h.Shell.TryFindResource("Fx.Shell.Header")), "Fx.Bg");
            Expect("pane", new Int32Rect(2, shot.Height * 2 / 5, 6, shot.Height / 5), "Fx.Nav");       // the pane's left edge
            Expect("card", First(e => e is W.ContentPresenter { DataContext: SettingVM }), parts.Card);
            var keyed = new[] { "Fx.KeyCap", "Fx.Swatch", "Fx.IconButton" }.Select(k => h.Shell.TryFindResource(k)).ToList();
            Expect("button", First(e => e is W.Button { Style: var s } && !keyed.Contains(s) && onThePage.Contains(e)), parts.Button);
            if (page != "home")   // Home is no entry of the list
                Expect("open entry", First(e => e is W.ContentPresenter { DataContext: NavPageVM { IsSelected: true } }), "Fx.NavSelected");
            int others = shot.Count(foreign);
            // The box last: a page whose first screen has none (Home, in a look with roomy cards) is scrolled to its first one,
            // which moves the window under the checks above. What a box is drawn with is the question, not where it stands.
            bool IsBox(FrameworkElement e) => e is W.TextBox or W.ComboBox && onThePage.Contains(e);
            var box = First(IsBox);
            if (box == null && SurfaceHarness.Descendants(h.Shell.SectionList).OfType<FrameworkElement>().FirstOrDefault(IsBox) is { } below)
            {
                below.BringIntoView();
                ShellHarness.Pump(300);
                shot = new Shot(h.Root);
                box = shot.Shows(below) ? shot.Of(below) : null;
            }
            Expect("box", box, parts.Input);
            if (others * 1000 >= shot.Width * shot.Height)
                problems.Add($"{page}: {others} pixels ({100.0 * others / (shot.Width * shot.Height):F2} %) are another look's surface colour");
        }
        Assert.True(problems.Count == 0, string.Join(" | ", problems));
    });

    /// <summary>A picture of the window as bytes (Pbgra32), with its size for saving.</summary>
    private sealed record Frame(byte[] Px, int Width, int Height)
    {
        public static Frame Of(FrameworkElement root)
        {
            var bitmap = Snapshot.Render(root);
            var bytes = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
            bitmap.CopyPixels(bytes, bitmap.PixelWidth * 4, 0);
            return new Frame(bytes, bitmap.PixelWidth, bitmap.PixelHeight);
        }

        public string Save(string folder, string name)
        {
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, name + ".png");
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(
                System.Windows.Media.Imaging.BitmapSource.Create(Width, Height, 96, 96, PixelFormats.Pbgra32, null, Px, Width * 4)));
            using var file = File.Create(path);
            encoder.Save(file);
            return path;
        }
    }

    private static int Differing(Frame a, Frame b) =>
        a.Px.Length != b.Px.Length ? int.MaxValue : Enumerable.Range(0, a.Px.Length / 4).Count(i => a.Px[4 * i] != b.Px[4 * i] || a.Px[4 * i + 1] != b.Px[4 * i + 1] || a.Px[4 * i + 2] != b.Px[4 * i + 2]);

    /// <summary>The window once it has stopped changing: pictures are taken 50 ms apart until two in a row are the same
    /// (a transition that has not ended on a slowed machine), at most 20 times. The last picture is returned either way:
    /// a window that never settles fails the comparison, with both pictures saved.</summary>
    private static Frame Settled(FrameworkElement root)
    {
        var last = Frame.Of(root);
        for (int i = 0; i < 20; i++)
        {
            ShellHarness.Pump(50);
            root.UpdateLayout();
            var next = Frame.Of(root);
            if (Differing(last, next) == 0) return next;
            last = next;
        }
        return last;
    }

    /// <summary>Spec §16, "Live switch equals fresh open": in one window, each of the four pages is switched through a
    /// ring of every look, back to the one it opened in; each result is the page opened in that look, to the pixel.
    /// Both pictures are taken once the window has settled (fix round G); when they differ, both are saved under
    /// %TEMP%\emp-live-switch\<timestamp> (kept: only a pass deletes folders, all but the last three) and the message names the folder.</summary>
    [Fact]
    public void ALiveSwitch_ThroughEveryLook_EqualsAFreshOpen() => Sta.Run(() =>
    {
        ShellHarness.ShowEverything(_t.Service.Settings, _eve.Path, _t.Service.ConfigDirectory);
        var fresh = new Dictionary<(string, string), Frame>();
        var savedRoot = Path.Combine(Path.GetTempPath(), "emp-live-switch");
        var saved = Path.Combine(savedRoot, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));   // one folder per run: a failure's pictures are kept
        foreach (var style in UiStyles.All)
            using (var h = new ShellHarness(_t.Service, ShellHarness.English(), style: style == UiStyles.Current ? null : style))
                foreach (var page in Pages)
                {
                    h.Open(page, pumpMs: 400);
                    fresh[(style.Id, page)] = Settled(h.Root);
                }
        var start = UiStyles.Current;
        var ring = UiStyles.All.SkipWhile(s => s != start).Skip(1).Concat(UiStyles.All.TakeWhile(s => s != start)).Append(start).ToList();
        var problems = new List<string>();
        using (var h = new ShellHarness(_t.Service, ShellHarness.English()))
        {
            try
            {
                foreach (var page in Pages)
                {
                    h.Open(page, pumpMs: 400);
                    foreach (var style in ring)
                    {
                        UiStyles.Set(style);
                        h.Root.UpdateLayout();
                        ShellHarness.Pump(400);
                        var frame = Settled(h.Root);
                        int live = Differing(fresh[(style.Id, page)], frame);
                        if (live == 0) continue;
                        frame.Save(saved, $"live-{page}-{style.Id}");
                        fresh[(style.Id, page)].Save(saved, $"fresh-{page}-{style.Id}");
                        problems.Add($"{page}: switched live to {style.Id}, {live} pixels differ from the page opened in it");
                    }
                }
            }
            finally { UiStyles.Set(start); }
        }
        Assert.True(problems.Count == 0, $"{string.Join(" | ", problems)} (both pictures of each are in {saved})");
        // Passed: drop the folders of earlier failures but the last three (a failure's pictures are what a person opens).
        try
        {
            foreach (var old in Directory.EnumerateDirectories(savedRoot).OrderByDescending(d => d, StringComparer.Ordinal).Skip(3))
                Directory.Delete(old, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    });

    /// <summary>Spec §16, "Memory bound", slow: 200 switches through every look grow the process's live managed memory by less
    /// than 5 MB (a look that leaked its dictionaries, or a window's old templates, would grow by more each time). Judged on
    /// managed bytes after compacting collections, not on the process's private bytes: measured 2026-10-24, the real growth of
    /// 200 switches is about 0.8 MB, while the private bytes swing by 5 to 25 MB either way between two readings (the GC
    /// committing and releasing its own memory), so a 30 MB line on them failed at 32.1 MB without anything having leaked.
    /// The private bytes are still written to the test's output, and only a gross growth (100 MB) fails on them.</summary>
    [SlowFact]
    public void TwoHundredSwitches_GrowManagedMemoryByLessThan5MB() => Sta.Run(() =>
    {
        ShellHarness.ShowEverything(_t.Service.Settings, _eve.Path, _t.Service.ConfigDirectory);
        var start = UiStyles.Current;
        using var h = new ShellHarness(_t.Service, ShellHarness.English());
        h.Open("alerts.sounds", pumpMs: 400);
        static (double Managed, double Private) Memory()
        {
            System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
            for (int k = 0; k < 3; k++) { GC.Collect(2, GCCollectionMode.Forced, true, true); GC.WaitForPendingFinalizers(); }
            using var self = Process.GetCurrentProcess();
            return (GC.GetTotalMemory(true) / 1048576.0, self.PrivateMemorySize64 / 1048576.0);
        }
        void Switch(int times)
        {
            for (int i = 0; i < times; i++)
            {
                UiStyles.Set(UiStyles.All[i % UiStyles.All.Count]);
                h.Root.UpdateLayout();
                if (i % 20 == 19) ShellHarness.Pump(20);
            }
            UiStyles.Set(start);
            h.Root.UpdateLayout();
            ShellHarness.Pump(200);
        }
        try
        {
            // The count starts after 200 switches: the first 200 grow the process's heaps while they settle.
            Switch(200);
            var before = Memory();
            Switch(200);
            var after = Memory();
            double managed = after.Managed - before.Managed, priv = after.Private - before.Private;
            _out.WriteLine($"200 switches grew the managed memory by {managed:F1} MB (the private bytes by {priv:F1} MB, which swing between readings)");
            Assert.True(managed < 5, $"200 switches grew the managed memory by {managed:F1} MB");
            Assert.True(priv < 100, $"200 switches grew the private bytes by {priv:F1} MB");
        }
        finally { UiStyles.Set(start); }
    });
}
