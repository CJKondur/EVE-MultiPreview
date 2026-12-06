using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using EveMultiPreview.SettingsUi;
using W = System.Windows.Controls;

namespace EveMultiPreview.Tests;

/// <summary>Classic's label column (Auto, capped at 420 px) sits beside the control column: at the window's minimum
/// width a long German or Russian label must wrap and leave the control whole, never squeeze it below its MinWidth
/// or push it past the card.</summary>
public class ClassicLabelWidthTests : IDisposable
{
    private readonly TestSettings _t = new();
    private readonly TempDir _eve = new();
    public void Dispose() { _t.Dispose(); _eve.Dispose(); }

    /// <summary>Every label-column row on the open page: (key, label column, control width, control MinWidth, room left for the control, control's right edge past the row).</summary>
    private static IEnumerable<(string Key, double Label, double Control, double Min, double Room, double Past, double Row)> Rows(ShellHarness h)
    {
        foreach (var grid in SurfaceHarness.Descendants(h.Shell.SectionList).OfType<W.Grid>().Where(g => g.IsVisible && g.ColumnDefinitions.Count == 2))
        {
            var presenter = grid.Children.OfType<W.ContentPresenter>().FirstOrDefault(p => W.Grid.GetColumn(p) == 1);
            var label = grid.Children.OfType<W.TextBlock>().FirstOrDefault(t => W.Grid.GetColumn(t) == 0);
            if (presenter == null || label == null || VisualTreeHelper.GetChildrenCount(presenter) == 0) continue;
            if (VisualTreeHelper.GetChild(presenter, 0) is not FrameworkElement control || !control.IsVisible) continue;
            var left = control.TransformToAncestor(grid).Transform(new System.Windows.Point(0, 0)).X;
            // The control is whole when it got its desired width, and no part of it (the folder box has a MinWidth of its own) is under its MinWidth.
            var min = Math.Max(control.DesiredSize.Width, SurfaceHarness.Descendants(control).OfType<FrameworkElement>().Select(e => e.MinWidth).Append(control.MinWidth).Max());
            yield return (Loc.GetKey(label) ?? "", grid.ColumnDefinitions[0].ActualWidth, control.ActualWidth, min,
                grid.ActualWidth - grid.ColumnDefinitions[0].ActualWidth, left + control.ActualWidth - grid.ActualWidth, grid.ActualWidth);
        }
    }

    [Theory]
    [InlineData("de")]
    [InlineData("ru")]
    public void AControl_KeepsItsMinWidth_AtTheWindowsMinimum_WhateverTheLabel(string lang) => Sta.Run(() =>
    {
        ShellHarness.ShowEverything(_t.Service.Settings, _eve.Path, _t.Service.ConfigDirectory);
        using var h = new ShellHarness(_t.Service, ShellHarness.Language(lang), style: UiStyles.Classic);
        h.Shell.Width = h.Shell.MinWidth;
        var report = new List<string>();
        var bad = new List<string>();
        foreach (var id in SettingsRegistry.Pages.Select(p => p.Id).Append(CharacterPage.IdFor("Logi")))
        {
            h.Open(id, pumpMs: 200);
            foreach (var r in Rows(h))
            {
                var line = $"{lang} {id} {r.Key}: window {h.Shell.ActualWidth:F0}, label col {r.Label:F0}, control {r.Control:F0} (needs {r.Min:F0}), row {r.Row:F0}, room {r.Room:F0}, past row {r.Past:F0}";
                report.Add(line);
                if (r.Control + 0.5 < r.Min || r.Past > 0.5 || r.Room + 0.5 < r.Min) bad.Add(line);
            }
        }
        System.IO.File.WriteAllLines(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "claude", "s2fc_" + lang + ".txt"), report);
        Assert.True(report.Count > 0, "the probe found no label-column rows");
        Assert.True(bad.Count == 0, string.Join(" | ", bad));
    });
}
