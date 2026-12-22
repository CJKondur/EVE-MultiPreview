using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

public class StatsPageTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();
    private AppSettings S => _t.Service.Settings;

    private static SettingDescriptor Find(string id) => SettingsRegistry.Settings.Single(s => s.Id == id);
    private static EditorItem Editor(string id) => SettingsRegistry.Items.OfType<EditorItem>().Single(e => e.Id == id);

    [Fact]
    public void Tools_OpensOnTheStatsOverlay() =>
        Assert.Equal(ToolsPages.StatsId, SettingsRegistry.Pages.First(p => p.Group == NavGroup.Tools).Id);

    [Fact]
    public void TwentyNumbers_WithTheBreakdown_AndWithoutIncludeNpc()
    {
        Assert.Equal(21, StatsFields.Metrics.Count);   // the 20 old boxes + the all-accounts ISK number (#134)
        Assert.Contains(StatsFields.Metrics, m => m.Bit == StatMetrics.DpsInByType);
        Assert.DoesNotContain(StatsFields.Metrics, m => m.Bit == StatMetrics.IncludeNpc);   // nothing reads it (IDEAS P32)
        Assert.Equal(StatMetrics.AllMetrics, StatsFields.Listed);
        var en = TestStrings.English();
        Assert.All(StatsFields.Metrics, m => Assert.True(en.ContainsKey(m.LabelKey), m.LabelKey));
        Assert.Equal(20, StatsFields.GlobalControls.Count);
        Assert.Equal(StatsFields.GlobalControls.OrderBy(c => c), Editor("tools.stats.metrics").Replaces.OrderBy(c => c));
    }

    /// <summary>Review Focus 4: the old grid rebuilt every bit from its 20 boxes.</summary>
    [Fact]
    public void GlobalSwitch_WritesOnlyItsOwnBit() => Sta.Run(() =>
    {
        S.GlobalStatMetrics = StatMetrics.DpsInByType | StatMetrics.IncludeNpc | StatMetrics.Tdi;
        var editor = new StatMetricsEditor(_t.Ctx);
        Assert.False(_t.Timer.Armed);
        editor.Set(StatMetrics.DpsOut, true);
        editor.Set(StatMetrics.Tdi, false);
        Assert.Equal(StatMetrics.DpsInByType | StatMetrics.IncludeNpc | StatMetrics.DpsOut, S.GlobalStatMetrics);
        _t.Timer.Elapse();
        Assert.Equal(new[] { "save", "thumbnails", "applied" }, _t.Calls);
    });

    /// <summary>Review Focus 3.</summary>
    [Theory]
    [InlineData("#1a1a2e", true)]
    [InlineData("0x112233", true)]
    [InlineData("Red", true)]
    [InlineData("rgb(1,2,3)", true)]
    [InlineData("nope", false)]
    [InlineData("", false)]
    public void StatsColours_AcceptWhatTheOverlayPaints(string text, bool ok) =>
        Assert.Equal(ok, Find("tools.stats.background").Validate!(text) == null);

    [Fact]
    public void StatsColour_IsStoredTrimmed_AndReapplied()
    {
        var d = Find("tools.stats.textColor");
        var s = new AppSettings();
        d.Set(s, "  #56B4E9 ");
        Assert.Equal("#56B4E9", s.StatOverlayTextColor);
        Assert.Equal(ApplyScope.Thumbnails, d.Apply);
    }

    [Fact]
    public void Look_SlidersShowTheStoredValueWithoutWritingIt()
    {
        var d = Find("tools.stats.opacity");
        Assert.Equal(78, d.Get(new AppSettings { StatOverlayOpacity = 200 }));
        Assert.Equal(StatsFields.OpacityMin, d.Get(new AppSettings { StatOverlayOpacity = 3 }));   // under the old slider's 10: shown at the floor
        var s = new AppSettings();
        d.Set(s, 50.0);
        Assert.Equal(128, s.StatOverlayOpacity);
        Assert.Equal(16, Find("tools.stats.fontSize").Get(new AppSettings { StatOverlayFontSize = 40 }));
        Assert.Equal(ApplyScope.Thumbnails, Find("tools.stats.fontSize").Apply);
    }

    /// <summary>A stored 0 or less now keeps every file (IDEAS P31), so its note is information, not a warning.</summary>
    [Fact]
    public void KeepTime_RefusesZeroAndNegative_AndExplainsAStoredOne()
    {
        var d = Find("tools.stats.keepDays");
        Assert.Equal(Setting.ErrRange, d.Validate!(0.0));
        Assert.Equal(Setting.ErrRange, d.Validate!(-5.0));
        Assert.Null(d.Validate!(1.0));
        var note = SettingsRegistry.Items.OfType<InfoItem>().Single(i => i.Id == "tools.stats.keepZero");
        Assert.Equal(InfoSeverity.Info, note.Severity);
        Assert.True(note.ShowIf!(new AppSettings { StatLoggingEnabled = true, StatLogRetentionDays = 0 }));
        Assert.False(note.ShowIf!(new AppSettings { StatLoggingEnabled = true, StatLogRetentionDays = 30 }));
    }

    /// <summary>Stats logging applies live now (IDEAS P31): no restart note.</summary>
    [Fact]
    public void Logging_AppliesLive_AndItsRowsFollowTheSwitch()
    {
        Assert.DoesNotContain(SettingsRegistry.Items, i => i.Id == "tools.stats.restartNote");
        foreach (var id in new[] { "tools.stats.logFolder", "tools.stats.keepDays" })
            Assert.False(Find(id).ShowIf!(new AppSettings { StatLoggingEnabled = false }), id);
        Assert.Equal(ApplyScope.Save, Find("tools.stats.csv").Apply);
        Assert.Equal(ApplyScope.Save, Find("tools.stats.hideOnLostFocus").Apply);   // the focus sweep reads it
        Assert.Equal(ApplyScope.Thumbnails, Find("tools.stats.enabled").Apply);      // ReapplySettings opens and closes the windows
    }

    /// <summary>#137: background opacity, text position and the name: older files keep the old look, and each is applied live.</summary>
    [Fact]
    public void LookOverAThumbnail_CardsStoreAndOlderFilesKeepTheOldLook()
    {
        var s = new AppSettings();
        Assert.Equal(82, Find("tools.stats.bgOpacity").Get(s));
        Find("tools.stats.bgOpacity").Set(s, 0.0);
        Find("tools.stats.anchor").Set(s, "BottomRight");
        Find("tools.stats.showName").Set(s, false);
        Assert.Equal((0, "BottomRight", false), (s.StatOverlayBgOpacity, s.StatOverlayAnchor, s.StatOverlayShowName));
        Assert.Equal("TopLeft", Find("tools.stats.anchor").Get(new AppSettings { StatOverlayAnchor = "nonsense" }));
        foreach (var id in new[] { "tools.stats.bgOpacity", "tools.stats.anchor", "tools.stats.showName" })
            Assert.Equal(ApplyScope.Thumbnails, Find(id).Apply);
        NewKeys.OlderFileLoads("StatOverlayBgOpacity", x => x.StatOverlayBgOpacity, 208, x => x.StatOverlayBgOpacity = 0, 0);
        NewKeys.OlderFileLoads("StatOverlayAnchor", x => x.StatOverlayAnchor, "TopLeft", x => x.StatOverlayAnchor = "Bottom", "Bottom");
        NewKeys.OlderFileLoads("StatOverlayShowName", x => x.StatOverlayShowName, true, x => x.StatOverlayShowName = false, false);
    }

    /// <summary>#137: the old look is exact, and a clear background still leaves a pixel Windows gives the mouse to, however faint
    /// the whole window is.</summary>
    [Fact]
    public void Background_KeepsTheOldLook_AndStaysGrabbableWhenClear()
    {
        Assert.Equal((0xD0, 0xFF), (StatsFields.BackgroundAlpha(208, 200), StatsFields.FrameAlpha(208)));
        Assert.Equal((255, 255), (StatsFields.BackgroundAlpha(999, 255), StatsFields.FrameAlpha(999)));
        Assert.Equal(0, StatsFields.FrameAlpha(0));
        for (int opacity = 1; opacity <= 255; opacity++)
            Assert.InRange(StatsFields.BackgroundAlpha(0, opacity) * opacity / 255.0, 1.0, 2.0);
    }

    [Fact]
    public void Window_PlacesTheText_AndHidesTheName() => Sta.Run(() =>
    {
        var win = new EveMultiPreview.Views.StatOverlayWindow();
        try
        {
            win.Initialize("Fixture One", "Stats", 0, 0);
            var panel = (System.Windows.FrameworkElement)win.FindName("TextPanel");
            var name = (System.Windows.FrameworkElement)win.FindName("CharNameLabel");
            (System.Windows.HorizontalAlignment, System.Windows.VerticalAlignment, System.Windows.Visibility) Now(string anchor, bool show)
            {
                win.SetLayout(anchor, show);
                return (panel.HorizontalAlignment, panel.VerticalAlignment, name.Visibility);
            }
            Assert.Equal((System.Windows.HorizontalAlignment.Left, System.Windows.VerticalAlignment.Top, System.Windows.Visibility.Visible), Now("TopLeft", true));
            Assert.Equal((System.Windows.HorizontalAlignment.Center, System.Windows.VerticalAlignment.Top, System.Windows.Visibility.Visible), Now("Top", true));
            Assert.Equal((System.Windows.HorizontalAlignment.Right, System.Windows.VerticalAlignment.Center, System.Windows.Visibility.Collapsed), Now("Right", false));
            Assert.Equal((System.Windows.HorizontalAlignment.Center, System.Windows.VerticalAlignment.Center, System.Windows.Visibility.Collapsed), Now("Center", false));
            Assert.Equal((System.Windows.HorizontalAlignment.Right, System.Windows.VerticalAlignment.Bottom, System.Windows.Visibility.Visible), Now("BottomRight", true));
            var root = (System.Windows.Controls.Border)win.FindName("RootBorder");
            win.SetBackground("#112233", 208, 200);
            win.SetBackground("nonsense", 100, 200);   // unreadable: the colour stays, its strength still changes
            Assert.Equal(System.Windows.Media.Color.FromArgb(100, 0x11, 0x22, 0x33), ((System.Windows.Media.SolidColorBrush)root.Background).Color);
        }
        finally { win.Close(); }
    });
}
