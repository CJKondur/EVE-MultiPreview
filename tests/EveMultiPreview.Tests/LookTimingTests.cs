using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>Runs only when EMP_TIMING_OUT names a file the timings are appended to (a Release build: -c Release).</summary>
public sealed class TimingFactAttribute : FactAttribute
{
    public TimingFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("EMP_TIMING_OUT")))
            Skip = "set EMP_TIMING_OUT to a file, and build with -c Release, to time the gallery and the look switch";
    }
}

/// <summary>Spec §17 S5 item 2 and §15 (plan S5): the Look page, its gallery and the live switch, timed in a Release build.
/// Each line is "kind look milliseconds". Each fact runs on a fresh STA thread: its looks' dictionaries are not loaded yet.</summary>
public class LookTimingTests : IDisposable
{
    private readonly TestSettings _t = new();
    private readonly TempDir _eve = new();
    public void Dispose() { _t.Dispose(); _eve.Dispose(); }

#if DEBUG
    private const bool IsRelease = false;
#else
    private const bool IsRelease = true;
#endif

    /// <summary>A Debug build's figures would be no player's: the timings are of a Release build only.</summary>
    private static void RequireRelease() => Assert.True(IsRelease, "time a Release build: dotnet test -c Release");

    private static void Record(IEnumerable<string> lines) => File.AppendAllLines(Environment.GetEnvironmentVariable("EMP_TIMING_OUT")!, lines);

    [TimingFact]
    public void TheLookPage_ItsGallery_AndEachMiniature() => Sta.Run(() =>
    {
        RequireRelease();
        ShellHarness.ShowEverything(_t.Service.Settings, _eve.Path, _t.Service.ConfigDirectory);
        var lines = new List<string>();
        using var h = new ShellHarness(_t.Service, ShellHarness.English());
        var watch = Stopwatch.StartNew();
        h.Shell.Navigate(AppPages.LookId);   // not h.Open: it pumps until every card is built, which the next line times
        h.Root.UpdateLayout();
        lines.Add($"look-page all {watch.Elapsed.TotalMilliseconds:F1}");
        var gallery = SurfaceHarness.Descendants(h.Root).OfType<LookGallery>().Single();
        watch.Restart();
        for (int i = 0; i < 400 && !UiStyles.All.All(gallery.IsBuilt); i++) ShellHarness.Pump(10);
        Assert.True(UiStyles.All.All(gallery.IsBuilt), "the gallery did not build every card within 4 s");
        lines.Add($"gallery-all all {watch.Elapsed.TotalMilliseconds:F1}");
        var sample = new LookSample();
        foreach (var style in UiStyles.All)
        {
            watch.Restart();
            var host = new System.Windows.Controls.Border { Child = LookGallery.Miniature(style, sample) };
            host.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
            host.Arrange(new System.Windows.Rect(host.DesiredSize));
            lines.Add($"miniature {style.Id} {watch.Elapsed.TotalMilliseconds:F1}");
        }
        Record(lines);
    });

    [TimingFact]
    public void TheSwitch_ToEachLook_FirstAndWarm() => Sta.Run(() =>
    {
        RequireRelease();
        ShellHarness.ShowEverything(_t.Service.Settings, _eve.Path, _t.Service.ConfigDirectory);
        var lines = new List<string>();
        using var h = new ShellHarness(_t.Service, ShellHarness.English());
        h.Open("alerts.sounds", pumpMs: 200);
        var ring = UiStyles.All.Where(s => s != UiStyles.Windows11).Append(UiStyles.Windows11).ToList();
        try
        {
            foreach (var round in new[] { "switch-first", "switch-warm" })
                foreach (var style in ring)
                {
                    var watch = Stopwatch.StartNew();
                    UiStyles.Set(style);
                    h.Root.UpdateLayout();
                    lines.Add($"{round} {style.Id} {watch.Elapsed.TotalMilliseconds:F1}");
                }
        }
        finally { UiStyles.Set(UiStyles.Windows11); }   // a throw mid-ring leaves no other look behind
        Record(lines);
    });
}
