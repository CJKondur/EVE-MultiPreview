using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using EveMultiPreview.SettingsUi;
using Xunit.Abstractions;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P106 (Plan 37, Task 13): times the phases of a change of look in the real settings window with every card
/// shown, warm, between Classic, Windows 11, Daylight and Ink (every ordered pair, <see cref="Rounds"/> times each), and writes the
/// median of each phase and of the whole switch to the test output (run with `--logger "console;verbosity=detailed"`). It pins
/// only that every phase is reported and that the phases add up to the switch, so a slow phase is found by reading the table, not
/// by a threshold that depends on the PC. "Layout" is the layout pass after the switch (the templates WPF rebuilds), which is
/// outside UiStyles.Set.</summary>
public class ShellRenderStyleSwitchTimingTests : IDisposable
{
    private readonly TestSettings _t = new();
    private readonly TempDir _eve = new();
    private readonly ITestOutputHelper _out;

    public ShellRenderStyleSwitchTimingTests(ITestOutputHelper output) => _out = output;

    public void Dispose() { _t.Dispose(); _eve.Dispose(); }

    private const int Rounds = 3;   // enough warm medians to read the table; ten made a desk render run 20 to 25 s longer

    /// <summary>An Euler circuit over the four looks: every ordered pair once, starting and ending on Classic.</summary>
    private static readonly string[] Circuit = { "classic", "windows11", "daylight", "ink", "classic", "daylight", "windows11", "classic", "ink", "windows11", "ink", "daylight", "classic" };

    private static readonly string[] PhaseNames =
        { "Wanted", "Changing", "Palette", "Windows", "SlotFind", "SlotSwap", "TextColour", "TitleBar", "Changed" };

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.OrderBy(v => v).ToList();
        return sorted.Count == 0 ? 0 : sorted.Count % 2 == 1 ? sorted[sorted.Count / 2] : (sorted[sorted.Count / 2 - 1] + sorted[sorted.Count / 2]) / 2;
    }

    [Fact]
    public void ALookSwitch_ReportsEveryPhase_AndThePhasesAddUpToTheSwitch() => Sta.Run(() =>
    {
        ShellHarness.ShowEverything(_t.Service.Settings, _eve.Path, _t.Service.ConfigDirectory);
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), style: UiStyles.Classic);
        var switches = new List<(string Pair, Dictionary<string, double> Phases, double Total, double Layout)>();
        var current = new Dictionary<string, double>();
        UiStyles.Phase = (name, time) => current[name] = current.GetValueOrDefault(name) + time.TotalMilliseconds;
        try
        {
            for (int round = 0; round <= Rounds; round++)   // round 0 warms the looks and the templates; it is not kept
                for (int i = 1; i < Circuit.Length; i++)
                {
                    current.Clear();
                    var started = Stopwatch.GetTimestamp();
                    UiStyles.Set(UiStyles.Find(Circuit[i]));
                    var total = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                    var phases = new Dictionary<string, double>(current);
                    started = Stopwatch.GetTimestamp();
                    h.Root.UpdateLayout();
                    var layout = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                    ShellHarness.Pump(20);   // lets what the switch queued run before the next one is timed
                    if (round > 0) switches.Add(($"{Circuit[i - 1]} -> {Circuit[i]}", phases, total, layout));
                }
        }
        finally { UiStyles.Phase = null; }

        var table = new StringBuilder();
        table.AppendLine($"Look switch, {Rounds} warm rounds of every ordered pair, {UiStyles.AttachedHere} window(s) attached; times in ms (median)");
        var columns = PhaseNames.Append("Total").Append("Layout").ToArray();
        string Row(string label, IReadOnlyList<(string Pair, Dictionary<string, double> Phases, double Total, double Layout)> rows) =>
            label.PadRight(22) + string.Concat(columns.Select(c => " | " + Median(rows.Select(s => c == "Total" ? s.Total : c == "Layout" ? s.Layout : s.Phases.GetValueOrDefault(c))).ToString("F2").PadLeft(Math.Max(c.Length, 6))));
        table.AppendLine("pair".PadRight(22) + string.Concat(columns.Select(c => " | " + c.PadLeft(Math.Max(c.Length, 6)))));
        foreach (var pair in switches.GroupBy(s => s.Pair)) table.AppendLine(Row(pair.Key, pair.ToList()));
        table.AppendLine(Row("all", switches));
        _out.WriteLine(table.ToString());

        Assert.Equal(12 * Rounds, switches.Count);
        foreach (var phase in PhaseNames)
            Assert.True(switches.Any(s => s.Phases.ContainsKey(phase)), $"The phase {phase} was never reported");
        var summed = switches.Sum(s => s.Phases.Values.Sum());
        var whole = switches.Sum(s => s.Total);
        Assert.True(Math.Abs(summed - whole) <= whole * 0.05, $"The phases add up to {summed:F1} ms of {whole:F1} ms");
    });
}
