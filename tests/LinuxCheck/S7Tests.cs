using Avalonia;
using EveMultiPreview.Linux;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.LinuxChecks;

/// <summary>S7: the review fixes of S6 and the stats overlay port.</summary>
public sealed class S7Tests
{
    [Fact]
    public void UntilFocusedEndsEvenWhenReturningFromANonEveWindow()
    {
        var now = DateTime.UtcNow;
        Assert.False(Previews.AlertEnded(null, now, "Miner", null));
        Assert.False(Previews.AlertEnded(null, now, "Miner", "Scout"));
        Assert.True(Previews.AlertEnded(null, now, "Miner", "MINER"));
        Assert.False(Previews.AlertEnded(now.AddSeconds(1), now, "Miner", "Miner"));
        Assert.True(Previews.AlertEnded(now, now, "Miner", "Scout"));
    }

    [Fact]
    public void UnderFireBrushIsMadeOncePerAlpha()
    {
        // The same alpha must give the same brush (ThumbnailWindow.Apply's look == _look early-out), a different alpha another one.
        Assert.Same(Previews.UnderFireBrush(200), Previews.UnderFireBrush(200));
        Assert.NotSame(Previews.UnderFireBrush(200), Previews.UnderFireBrush(201));
        var c = Previews.UnderFireBrush(81).Color;
        Assert.Equal((81, 255, 40, 40), (c.A, c.R, c.G, c.B));
    }

    [Fact]
    public void UnderFirePulse_StepsAsSlowlyAsWindows()
    {
        // Every changed look is a repaint over the clients; a fight put every client under fire and cost them frame rate.
        Assert.Equal(250, Previews.UnderFirePulseMs);   // = Windows ThumbnailWindow.UnderFirePulseMs
    }

    [Fact]
    public void OnlyCharactersWithSelectedNumbersGetAStatsWindow()
    {
        var settings = new AppSettings { StatOverlayEnabled = true, GlobalStatMetrics = StatMetrics.Tiph | StatMetrics.IncludeNpc };
        StatsFields.SetOverride(settings, "Scout", StatMetrics.Tiph, false);
        Assert.Equal(StatMetrics.None, settings.OverlayMetricsFor("Scout"));
        Assert.Equal(StatMetrics.Tiph, settings.OverlayMetricsFor("Miner"));
        Assert.Equal(StatMetrics.None, settings.OverlayMetricsFor(""));

        StatsFields.SetGlobal(settings, StatMetrics.Tiph, false);
        StatsFields.SetOverride(settings, "Scout", StatMetrics.DpsInByType, true);
        Assert.Equal(StatMetrics.DpsInByType, settings.OverlayMetricsFor("Scout"));
        Assert.Equal(StatMetrics.None, settings.OverlayMetricsFor("Miner"));
        settings.StatOverlayEnabled = false;
        Assert.Equal(StatMetrics.None, settings.OverlayMetricsFor("Scout"));
    }

    [Fact]
    public void StatsWindowSnapsTheNearestCornersTogether()
    {
        var target = new[] { new PixelRect(500, 300, 200, 100) };
        // Its top-left corner 5 px from the target's bottom-right corner: moved so they meet.
        Assert.Equal((700, 400), StatsWindow.SnapCorner(703, 404, 280, 120, target, 10));
        // Its bottom-right corner near the target's top-left corner: its width and height are taken off.
        Assert.Equal((500 - 280, 300 - 120), StatsWindow.SnapCorner(500 - 280 + 4, 300 - 120 - 3, 280, 120, target, 10));
        // Out of range, or no targets: no snap.
        Assert.Null(StatsWindow.SnapCorner(720, 420, 280, 120, target, 10));
        Assert.Null(StatsWindow.SnapCorner(700, 400, 280, 120, Array.Empty<PixelRect>(), 10));
        // Two candidates: the nearer wins.
        var two = new[] { new PixelRect(0, 0, 100, 100), new PixelRect(1000, 1000, 50, 50) };
        Assert.Equal((100, 100), StatsWindow.SnapCorner(102, 101, 50, 50, two, 20));
    }

    [Fact]
    public void StatsOverlayCardsAreSupported_WithTheirEditors()
    {
        foreach (var id in new[] { "tools.stats.enabled", "tools.stats.hideOnLostFocus", "tools.stats.metrics", "tools.stats.countNpc",
                     "tools.stats.characterTable", "tools.stats.fontSize", "tools.stats.opacity", "tools.stats.background", "tools.stats.textColor",
                     "tools.stats.bgOpacity", "tools.stats.anchor", "tools.stats.showName",
                     "tools.stats.csv", "tools.stats.logFolder", "tools.stats.noFolder", "tools.stats.keepDays", "tools.stats.keepZero",
                     "character.statsOff", "character.statsNote", "character.statsDamage", "character.statsLogi", "character.statsMining",
                     "character.statsRatting", "character.statsPicker" })
            Assert.Equal(LinuxSupport.Support.Supported, LinuxSupport.Items[id]);
        Assert.Contains("tools.stats.metrics", LinuxEditors.Ids);
        Assert.Contains("tools.stats.characterTable", LinuxEditors.Ids);
        Assert.Contains("character.statsPicker", LinuxEditors.Ids);
    }

    [Fact]
    public void StatsLoggingHelpLeavesTheWindowsSessionReportOut()
    {
        Assert.Equal("L.Linux.Help.StatsLogging", LinuxSupport.Key("L.Help.tools.stats.logging.Body"));
        var english = LocalizationService.EnglishText("L.Linux.Help.StatsLogging");
        Assert.False(string.IsNullOrEmpty(english));
        Assert.DoesNotContain("**", english.Replace("**Save stats to CSV files**", ""));   // no other button named, so no report
    }

    [Fact]
    public void KeepAboveClientsAndBackgroundColourAreSupported()
    {
        Assert.Equal(LinuxSupport.Support.Supported, LinuxSupport.Items["thumbs.visibility.aboveClients"]);
        Assert.Equal(LinuxSupport.Support.Supported, LinuxSupport.Items["thumbs.appearance.background"]);
    }
}
