using System.Windows;
using System.Windows.Media;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.Views;
using Point = System.Windows.Point;

namespace EveMultiPreview.Tests;

/// <summary>The runtime fixes the Alerts and Tools pages rely on (Plan 3c Task 1). The hub is built but never shown.</summary>
public class AlertsRuntimeTests
{
    [Fact]
    public void Hub_ReadsToastSettingsAgain() => Sta.Run(() =>
    {
        var s = new AppSettings { AlertToastDuration = 6, AlertToastDirection = 5 };
        var hub = new AlertHub(s);
        try
        {
            Assert.Equal((6, 3), (hub.ToastDurationSeconds, hub.ToastDirection));   // the stored 5 is clamped to 3, as at startup
            s.AlertToastDuration = 12;
            s.AlertToastDirection = 1;
            hub.ApplySettings();                                                     // they used to wait for a restart
            Assert.Equal((12, 1), (hub.ToastDurationSeconds, hub.ToastDirection));
        }
        finally { hub.Dispose(); }
    });

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void Hub_ToastDuration_IsAtLeastOneSecond(int stored) => Sta.Run(() =>
    {
        var s = new AppSettings { AlertToastDuration = stored };
        var hub = new AlertHub(s);
        try
        {
            Assert.True(hub.ToastDurationSeconds >= 1);            // the constructor
            s.AlertToastDuration = 9;
            hub.ApplySettings();
            s.AlertToastDuration = stored;
            hub.ApplySettings();
            Assert.True(hub.ToastDurationSeconds >= 1);            // 0 would close toasts at once, a negative throws in DispatcherTimer
        }
        finally { hub.Dispose(); }
    });

    [Fact]
    public void Hub_ResetPosition_MovesItNowAndForgetsThePlace() => Sta.Run(() =>
    {
        var s = new AppSettings { AlertHubX = 300, AlertHubY = 200 };
        var hub = new AlertHub(s);
        try
        {
            Assert.Equal(new Point(300, 200), hub.HubPosition);
            hub.ResetPosition();
            Assert.Equal(AlertHub.DefaultPosition, hub.HubPosition);
            Assert.Equal((0, 0), (s.AlertHubX, s.AlertHubY));                       // "no saved place", as a fresh install
        }
        finally { hub.Dispose(); }
    });

    /// <summary>Review Focus 3: the old colour picker stored 0xrrggbb, which the overlay ignored.</summary>
    [Theory]
    [InlineData("#1a1a2e", 0x1a, 0x1a, 0x2e)]
    [InlineData("0x112233", 0x11, 0x22, 0x33)]
    [InlineData("445566", 0x44, 0x55, 0x66)]
    [InlineData("rgb(1,2,3)", 1, 2, 3)]
    [InlineData(" #ABCDEF ", 0xAB, 0xCD, 0xEF)]
    public void OverlayColour_ReadsTheOldPickersForm(string text, int r, int g, int b)
    {
        var c = StatOverlayWindow.ParseOverlayColor(text);
        Assert.NotNull(c);
        Assert.Equal((r, g, b), ((int)c!.Value.R, (int)c.Value.G, (int)c.Value.B));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("nope")]
    [InlineData("rgb(300,0,0)")]
    public void OverlayColour_UnreadableIsNull(string text) => Assert.Null(StatOverlayWindow.ParseOverlayColor(text));

    [Fact]
    public void OverlayColour_StillReadsNames() => Assert.Equal(Colors.Red, StatOverlayWindow.ParseOverlayColor("Red"));

    /// <summary>Review Focus 1: the palettes the old header button wrote, unchanged.</summary>
    [Fact]
    public void ColorBlindPalette_WritesTheOldSets()
    {
        var s = new AppSettings();
        s.AlertColors["attack"] = "0x123456";
        ColorBlindPalette.Apply(s, true);
        Assert.Equal(("#D55E00", "#F0E442", "#0072B2"), (s.SeverityColors["critical"], s.SeverityColors["warning"], s.SeverityColors["info"]));
        Assert.Equal(("0xCC79A7", "#56B4E9", "#56B4E9", "#FFFFFF", "#888888"),
            (s.AlertFlashColor, s.ClientHighlightColor, s.StatOverlayTextColor, s.ThumbnailTextColor, s.NotLoggedInColor));
        Assert.Empty(s.AlertColors);                       // on clears per-event colours
        s.AlertColors["attack"] = "0x123456";
        ColorBlindPalette.Apply(s, false);
        Assert.Equal(("#FF0000", "#FFA500", "#4A9EFF"), (s.SeverityColors["critical"], s.SeverityColors["warning"], s.SeverityColors["info"]));
        Assert.Equal(("0xff0000", "#E36A0D", "#00FF88", "#FAC57A", "#555555"),
            (s.AlertFlashColor, s.ClientHighlightColor, s.StatOverlayTextColor, s.ThumbnailTextColor, s.NotLoggedInColor));
        Assert.Single(s.AlertColors);                      // off leaves them
    }
}
