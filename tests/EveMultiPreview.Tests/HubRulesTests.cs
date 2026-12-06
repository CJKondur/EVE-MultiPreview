using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P37, P38 and P39: the alert hub pauses with the hotkeys on every path, a new toast starts with the hub's
/// focus-aware Topmost, and no more toasts show than fit on the hub's monitor. The hub and toasts are built here but
/// never shown.</summary>
public class HubRulesTests
{
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;

    /// <summary>The pause hotkey, Home's quick action and the tray all call HotkeyService.ToggleSuspend.</summary>
    [Fact]
    public void Toasts_PauseOnEveryPausePath() => Sta.Run(() =>
    {
        using var hotkeys = new HotkeyService();   // never Initialize()d: no window, no hook
        var hub = new AlertHub(new AppSettings());
        try
        {
            hub.FollowPauseOf(hotkeys);
            hotkeys.ToggleSuspend();
            Assert.True(hub.IsSuspended);
            Assert.Equal(AlertHubVisuals.Glyphs.Pause, hub.Parts.Icon.Text);
            hotkeys.ToggleSuspend();
            Assert.False(hub.IsSuspended);
            Assert.Equal(AlertHubVisuals.Glyphs.Bell, hub.Parts.Icon.Text);
        }
        finally { hub.Dispose(); }
    });

    /// <summary>A toast that arrives while another program is in front used to start topmost and stay over it.</summary>
    [Fact]
    public void ANewToast_StartsWithTheHubsTopmost() => Sta.Run(() =>
    {
        var hub = new AlertHub(new AppSettings());
        try
        {
            var hubWindow = (Window)typeof(AlertHub).GetField("_hubWindow", Private)!.GetValue(hub)!;
            var newToast = typeof(AlertHub).GetMethod("NewToast", Private)!;
            foreach (var topmost in new[] { false, true })
            {
                hubWindow.Topmost = topmost;   // what the focus-aware timer decided: another program in front, or EVE
                var toast = newToast.Invoke(hub, new object[] { "Logi", "attack", "critical", false })!;
                var window = (Window)toast.GetType().GetProperty("Window")!.GetValue(toast)!;
                Assert.Equal(topmost, window.Topmost);
                ((IDisposable)toast).Dispose();
            }
        }
        finally { hub.Dispose(); }
    });

    /// <summary>P81: the hub makes its toast with the held flag it was handed (ShowToast passes it to NewToast), and the
    /// flag reaches the toast's bell.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ANewToast_CarriesTheHeldFlag(bool held) => Sta.Run(() =>
    {
        var hub = new AlertHub(new AppSettings());
        try
        {
            var newToast = typeof(AlertHub).GetMethod("NewToast", Private)!;
            var toast = newToast.Invoke(hub, new object[] { "Logi", "attack", "critical", held })!;
            var window = (Window)toast.GetType().GetProperty("Window")!.GetValue(toast)!;
            var marks = SurfaceHarness.Descendants((DependencyObject)window.Content).OfType<TextBlock>()
                .Where(t => t.Name == AlertHubVisuals.SoundHeldMarkName);
            Assert.Equal(held ? 1 : 0, marks.Count());
            ((IDisposable)toast).Dispose();
        }
        finally { hub.Dispose(); }
    });

    [Theory]
    [InlineData(3, 1852, 486, 6)]   // at the right edge stacking left: six 300 px toasts fit on 1920 px
    [InlineData(1, 1852, 486, 1)]   // stacking right from the right edge: no room, the newest still shows
    [InlineData(1, 0, 486, 6)]
    [InlineData(0, 900, 486, 6)]    // up from halfway down a 1040 px work area
    [InlineData(2, 900, 486, 6)]
    [InlineData(2, 900, 1000, 1)]
    public void ToastsThatFit_StayOnTheMonitor(int direction, double hubLeft, double hubTop, int expected) =>
        Assert.Equal(expected, AlertHubVisuals.ToastsThatFit(direction,
            new Rect(hubLeft, hubTop, AlertHubVisuals.HubWindowSize, AlertHubVisuals.HubWindowSize), new Rect(0, 0, 1920, 1040)));

    /// <summary>ShowToast can't run in a test (it shows windows): it must use the rules above.</summary>
    [Fact]
    public void ShowToast_UsesTheRules()
    {
        var hub = File.ReadAllText(RepoPaths.File("Views", "AlertHub.cs"));
        int start = hub.IndexOf("public void ShowToast(", StringComparison.Ordinal);
        int end = hub.IndexOf("\n    }", start, StringComparison.Ordinal);
        var body = hub[start..end];
        Assert.Contains("UpdateFocusAwareZOrder();", body);
        Assert.Contains("NewToast(characterName, alertType, severity, soundHeld)", body);
        Assert.Contains("AlertHubVisuals.ToastsThatFit(ToastDirection, HubBounds, HubWorkArea())", body);
        Assert.DoesNotContain("new AlertToast(", body);
    }
}
