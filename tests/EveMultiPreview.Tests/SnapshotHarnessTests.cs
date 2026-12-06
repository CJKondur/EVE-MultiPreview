using System.Collections.Generic;
using System.Linq;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>Plan 3d: snapshots show what a player reads, at the page's full height.</summary>
public class SnapshotHarnessTests : IDisposable
{
    private readonly TestSettings _t = new();
    private readonly TempDir _eve = new();
    public void Dispose() { _t.Dispose(); _eve.Dispose(); }

    [Fact]
    public void Str_UsesTheDetachedStrings_OnlyWithoutAnApplication()
    {
        Assert.Null(System.Windows.Application.Current);
        Assert.Equal("fallback", LocalizationService.Str("L.S.Test.Key", "fallback"));
        LocalizationService.DetachedStrings = key => key == "L.S.Test.Key" ? "Resolved" : null;
        try
        {
            Assert.Equal("Resolved", LocalizationService.Str("L.S.Test.Key", "fallback"));
            Assert.Equal("fallback", LocalizationService.Str("L.S.Other", "fallback"));
            Assert.Equal("Resolved", SettingsContext.Str("L.S.Test.Key"));
        }
        finally { LocalizationService.DetachedStrings = null; }
        Assert.Equal("L.S.Test.Key", SettingsContext.Str("L.S.Test.Key"));
    }

    /// <summary>Every page, the character page too, in English with every card shown: nothing reads like a resource key
    /// (info lines and table cells used to), and a long page is taller than the window.</summary>
    [Fact]
    public void RealPages_RenderFullHeight_WithNoRawKeys() => Sta.Run(() =>
    {
        ShellHarness.ShowEverything(_t.Service.Settings, _eve.Path, _t.Service.ConfigDirectory);
        using var h = new ShellHarness(_t.Service, ShellHarness.English());
        var raw = new List<string>();
        double tallest = 0;
        foreach (var id in SettingsRegistry.Pages.Select(p => p.Id).Append(CharacterPage.IdFor("Logi")))
        {
            h.Open(id);
            raw.AddRange(h.RawKeys().Select(r => id + " → " + r));
            tallest = Math.Max(tallest, h.SaveFullPage("page-" + id.Replace('/', '-')));
        }
        Assert.True(raw.Count == 0, "Raw keys on screen: " + string.Join(" | ", raw));
        Assert.True(tallest > 1500, $"Snapshots still stop at the window height ({tallest:F0} px)");
    });
}
