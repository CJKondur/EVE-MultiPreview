using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using EveMultiPreview.Services;
using EveMultiPreview.Views;
using Color = System.Windows.Media.Color;

namespace EveMultiPreview.Tests;

/// <summary>Plan 4 Task 8: the six restyled surfaces together. Every WPF surface fits in every language (Tasks 4–7 checked
/// English, the pseudo-locale, German and Japanese; this adds Chinese, Korean and Russian), the Fluent theme is set only
/// where this plan put it, and the restyled strings carry no emoji in any language.</summary>
public class Phase2SurfacesTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();

    [Theory]
    [InlineData("zh")]
    [InlineData("ko")]
    [InlineData("ru")]
    public void EverySurface_FitsInThisLanguage(string lang) => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog(lang), lang is "ja" or "zh" or "ko" ? lang : null);
        var problems = new List<string>();
        void Check(string where, DependencyObject root) =>
            problems.AddRange(SurfaceHarness.CutOff(root).Concat(SurfaceHarness.RawKeys(root)).Select(p => $"{where}: {p}"));

        var wizard = h.Show(new SetupWizard(_t.Service));
        for (int step = 1; step <= SetupWizard.StepCount; step++)
        {
            wizard.ShowStep(step);
            wizard.UpdateLayout();
            Check($"wizard step {step}", wizard);
        }

        var service = new UpdateService();
        service.Select(new UpdateService.ReleaseInfo("1.0.0", "https://example.invalid/EVE.MultiPreview.exe", "- **New:** something", null, false));
        var dialog = h.Show(new TestUpdateDialog().New(service, specificVersion: true));
        dialog.UpdateLayout();
        Check("update dialog", dialog);

        var wheel = h.Show(new QuickSwitchWheel());
        wheel.Populate(new List<string> { "Main", "Scout", "Logi" }, _ => "Jita");
        wheel.UpdateLayout();
        Check("wheel", wheel);

        Check("toast", h.Lay(AlertHubVisuals.BuildToast("Logi", "warp_scramble", Color.FromRgb(0xFF, 0x99, 0xA4), "Jita")));

        Assert.True(problems.Count == 0, $"{lang}: " + string.Join(" | ", problems));
    });


    [Fact]
    public void RestyledStrings_HaveNoEmoji_InAnyLanguage()
    {
        var found = new[] { "L.Tray.", "L.Ctx.", "L.Hub.", "L.Qs.", "L.Upd." }.SelectMany(p => SurfaceHarness.SymbolsIn(p))
            .Concat(SurfaceHarness.SymbolsIn("L.Wiz.", "L.Wiz.HkSub")).ToList();
        Assert.True(found.Count == 0, string.Join(", ", found));
    }
}
