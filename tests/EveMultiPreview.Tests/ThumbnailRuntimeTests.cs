using System.Windows;
using System.Windows.Controls;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>The three runtime fixes the Thumbnails pages rely on (Plan 3b Task 1, Review Focus 1).</summary>
public class ThumbnailRuntimeTests
{
    [Theory]
    [InlineData(true, 1.75, 1.75)]
    [InlineData(false, 1.75, 1.0)]   // unticking hover zoom turns it off at once (it used to last until a restart)
    [InlineData(true, 0.9, 0.9)]     // a stored scale of 1.0 or less was already "no zoom"
    public void HoverScaleFor_IsOneWhileZoomIsOff(bool on, double scale, double expected) =>
        Assert.Equal(expected, ThumbnailManager.HoverScaleFor(new AppSettings { ResizeThumbnailsOnHover = on, HoverScale = scale }));

    [Fact]
    public void PipOpacityFor_KeepsEachSecondThumbnailsOwn()
    {
        var s = new AppSettings { ThumbnailOpacity = 200 };
        s.SecondaryThumbnails["Logi"] = new SecondaryThumbnailSettings { Opacity = 90 };
        Assert.Equal((byte)90, ThumbnailManager.PipOpacityFor(s, "Logi"));
        Assert.Equal((byte)200, ThumbnailManager.PipOpacityFor(s, "Scout"));   // no entry: the main opacity, as before
        s.SecondaryThumbnails["Logi"].Opacity = 999;
        Assert.Equal((byte)255, ThumbnailManager.PipOpacityFor(s, "Logi"));    // a hand-edited value can't wrap round
    }

    [Fact]
    public void SessionTimer_CanBeHiddenAgain() => Sta.Run(() =>
    {
        var overlay = new TextOverlayWindow();
        var timer = (TextBlock)overlay.FindName("TimerOverlay");
        overlay.UpdateSessionTimer(TimeSpan.FromMinutes(5));
        Assert.Equal(Visibility.Visible, timer.Visibility);
        overlay.HideSessionTimer();
        Assert.Equal(Visibility.Collapsed, timer.Visibility);
        overlay.Close();
    });
}
